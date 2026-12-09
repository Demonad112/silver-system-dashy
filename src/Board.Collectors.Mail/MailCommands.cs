using System.Globalization;
using Board.Collectors.Mail.Eml;
using Board.Collectors.Mail.Graph;
using Board.Config;
using Board.Core.Events;
using Board.Platform.Egress;
using Board.Platform.Hosting;
using Board.Platform.Secrets;

namespace Board.Collectors.Mail;

/// <summary>Where the mail CLI finds config, secrets and (for network checks) the audited runtime.</summary>
/// <param name="ConfigDirectory">Default config directory (overridden by <c>--config-dir</c>).</param>
/// <param name="DataDirectory">Default data directory (overridden by <c>--data-dir</c>); only opened for Graph calls.</param>
/// <param name="Secrets">The secret store holding the Graph client secret.</param>
/// <param name="OpenRuntime">Opens audit + store for a data/config directory pair, so every egress request is audited.</param>
/// <param name="Clock">Clock for the dry-run window.</param>
/// <param name="Send">Optional transport override (tests); production uses <c>EgressClientFactory</c> over the runtime's guard.</param>
public sealed record MailCliEnvironment(
    string ConfigDirectory,
    string DataDirectory,
    ISecretStore Secrets,
    Func<BoardPaths, CancellationToken, Task<BoardRuntime>> OpenRuntime,
    TimeProvider Clock,
    SendRequest? Send = null)
{
    public static MailCliEnvironment Default()
    {
        var data = BoardPaths.DefaultDataDirectory();
        ISecretStore secrets = OperatingSystem.IsWindows() ? new CredentialManagerSecretStore() : new InMemorySecretStore();
        return new MailCliEnvironment(
            BoardPaths.DefaultConfigDirectory(data),
            data,
            secrets,
            (paths, ct) => BoardRuntime.OpenAsync(paths, secrets, TimeProvider.System, ct),
            TimeProvider.System);
    }
}

/// <summary>
/// <c>collect --source mail --dry-run</c>: reads the configured source once over the initial window and prints counts
/// (time, client, short event id; never subjects, addresses or bodies). Nothing is stored and no cursor moves.
/// <c>doctor mail [--online]</c>: checks config, clients, the egress destination, the secret and the folder; with
/// <c>--online</c> also gets a token and reads the folder's item count. Exit codes: 0 ok, 1 problems found, 2 usage.
/// </summary>
public static class MailCommands
{
    public const string Usage =
        "usage: board-cli collect --source mail --dry-run [--config-dir <dir>] [--data-dir <dir>]\n" +
        "       board-cli doctor mail [--online] [--config-dir <dir>] [--data-dir <dir>]\n";

    public static async Task<int> CollectAsync(string[] args, MailCliEnvironment env, TextWriter output, TextWriter error, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        var opts = Parse(args, ["--source", "--config-dir", "--data-dir"], ["--dry-run"]);
        if (opts is null || opts.GetValueOrDefault("--source") != "mail")
        {
            await error.WriteAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        if (!opts.ContainsKey("--dry-run"))
        {
            await error.WriteAsync("Live collection runs inside the board app. Use --dry-run here.\n" + Usage).ConfigureAwait(false);
            return 2;
        }

        var configDir = opts.GetValueOrDefault("--config-dir") ?? env.ConfigDirectory;
        var load = MailSettings.Load(configDir);
        if (!load.IsValid)
        {
            await error.WriteLineAsync(load.Describe()).ConfigureAwait(false);
            return 2;
        }

        if (load.Settings.Mode == MailMode.Off)
        {
            await error.WriteLineAsync($"mail: collection is off ({(load.FileFound ? "mode: off" : "no mail.yaml")} in {configDir}).").ConfigureAwait(false);
            return 2;
        }

        var clients = await ClientConfigLoader.LoadDirectoryAsync(Path.Combine(configDir, "clients"), ct).ConfigureAwait(false);
        foreach (var issue in clients.Issues)
        {
            await error.WriteLineAsync($"config: {issue.File}: {issue.Issue.Message}").ConfigureAwait(false);
        }

        // Dry run hashes with a throwaway key: nothing it prints or keeps can be joined to stored hashes.
        var factory = new MailEventFactory(new SenderMatcher(clients.Configs), new SenderHasher(new InMemorySecretStore()));
        var now = env.Clock.GetUtcNow();
        IReadOnlyList<Event> events;
        MailRunStats stats;
        try
        {
            if (load.Settings.Mode == MailMode.Eml)
            {
                var eml = new EmlFolderCollector(load.Settings.EmlFolder!, factory, load.Settings.InitialWindow, new EmlIndex(), (_, _) => Task.FromResult(false));
                (events, stats) = eml.Preview(now, ct);
            }
            else
            {
                using var runtime = await env.OpenRuntime(new BoardPaths(opts.GetValueOrDefault("--data-dir") ?? env.DataDirectory, configDir), ct).ConfigureAwait(false);
                var transport = CreateTransport(env, runtime, load.Settings.Graph!);
                var collector = new GraphMailCollector(
                    new GraphMailReader(transport, load.Settings.Graph!),
                    new DeltaCursor(new NullMailState(), (_, _) => Task.FromResult(false)),
                    factory,
                    load.Settings.InitialWindow);
                (events, stats) = await collector.PreviewAsync(now, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or GraphRequestException or GraphUnavailableException or EgressDeniedException or Board.Platform.Collectors.RateLimitedException)
        {
            await error.WriteLineAsync($"mail dry run failed: {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
            return 1;
        }

        await output.WriteLineAsync($"dry run: mode={load.Settings.Mode.ToString().ToLowerInvariant()} window={load.Settings.InitialWindow.TotalDays}d (nothing stored)").ConfigureAwait(false);
        foreach (var e in events)
        {
            await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"{e.At:yyyy-MM-dd HH:mm}Z  {e.ClientId ?? "(no client)",-24}  {e.Id[..8]}")).ConfigureAwait(false);
        }

        foreach (var group in events.GroupBy(e => e.ClientId ?? "(no client)").OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            await output.WriteLineAsync($"client {group.Key}: {group.Count()}").ConfigureAwait(false);
        }

        await output.WriteLineAsync(stats.ToString()).ConfigureAwait(false);
        return 0;
    }

    public static async Task<int> DoctorAsync(string[] args, MailCliEnvironment env, TextWriter output, TextWriter error, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (args.Length == 0 || args[0] != "mail" || Parse(args[1..], ["--config-dir", "--data-dir"], ["--online"]) is not { } opts)
        {
            await error.WriteAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        var failures = 0;
        async Task Report(bool ok, string message, bool warnOnly = false)
        {
            if (!ok && !warnOnly)
            {
                failures++;
            }

            await output.WriteLineAsync($"{(ok ? "OK  " : warnOnly ? "WARN" : "FAIL")}  {message}").ConfigureAwait(false);
        }

        var configDir = opts.GetValueOrDefault("--config-dir") ?? env.ConfigDirectory;
        var load = MailSettings.Load(configDir);
        await Report(load.FileFound, load.FileFound ? $"{MailSettings.FileName} found in {configDir}" : $"no {MailSettings.FileName} in {configDir}: mail collection is off (copy config/mail.example.yaml)", warnOnly: true).ConfigureAwait(false);
        await Report(load.IsValid, load.Describe()).ConfigureAwait(false);

        var clients = await ClientConfigLoader.LoadDirectoryAsync(Path.Combine(configDir, "clients"), ct).ConfigureAwait(false);
        await Report(clients.IsValid, $"clients: {clients.Configs.Count} loaded, {clients.Issues.Count} invalid file(s)").ConfigureAwait(false);
        var noDomains = clients.Configs.Where(c => c.Domains.Count == 0 && c.VipSenders.Count == 0).Select(c => c.Id).ToList();
        await Report(noDomains.Count == 0, noDomains.Count == 0 ? "every client has a mail domain or VIP sender" : $"clients with no domains or VIP senders (their mail stays unmatched): {string.Join(", ", noDomains)}", warnOnly: true).ConfigureAwait(false);
        var shared = clients.Configs.SelectMany(c => c.Domains.Select(d => (Domain: d.ToLowerInvariant(), c.Id))).GroupBy(x => x.Domain).Where(g => g.Select(x => x.Id).Distinct().Count() > 1).Select(g => g.Key).ToList();
        await Report(shared.Count == 0, shared.Count == 0 ? "no domain is claimed by two clients" : $"domains claimed by more than one client (mail from them is left unmatched): {string.Join(", ", shared)}", warnOnly: true).ConfigureAwait(false);

        var settings = load.Settings;
        if (settings.Mode == MailMode.Eml)
        {
            var folder = settings.EmlFolder!;
            var exists = Directory.Exists(folder);
            await Report(exists, exists ? $"eml folder exists: {folder}" : $"eml folder missing: {folder}").ConfigureAwait(false);
            if (exists)
            {
                var files = Directory.GetFiles(folder, "*.eml", SearchOption.TopDirectoryOnly);
                var bad = files.Count(f =>
                {
                    try
                    {
                        using var s = File.OpenRead(f);
                        EmlHeaderReader.Read(s);
                        return false;
                    }
                    catch (Exception ex) when (ex is InvalidDataException or IOException)
                    {
                        return true;
                    }
                });
                await Report(bad == 0, $"eml files: {files.Length}, unreadable: {bad}", warnOnly: true).ConfigureAwait(false);
            }
        }
        else if (settings.Mode == MailMode.Graph)
        {
            var policy = await NetworkPolicy.LoadOrDefaultAsync(Path.Combine(configDir, "network.yaml"), ct).ConfigureAwait(false);
            var dest = policy.Find(MailDestinations.Graph);
            await Report(dest?.Enabled == true, dest?.Enabled == true
                ? $"network.yaml: {MailDestinations.Graph} is enabled"
                : $"network.yaml: {MailDestinations.Graph} is disabled; set enabled: true in {Path.Combine(configDir, "network.yaml")}").ConfigureAwait(false);
            var hasSecret = env.Secrets.Get(GraphSettings.ClientSecretName) is not null;
            await Report(hasSecret, hasSecret ? $"secret {GraphSettings.ClientSecretName} is set" : $"secret {GraphSettings.ClientSecretName} is not set (see docs/runbooks/m365-collector-setup.md)").ConfigureAwait(false);
            if (opts.ContainsKey("--online") && failures == 0)
            {
                try
                {
                    using var runtime = await env.OpenRuntime(new BoardPaths(opts.GetValueOrDefault("--data-dir") ?? env.DataDirectory, configDir), ct).ConfigureAwait(false);
                    var g = settings.Graph!;
                    var transport = CreateTransport(env, runtime, g);
                    using var doc = await transport.GetJsonAsync(
                        new Uri($"{GraphTransport.GraphRoot}v1.0/users/{Uri.EscapeDataString(g.Mailbox)}/mailFolders/{Uri.EscapeDataString(g.Folder)}?$select=id,totalItemCount"),
                        [],
                        ct).ConfigureAwait(false);
                    var count = doc.RootElement.TryGetProperty("totalItemCount", out var c) && c.TryGetInt32(out var n) ? n : -1;
                    await Report(true, $"graph: token ok, folder '{g.Folder}' readable, {count} item(s)").ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is GraphRequestException or GraphUnavailableException or EgressDeniedException or InvalidOperationException or InvalidDataException or IOException or Board.Platform.Collectors.RateLimitedException)
                {
                    await Report(false, $"graph: {ex.GetType().Name}: {ex.Message} (403 usually means the RBAC role assignment or scope is missing)").ConfigureAwait(false);
                }
            }
            else if (!opts.ContainsKey("--online"))
            {
                await output.WriteLineAsync("note  run with --online to test the token and folder access").ConfigureAwait(false);
            }
        }

        await output.WriteLineAsync(failures == 0 ? "mail doctor: no problems found" : $"mail doctor: {failures} problem(s)").ConfigureAwait(false);
        return failures == 0 ? 0 : 1;
    }

    private static GraphTransport CreateTransport(MailCliEnvironment env, BoardRuntime runtime, GraphSettings graph)
    {
        var send = env.Send;
        if (send is null)
        {
            var factory = new EgressClientFactory(new EgressGuard(runtime.Policy, runtime.Audit));
            send = factory.CreateClient(MailDestinations.Graph).SendAsync;
        }

        return new GraphTransport(send, graph, env.Secrets, env.Clock, (d, ct) => Task.Delay(d, env.Clock, ct));
    }

    private static Dictionary<string, string>? Parse(string[] args, string[] valued, string[] flags)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            if (flags.Contains(args[i]))
            {
                result[args[i]] = "true";
            }
            else if (valued.Contains(args[i]) && i + 1 < args.Length)
            {
                result[args[i]] = args[++i];
            }
            else
            {
                return null;
            }
        }

        return result;
    }

    private sealed class NullMailState : IMailStateStore
    {
        public Task<string?> GetAsync(string key, CancellationToken ct) => Task.FromResult<string?>(null);

        public Task SetAsync(string key, string value, CancellationToken ct) => Task.CompletedTask;
    }
}

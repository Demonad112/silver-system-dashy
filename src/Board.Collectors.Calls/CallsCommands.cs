using System.Globalization;
using Board.Audit;
using Board.Platform.Hosting;
using Board.Platform.Secrets;
using Board.Store;

namespace Board.Collectors.Calls;

/// <summary>Where the calls CLI finds config and (for reconciliation) the audited store.</summary>
public sealed record CallsCliEnvironment(
    string ConfigDirectory,
    string DataDirectory,
    Func<BoardPaths, CancellationToken, Task<BoardRuntime>> OpenRuntime,
    TimeProvider Clock,
    TimeZoneInfo Zone)
{
    public static CallsCliEnvironment Default()
    {
        var data = BoardPaths.DefaultDataDirectory();
        ISecretStore secrets = OperatingSystem.IsWindows() ? new CredentialManagerSecretStore() : new InMemorySecretStore();
        return new CallsCliEnvironment(
            BoardPaths.DefaultConfigDirectory(data),
            data,
            (paths, ct) => BoardRuntime.OpenAsync(paths, secrets, TimeProvider.System, ct),
            TimeProvider.System,
            TimeZoneInfo.Local);
    }
}

/// <summary>
/// <c>calls reconcile --csv &lt;file&gt;</c>: flags carrier-statement calls with no draft time entry (D134). Prints line,
/// local time, last-4, client, duration and status; never full numbers. Exit 0 all covered, 1 calls flagged, 2 usage.
/// <c>collect --source calls --dry-run</c>: reads the watch folder once and prints counts. <c>doctor calls</c>: checks
/// config, folder and client phone numbers.
/// </summary>
public static class CallsCommands
{
    public const string Usage =
        "usage: board-cli calls reconcile --csv <file> [--tz <zone>] [--config-dir <dir>] [--data-dir <dir>]\n" +
        "       board-cli collect --source calls --dry-run [--config-dir <dir>]\n" +
        "       board-cli doctor calls [--config-dir <dir>]\n";

    public static async Task<int> ReconcileAsync(string[] args, CallsCliEnvironment env, TextWriter output, TextWriter error, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (args.Length == 0 || args[0] != "reconcile" || Parse(args[1..], ["--csv", "--tz", "--config-dir", "--data-dir"], []) is not { } opts || !opts.TryGetValue("--csv", out var csv))
        {
            await error.WriteAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        var zone = env.Zone;
        if (opts.TryGetValue("--tz", out var tz) && !TimeZoneInfo.TryFindSystemTimeZoneById(tz, out zone))
        {
            await error.WriteLineAsync($"unknown time zone '{tz}'").ConfigureAwait(false);
            return 2;
        }

        var configDir = opts.GetValueOrDefault("--config-dir") ?? env.ConfigDirectory;
        var load = CallsSettings.Load(configDir);
        if (!load.IsValid)
        {
            await error.WriteLineAsync(load.Describe()).ConfigureAwait(false);
            return 2;
        }

        CarrierCsvRead read;
        try
        {
            using var reader = new StreamReader(csv);
            read = CarrierCsvReader.Read(reader, zone!);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync($"error: {ex.Message}").ConfigureAwait(false);
            return 2;
        }

        var settings = load.Settings;
        using var runtime = await env.OpenRuntime(new BoardPaths(opts.GetValueOrDefault("--data-dir") ?? env.DataDirectory, configDir), ct).ConfigureAwait(false);
        var factory = new CallEventFactory(new NumberHasher(runtime.Secrets), new NumberMatcher(runtime.ClientConfig.Configs, settings.DefaultCountryCode), settings.DefaultCountryCode);
        var calls = read.Calls.Select(c =>
        {
            var (hash, last4, client) = factory.Identify(c.Number);
            return new ReconcileCall(c.Line.ToString(CultureInfo.InvariantCulture), c.At, c.DurationSeconds, c.Direction, hash, last4, client);
        }).ToList();

        IReadOnlyList<TimeDraftHeader> drafts = [];
        if (calls.Count > 0)
        {
            drafts = await runtime.Store.Calls.ListDraftsAsync(calls.Min(c => c.At) - settings.ReconcileWindow, calls.Max(c => c.At) + settings.ReconcileWindow + TimeSpan.FromTicks(1), ct).ConfigureAwait(false);
        }

        var rows = Reconciler.Reconcile(calls, drafts, settings.ReconcileWindow, settings.MinBillableSeconds);
        var flagged = rows.Count(r => r.Status == ReconcileStatus.NoTimeLogged);
        await runtime.Audit.AppendAsync(new AuditRecord("view", "calls:reconcile", $"rows={rows.Count};flagged={flagged};drafts={drafts.Count}"), ct).ConfigureAwait(false);

        await output.WriteLineAsync("line  time              last4  client            duration  status").ConfigureAwait(false);
        foreach (var r in rows)
        {
            var local = TimeZoneInfo.ConvertTime(r.Call.At, zone!);
            await output.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"{r.Call.Key,-5} {local:yyyy-MM-dd HH:mm}  {r.Call.Last4 ?? "----",-5}  {r.Call.ClientId ?? "(unmatched)",-16}  {CallEventFactory.Duration(r.Call.DurationSeconds),-8}  {StatusText(r.Status)}")).ConfigureAwait(false);
        }

        await output.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"\n{rows.Count} calls, {flagged} with no logged time, {rows.Count(r => r.Status == ReconcileStatus.Logged)} logged; {read.SkippedLines.Count} lines skipped{(read.SkippedLines.Count > 0 ? " (" + string.Join(", ", read.SkippedLines.Take(20)) + ")" : string.Empty)}")).ConfigureAwait(false);
        return flagged > 0 ? 1 : 0;
    }

    public static async Task<int> CollectAsync(string[] args, CallsCliEnvironment env, TextWriter output, TextWriter error, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        var opts = Parse(args, ["--source", "--config-dir"], ["--dry-run"]);
        if (opts is null || opts.GetValueOrDefault("--source") != "calls" || !opts.ContainsKey("--dry-run"))
        {
            await error.WriteAsync("Live import runs inside the board app. Use --dry-run here.\n" + Usage).ConfigureAwait(false);
            return 2;
        }

        var configDir = opts.GetValueOrDefault("--config-dir") ?? env.ConfigDirectory;
        var load = CallsSettings.Load(configDir);
        if (!load.IsValid || load.Settings.Mode != CallsMode.Folder || load.Settings.Folder is null)
        {
            await error.WriteLineAsync(load.IsValid ? "calls: import is off (calls.yaml mode is not folder)." : load.Describe()).ConfigureAwait(false);
            return 2;
        }

        var settings = load.Settings;
        var clients = Board.Config.ClientConfigLoader.LoadDirectoryAsync(Path.Combine(configDir, "clients"), ct);
        var configs = (await clients.ConfigureAwait(false)).Configs;

        // Throwaway hash key: a dry run must not create or read the real one.
        var factory = new CallEventFactory(new NumberHasher(new InMemorySecretStore()), new NumberMatcher(configs, settings.DefaultCountryCode), settings.DefaultCountryCode);
        var collector = new CallFolderCollector(settings.Folder, factory, settings.Window, (_, _) => Task.CompletedTask, (_, _) => Task.FromResult(false));
        try
        {
            var (events, stats) = collector.Preview(env.Clock.GetUtcNow(), ct);
            foreach (var e in events)
            {
                await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"{e.At:yyyy-MM-dd HH:mm}Z  {e.ClientId ?? "(unmatched)",-16}  {e.Id[..8]}")).ConfigureAwait(false);
            }

            await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"\n{stats.Files} files, {stats.Calls} calls in the last {settings.Window.TotalDays} days, {stats.Matched} matched to a client, {stats.SkippedFiles} files and {stats.SkippedElements} entries skipped")).ConfigureAwait(false);
            return 0;
        }
        catch (DirectoryNotFoundException ex)
        {
            await error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    public static async Task<int> DoctorAsync(string[] args, CallsCliEnvironment env, TextWriter output, TextWriter error, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (args.Length == 0 || args[0] != "calls" || Parse(args[1..], ["--config-dir"], []) is not { } opts)
        {
            await error.WriteAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        var configDir = opts.GetValueOrDefault("--config-dir") ?? env.ConfigDirectory;
        var load = CallsSettings.Load(configDir);
        var clients = await Board.Config.ClientConfigLoader.LoadDirectoryAsync(Path.Combine(configDir, "clients"), ct).ConfigureAwait(false);
        var matcher = new NumberMatcher(clients.Configs, load.Settings.DefaultCountryCode);
        var rows = new List<(bool Ok, string Check, string Detail)>
        {
            (load.IsValid, "calls.yaml", load.IsValid ? (load.FileFound ? load.Describe() : "not found: import off, quick-log on (defaults)") : load.Describe()),
        };
        if (load.IsValid && load.Settings.Mode == CallsMode.Folder)
        {
            var exists = Directory.Exists(load.Settings.Folder);
            rows.Add((exists, "watch folder", exists ? $"{Directory.EnumerateFiles(load.Settings.Folder!, "*.xml").Count()} xml file(s)" : "missing: create it or fix calls.yaml folder"));
        }

        var phones = clients.Configs.Sum(c => c.PhoneNumbers.Count);
        rows.Add((phones > 0, "client phones", phones > 0 ? $"{phones} number(s) in {clients.Configs.Count(c => c.PhoneNumbers.Count > 0)} client file(s)" : "no client lists phones: calls stay unmatched until you add phones: to client YAML"));
        rows.Add((matcher.SharedCount == 0, "shared numbers", matcher.SharedCount == 0 ? "none" : $"{matcher.SharedCount} number(s) listed by two clients match nobody"));
        rows.Add((matcher.InvalidCount == 0, "number format", matcher.InvalidCount == 0 ? "all valid" : $"{matcher.InvalidCount} number(s) do not normalise with country code {load.Settings.DefaultCountryCode}"));
        foreach (var (ok, check, detail) in rows)
        {
            await output.WriteLineAsync($"{(ok ? "PASS" : "FAIL")}  {check,-15} {detail}").ConfigureAwait(false);
        }

        return rows.All(r => r.Ok) ? 0 : 1;
    }

    private static string StatusText(ReconcileStatus s) => s switch
    {
        ReconcileStatus.NoTimeLogged => "NO TIME LOGGED",
        ReconcileStatus.Logged => "logged",
        ReconcileStatus.Short => "short",
        _ => "not connected",
    };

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
}

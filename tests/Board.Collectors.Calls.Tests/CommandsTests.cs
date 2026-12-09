using Board.Core.Calls;
using Board.Platform.Hosting;
using Board.Platform.Secrets;
using Board.Store;

namespace Board.Collectors.Calls.Tests;

public class CommandsTests
{
    private static CallsCliEnvironment Env(TempDir dir, ISecretStore secrets) => new(
        Path.Combine(dir.Path, "config"),
        Path.Combine(dir.Path, "data"),
        (paths, ct) => BoardRuntime.OpenAsync(paths, secrets, TimeProvider.System, ct),
        new FixedClock(Fixtures.Now),
        Fixtures.Utc7);

    private static void WriteClients(string configDir)
    {
        Directory.CreateDirectory(Path.Combine(configDir, "clients"));
        File.WriteAllText(Path.Combine(configDir, "clients", "acme.yaml"), "id: acme\nname: Acme Plumbing\nphones: ['+1 403 555 0100', '403-555-0101']\n");
        File.WriteAllText(Path.Combine(configDir, "clients", "bir.yaml"), "id: bir\nname: Birch Electric\nphones: ['(587) 555-0150']\n");
    }

    [Fact]
    public async Task Reconcile_flags_carrier_calls_with_no_logged_time_and_audits_the_view()
    {
        using var dir = new TempDir();
        var secrets = new InMemorySecretStore();
        var env = Env(dir, secrets);
        WriteClients(env.ConfigDirectory);

        // One draft logged for the first call (acme, 4035550100 at 15:00Z) through the real store.
        using (var runtime = await env.OpenRuntime(new BoardPaths(env.DataDirectory, env.ConfigDirectory), CancellationToken.None))
        {
            var factory = new CallEventFactory(new NumberHasher(secrets), new NumberMatcher(runtime.ClientConfig.Configs, "1"), "1");
            var at = new DateTimeOffset(2026, 12, 1, 15, 2, 0, TimeSpan.Zero);
            var (ev, call) = factory.FromQuickLog("q1", "acme", "403 555 0100", CallDirection.Outgoing, at, 720);
            await runtime.Store.Calls.SaveQuickLogAsync(ev, call, new TimeDraft("d1", ev.Id, "acme", call.NumberHash, at, 12, "synthetic summary", at), CancellationToken.None);
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var output = new StringWriter();
        var error = new StringWriter();
        var code = await CallsCommands.ReconcileAsync(["reconcile", "--csv", Repo.Calls("carrier-statement.csv")], env, output, error, CancellationToken.None);

        Assert.Equal(1, code);
        var text = output.ToString();
        var flagged = text.Split('\n').Where(l => l.Contains("NO TIME LOGGED", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, flagged.Count); // line 3 (acme office 5:12), 5 (bir 21:00), 7 (acme 30:00)
        Assert.Contains(text.Split('\n'), l => l.StartsWith("2 ", StringComparison.Ordinal) && l.Contains("logged", StringComparison.Ordinal) && !l.Contains("NO TIME", StringComparison.Ordinal));
        Assert.DoesNotContain("4035550100", text, StringComparison.Ordinal);
        Assert.Contains("1 lines skipped (4)", text, StringComparison.Ordinal);

        using var check = await env.OpenRuntime(new BoardPaths(env.DataDirectory, env.ConfigDirectory), CancellationToken.None);
        var entries = await check.Audit.ReadAsync(0, 1000, CancellationToken.None);
        Assert.Contains(entries, e => e.Action == "view" && e.Subject == "calls:reconcile" && e.Detail!.Contains("flagged=3", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reconcile_usage_errors_exit_2()
    {
        using var dir = new TempDir();
        var env = Env(dir, new InMemorySecretStore());
        Assert.Equal(2, await CallsCommands.ReconcileAsync(["reconcile"], env, TextWriter.Null, TextWriter.Null, CancellationToken.None));
        Assert.Equal(2, await CallsCommands.ReconcileAsync(["reconcile", "--csv", Path.Combine(dir.Path, "missing.csv")], env, TextWriter.Null, TextWriter.Null, CancellationToken.None));
        Assert.Equal(2, await CallsCommands.ReconcileAsync(["reconcile", "--csv", "x", "--tz", "Nowhere/Nope"], env, TextWriter.Null, TextWriter.Null, CancellationToken.None));
    }

    [Fact]
    public async Task Dry_run_prints_counts_and_ids_only()
    {
        using var dir = new TempDir();
        var env = Env(dir, new InMemorySecretStore());
        WriteClients(env.ConfigDirectory);
        var phone = Path.Combine(dir.Path, "phone");
        Directory.CreateDirectory(phone);
        File.Copy(Repo.Calls("sms-backup-calls.xml"), Path.Combine(phone, "a.xml"));
        File.WriteAllText(Path.Combine(env.ConfigDirectory, "calls.yaml"), $"version: 1\nmode: folder\nfolder: {phone}\n");

        var output = new StringWriter();
        Assert.Equal(0, await CallsCommands.CollectAsync(["--source", "calls", "--dry-run"], env, output, TextWriter.Null, CancellationToken.None));
        Assert.Contains("1 files, 10 calls in the last 30 days, 7 matched to a client", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("555", output.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(env.DataDirectory));
    }

    [Fact]
    public async Task Doctor_reports_each_check()
    {
        using var dir = new TempDir();
        var env = Env(dir, new InMemorySecretStore());
        WriteClients(env.ConfigDirectory);
        File.WriteAllText(Path.Combine(env.ConfigDirectory, "calls.yaml"), "version: 1\nmode: folder\nfolder: missing-folder\n");

        var output = new StringWriter();
        Assert.Equal(1, await CallsCommands.DoctorAsync(["calls"], env, output, TextWriter.Null, CancellationToken.None));
        var text = output.ToString();
        Assert.Contains("PASS  calls.yaml", text, StringComparison.Ordinal);
        Assert.Contains("FAIL  watch folder", text, StringComparison.Ordinal);
        Assert.Contains("PASS  client phones", text, StringComparison.Ordinal);
    }
}

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

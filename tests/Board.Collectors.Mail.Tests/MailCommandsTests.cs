using Board.Platform.Hosting;
using Board.Platform.Secrets;

namespace Board.Collectors.Mail.Tests;

public sealed class MailCommandsTests
{
    private const string GraphYaml = "version: 1\nmode: graph\ngraph:\n  tenant_id: 00000000-0000-0000-0000-000000000001\n  client_id: 00000000-0000-0000-0000-000000000002\n  mailbox: collector@msp.example\n";

    private static MailCliEnvironment Env(string configDir, string dataDir, ISecretStore secrets, FakeGraph? graph = null) =>
        new(configDir, dataDir, secrets, (paths, ct) => BoardRuntime.OpenAsync(paths, secrets, new FakeClock(), ct), new FakeClock(), graph is null ? null : graph.SendAsync);

    private static async Task<(int Code, string Out, string Err)> Run(Func<TextWriter, TextWriter, Task<int>> run)
    {
        using var o = new StringWriter();
        using var e = new StringWriter();
        var code = await run(o, e);
        return (code, o.ToString(), e.ToString());
    }

    private static string GraphConfig(TempDir dir, bool networkEnabled)
    {
        var config = Path.Combine(dir.Path, "config");
        Directory.CreateDirectory(Path.Combine(config, "clients"));
        foreach (var f in Directory.GetFiles(Repo.Mail("config", "clients")))
        {
            File.Copy(f, Path.Combine(config, "clients", Path.GetFileName(f)));
        }

        File.WriteAllText(Path.Combine(config, "mail.yaml"), GraphYaml);
        if (networkEnabled)
        {
            File.WriteAllText(Path.Combine(config, "network.yaml"), "version: 1\ndestinations:\n  m365-graph:\n    purpose: Read the collector mailbox\n    enabled: true\n    hosts:\n      - graph.microsoft.com\n      - login.microsoftonline.com\n");
        }

        return config;
    }

    [Fact]
    public async Task Eml_dry_run_prints_counts_but_no_subjects_addresses_or_bodies()
    {
        using var dir = new TempDir();
        var (code, output, _) = await Run((o, e) => MailCommands.CollectAsync(["--source", "mail", "--dry-run", "--config-dir", Repo.Mail("config")], Env(Repo.Mail("config"), dir.Path, new InMemorySecretStore()), o, e, CancellationToken.None));

        Assert.Equal(0, code);
        Assert.Contains("client alder-roofing: 2", output, StringComparison.Ordinal);
        Assert.Contains("client (no client): 2", output, StringComparison.Ordinal);
        Assert.Contains("messages=6 matched=4 unmatched=1 ambiguous=1 skipped=1", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Server down", output, StringComparison.Ordinal);
        Assert.DoesNotContain("@", output, StringComparison.Ordinal);
        Assert.DoesNotContain("zx-body", output, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path)); // nothing stored
    }

    [Fact]
    public async Task Graph_dry_run_reads_the_window_through_an_audited_runtime_and_stores_no_cursor()
    {
        using var dir = new TempDir();
        var config = GraphConfig(dir, networkEnabled: true);
        var secrets = Fixtures.Secrets();
        var graph = new FakeGraph().EnqueueFile("delta-page1.json").EnqueueFile("delta-page2.json");
        var data = Path.Combine(dir.Path, "data");
        var (code, output, err) = await Run((o, e) => MailCommands.CollectAsync(["--source", "mail", "--dry-run", "--config-dir", config, "--data-dir", data], Env(config, data, secrets, graph), o, e, CancellationToken.None));

        Assert.True(code == 0, err);
        Assert.Contains("messages=6", output, StringComparison.Ordinal);
        using var runtime = await BoardRuntime.OpenAsync(new BoardPaths(data, config), secrets, new FakeClock(), CancellationToken.None);
        Assert.Null(await runtime.Store.State.GetAsync(DeltaCursor.Key, CancellationToken.None));
        Assert.Equal(0, await runtime.Store.Events.CountAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("--source mail")]
    [InlineData("--source datto --dry-run")]
    [InlineData("--dry-run")]
    [InlineData("--source mail --dry-run --bogus")]
    public async Task Collect_usage_errors_exit_2(string line)
    {
        var args = line.Split(' ');
        using var dir = new TempDir();
        var (code, _, err) = await Run((o, e) => MailCommands.CollectAsync(args, Env(Repo.Mail("config"), dir.Path, new InMemorySecretStore()), o, e, CancellationToken.None));
        Assert.Equal(2, code);
        Assert.Contains("usage", err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Collect_with_mail_off_exits_2()
    {
        using var dir = new TempDir();
        var (code, _, err) = await Run((o, e) => MailCommands.CollectAsync(["--source", "mail", "--dry-run"], Env(dir.Path, dir.Path, new InMemorySecretStore()), o, e, CancellationToken.None));
        Assert.Equal(2, code);
        Assert.Contains("off", err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_passes_on_the_fixture_eml_config_and_warns_about_shared_domains()
    {
        using var dir = new TempDir();
        var (code, output, _) = await Run((o, e) => MailCommands.DoctorAsync(["mail"], Env(Repo.Mail("config"), dir.Path, new InMemorySecretStore()), o, e, CancellationToken.None));
        Assert.Equal(0, code);
        Assert.Contains("OK    eml folder exists", output, StringComparison.Ordinal);
        Assert.Contains("WARN  eml files: 8, unreadable: 1", output, StringComparison.Ordinal);
        Assert.Contains("WARN  domains claimed by more than one client (mail from them is left unmatched): shared-office.example", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_flags_a_disabled_destination_and_a_missing_secret_without_going_online()
    {
        using var dir = new TempDir();
        var config = GraphConfig(dir, networkEnabled: false);
        var graph = new FakeGraph();
        var (code, output, _) = await Run((o, e) => MailCommands.DoctorAsync(["mail", "--online"], Env(config, Path.Combine(dir.Path, "data"), new InMemorySecretStore(), graph), o, e, CancellationToken.None));
        Assert.Equal(1, code);
        Assert.Contains("FAIL  network.yaml: m365-graph is disabled", output, StringComparison.Ordinal);
        Assert.Contains("FAIL  secret mail-graph-client-secret is not set", output, StringComparison.Ordinal);
        Assert.Empty(graph.Requests);
    }

    [Fact]
    public async Task Doctor_online_checks_token_and_folder()
    {
        using var dir = new TempDir();
        var config = GraphConfig(dir, networkEnabled: true);
        var graph = new FakeGraph().Enqueue(System.Net.HttpStatusCode.OK, """{"id":"inbox-id","totalItemCount":42}""");
        var (code, output, _) = await Run((o, e) => MailCommands.DoctorAsync(["mail", "--online"], Env(config, Path.Combine(dir.Path, "data"), Fixtures.Secrets(), graph), o, e, CancellationToken.None));
        Assert.Equal(0, code);
        Assert.Contains("OK    graph: token ok, folder 'inbox' readable, 42 item(s)", output, StringComparison.Ordinal);
        Assert.Contains("/mailFolders/inbox?$select=id,totalItemCount", graph.Requests[^1].Uri.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_online_reports_access_denied_as_a_failure()
    {
        using var dir = new TempDir();
        var config = GraphConfig(dir, networkEnabled: true);
        var graph = new FakeGraph().Enqueue(System.Net.HttpStatusCode.Forbidden, """{"error":{"code":"ErrorAccessDenied"}}""");
        var (code, output, _) = await Run((o, e) => MailCommands.DoctorAsync(["mail", "--online"], Env(config, Path.Combine(dir.Path, "data"), Fixtures.Secrets(), graph), o, e, CancellationToken.None));
        Assert.Equal(1, code);
        Assert.Contains("ErrorAccessDenied", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_without_mail_verb_is_usage()
    {
        using var dir = new TempDir();
        var (code, _, _) = await Run((o, e) => MailCommands.DoctorAsync(["datto"], Env(dir.Path, dir.Path, new InMemorySecretStore()), o, e, CancellationToken.None));
        Assert.Equal(2, code);
    }
}

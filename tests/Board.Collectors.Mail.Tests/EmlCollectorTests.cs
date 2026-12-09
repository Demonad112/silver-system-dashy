using Board.Collectors.Mail.Eml;
using Board.Collectors.Mail.Graph;
using Board.Core.Clients;
using Board.Platform.Collectors;

namespace Board.Collectors.Mail.Tests;

public sealed class EmlCollectorTests
{
    private static readonly CollectorContext Context = new(Array.Empty<ClientRecord>(), Fixtures.Now);

    private static EmlFolderCollector Build(string folder, Board.Platform.Secrets.ISecretStore secrets, HashSet<string>? persisted = null, EmlIndex? index = null) =>
        new(folder, Fixtures.Factory(secrets), TimeSpan.FromDays(30), index ?? new EmlIndex(), (id, _) => Task.FromResult(persisted?.Contains(id) ?? false));

    [Fact]
    public async Task Eml_mode_produces_identical_events_to_graph_mode_for_the_same_messages()
    {
        var secrets = Fixtures.Secrets();
        var graph = new FakeGraph().EnqueueFile("delta-page1.json").EnqueueFile("delta-page2.json");
        var graphCollector = new GraphMailCollector(
            new GraphMailReader(Fixtures.Transport(graph, secrets), Fixtures.Graph),
            new DeltaCursor(new MemoryMailState(), (_, _) => Task.FromResult(false)),
            Fixtures.Factory(secrets),
            TimeSpan.FromDays(30));

        var fromGraph = await graphCollector.CollectAsync(Context, CancellationToken.None);
        var fromEml = await Build(Repo.Mail("eml"), secrets).CollectAsync(Context, CancellationToken.None);

        Assert.Equal(6, fromEml.Count);
        Assert.Equal(fromGraph, fromEml);
    }

    [Fact]
    public async Task Skips_malformed_and_out_of_window_files_and_ignores_other_extensions()
    {
        var collector = Build(Repo.Mail("eml"), Fixtures.Secrets());
        var events = await collector.CollectAsync(Context, CancellationToken.None);
        Assert.DoesNotContain(events, e => e.Pointer.Id.Contains("m007", StringComparison.Ordinal));
        Assert.Equal(new MailRunStats(6, 4, 1, 1, 1), collector.LastRun);
    }

    [Fact]
    public async Task Files_are_not_re_emitted_once_their_events_are_stored()
    {
        using var dir = new TempDir();
        File.Copy(Repo.Mail("eml", "01.eml"), Path.Combine(dir.Path, "01.eml"));
        var persisted = new HashSet<string>(StringComparer.Ordinal);
        var collector = Build(dir.Path, Fixtures.Secrets(), persisted);

        var first = await collector.CollectAsync(Context, CancellationToken.None);
        Assert.Single(first);

        // not stored yet (host failure): emitted again
        Assert.Single(await collector.CollectAsync(Context, CancellationToken.None));

        persisted.Add(first[0].Id);
        Assert.Empty(await collector.CollectAsync(Context, CancellationToken.None));

        File.Copy(Repo.Mail("eml", "02.eml"), Path.Combine(dir.Path, "02.eml"));
        var next = await collector.CollectAsync(Context, CancellationToken.None);
        Assert.Equal("birch-plumbing", Assert.Single(next).ClientId);
    }

    [Fact]
    public async Task Missing_folder_fails_the_run_so_the_host_backs_off()
    {
        var collector = Build(Path.Combine(Path.GetTempPath(), "board-missing-" + Guid.NewGuid().ToString("N")), Fixtures.Secrets());
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => collector.CollectAsync(Context, CancellationToken.None));
    }

    [Fact]
    public void Preview_ignores_what_runs_have_seen()
    {
        var collector = Build(Repo.Mail("eml"), Fixtures.Secrets());
        var (events, stats) = collector.Preview(Fixtures.Now, CancellationToken.None);
        Assert.Equal(6, events.Count);
        Assert.Equal(1, stats.Skipped);
    }
}

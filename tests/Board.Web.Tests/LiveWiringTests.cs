using Board.Collectors.Mail;
using Board.Platform.Collectors;
using Board.Platform.Hosting;
using Board.Platform.Secrets;
using Board.Shell;
using Board.Web.Model;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Web.Tests;

/// <summary>B05 wire-up acceptance: collected mail reaches the board as real, classified events.</summary>
public sealed class LiveWiringTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private const int UnmatchedInFixtures = 2; // 01-06 in the window, 4 matched: one unknown domain, one shared-domain tie

    [Fact]
    public async Task Collected_mail_shows_up_on_the_live_board_classified_and_audited_once()
    {
        var root = FindRepo();
        var dir = Path.Combine(Path.GetTempPath(), "board-b05-live-" + Guid.NewGuid().ToString("N"));
        var config = Path.Combine(dir, "config");
        Directory.CreateDirectory(Path.Combine(config, "clients"));
        foreach (var f in Directory.GetFiles(Path.Combine(root, "testdata", "mail", "config", "clients")))
        {
            File.Copy(f, Path.Combine(config, "clients", Path.GetFileName(f)));
        }

        await File.WriteAllTextAsync(Path.Combine(config, "mail.yaml"), $"version: 1\nmode: eml\neml:\n  folder: '{Path.Combine(root, "testdata", "mail", "eml")}'\n");
        try
        {
            var clock = new FixedClock(Now);
            using var runtime = await BoardRuntime.OpenAsync(new BoardPaths(Path.Combine(dir, "data"), config), new InMemorySecretStore(), clock, CancellationToken.None);
            var services = new ServiceCollection();
            services.AddBoardPlatform(runtime, clock);
            services.AddBoardMail(runtime);
            services.AddBoardUi(new ShellOptions(false, false, true, 0, Path.Combine(root, "rules", "default")), runtime);
            await using var provider = services.BuildServiceProvider();
            var cache = provider.GetRequiredService<BoardDataCache>();

            var before = await cache.GetAsync(CancellationToken.None);
            Assert.Equal(StoreBoardDataSource.Label, before.SourceLabel);
            Assert.Empty(before.Events);
            Assert.Equal(3, before.Clients.Count);

            Assert.Equal(1, await provider.GetRequiredService<CollectorHost>().TickAsync(CancellationToken.None));

            var after = await cache.GetAsync(CancellationToken.None); // the ingest invalidated the cache
            Assert.Equal(4, after.Events.Count); // matched mail only; unmatched/ambiguous stay off the client board
            var unmatched = provider.GetRequiredService<IUnmatchedMailSource>(); // B06d: ...and are counted instead
            Assert.Equal(UnmatchedInFixtures, await unmatched.CountAsync(Now - StoreBoardDataSource.Window, CancellationToken.None));
            Assert.Equal(UnmatchedInFixtures, (await unmatched.ListAsync(Now - StoreBoardDataSource.Window, 100, CancellationToken.None)).Count);
            Assert.NotEmpty(after.Threads);
            var outage = after.Events.Single(e => e.Event.Subject == "Server down - nobody can log in");
            Assert.Equal("alder-roofing", outage.Event.ClientId);
            Assert.True(outage.Classification.Score > 0);
            var vip = after.Events.Single(e => e.Event.Pointer.Id == "<m003.synthetic@freemail.example>");
            Assert.Contains(vip.Classification.Explanation.Hits, h => h.RuleId == "mail.vip-sender"); // sender hash matches the hashed vip_senders

            await cache.InvalidateAsync(CancellationToken.None);
            await cache.GetAsync(CancellationToken.None);
            var classifyEntries = (await runtime.Audit.ReadAsync(0, 10_000, CancellationToken.None)).Count(e => e.Action == "classify");
            Assert.Equal(4, classifyEntries); // reloads do not re-audit the same events
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string FindRepo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Board.sln")))
        {
            d = d.Parent;
        }

        return d?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

using Board.Web.Model;
using Board.Web.Rendering;

namespace Board.Web.Tests;

/// <summary>Verify snapshots of the rendered partials (fixed data, fixed clock, UTC).</summary>
public class SnapshotTests
{
    private static readonly BoardPages Pages = new(new BoardWebOptions { TimeZone = TimeZoneInfo.Utc });

    private static Task Check(string html, string name) =>
        Verify(html, extension: "html").UseDirectory("Snapshots").UseFileName(name);

    private static RankedBoard RankedBoardFixture()
    {
        var snoozes = new Dictionary<string, Snooze> { ["dun"] = SnoozeStore.Create("dun", 24, "Owner on holiday", TestData.AsOf.AddHours(-1)) };
        return Ranker.Rank(TestData.Build(), snoozes, TestData.AsOf, Ranker.DefaultWindow);
    }

    [Fact]
    public Task RankedView() => Check(Pages.RankedBody(RankedBoardFixture()), "ranked");

    [Fact]
    public Task TilesView() => Check(Pages.TilesBody(RankedBoardFixture()), "tiles");

    [Fact]
    public Task Timeline() => Check(
        Pages.TimelineBody(Ranker.Timeline(TestData.Build(), TestData.AsOf, Ranker.DefaultWindow, false, null, 50), false, TestData.AsOf),
        "timeline");

    [Fact]
    public Task Client()
    {
        var data = TestData.Build();
        var board = RankedBoardFixture();
        var ranked = board.NeedsMe.Single(r => r.Client.Id == "ald");
        var items = Ranker.Timeline(data, TestData.AsOf, TimeSpan.FromDays(30), true, "ald", 50);
        var notes = new[] { new ClientNote("ald", TestData.AsOf.AddMinutes(-30), "Called owner, reboot tonight") };
        return Check(Pages.ClientBody(TestData.Alder, ranked, null, items, notes, null), "client");
    }

    [Fact]
    public Task Frame() => Check(
        Pages.Page(
            new PageChrome("Ranked", "ranked", "Test data", AuditBadge.From(new Board.Audit.AuditStatus(Board.Audit.AuditState.Ok, 12, null, string.Empty, TestData.AsOf), 0), new StaticExposure().Current(), [TestData.Alder, TestData.Birch]),
            "<h1>Body</h1>\n"),
        "frame");

    [Fact]
    public Task Lock() => Check(BoardPages.LockPage(), "lock");
}

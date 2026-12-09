using Board.Rules.Model;
using Board.Web.Model;

namespace Board.Web.Tests;

public class RankerTests
{
    private static readonly IReadOnlyDictionary<string, Snooze> NoSnoozes = new Dictionary<string, Snooze>();

    [Fact]
    public void Red_outranks_amber_and_amber_outranks_quiet()
    {
        var board = Ranker.Rank(TestData.Build(), NoSnoozes, TestData.AsOf, Ranker.DefaultWindow);

        Assert.Equal(["ald", "ced", "bir"], board.NeedsMe.Select(r => r.Client.Id));
        Assert.Equal(Level.Red, board.NeedsMe[0].Level);
        Assert.Equal(["dun", "elm"], board.Quiet.Select(r => r.Client.Id));
        Assert.Equal([1, 2, 3, 4, 5], board.NeedsMe.Concat(board.Quiet).Select(r => r.Rank));
    }

    [Fact]
    public void Every_ranked_client_has_a_reason()
    {
        var board = Ranker.Rank(TestData.Build(), NoSnoozes, TestData.AsOf, Ranker.DefaultWindow);

        Assert.All(board.NeedsMe.Concat(board.Quiet), r => Assert.False(string.IsNullOrWhiteSpace(r.Reason)));
    }

    [Fact]
    public void Reason_names_top_rule_and_counts()
    {
        var board = Ranker.Rank(TestData.Build(), NoSnoozes, TestData.AsOf, Ranker.DefaultWindow);
        var alder = board.NeedsMe.Single(r => r.Client.Id == "ald");

        Assert.StartsWith("Server offline (+50); Datto critical (+40)", alder.Reason, StringComparison.Ordinal);
        Assert.EndsWith("1 red", alder.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Correlated_events_count_as_one_thread()
    {
        var board = Ranker.Rank(TestData.Build(), NoSnoozes, TestData.AsOf, Ranker.DefaultWindow);

        Assert.Equal(new LevelCounts(1, 0, 0), board.NeedsMe.Single(r => r.Client.Id == "ald").Counts);
    }

    [Fact]
    public void Items_outside_the_window_do_not_rank()
    {
        var board = Ranker.Rank(TestData.Build(), NoSnoozes, TestData.AsOf, Ranker.DefaultWindow);
        var elm = board.Quiet.Single(r => r.Client.Id == "elm");

        Assert.Equal(Level.Noise, elm.Level);
        Assert.Equal("Nothing needs you in the last 24 h", elm.Reason);
        Assert.Null(elm.LastAt);
    }

    [Fact]
    public void Wider_window_brings_old_items_back()
    {
        var board = Ranker.Rank(TestData.Build(), NoSnoozes, TestData.AsOf, TimeSpan.FromHours(48));

        Assert.Contains(board.NeedsMe, r => r.Client.Id == "elm" && r.Level == Level.Red);
    }

    [Fact]
    public void Noise_only_client_is_quiet_with_reason()
    {
        var board = Ranker.Rank(TestData.Build(), NoSnoozes, TestData.AsOf, Ranker.DefaultWindow);
        var dun = board.Quiet.Single(r => r.Client.Id == "dun");

        Assert.Equal(Level.Info, dun.Level);
        Assert.Contains("Patches pending", dun.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Snoozed_client_leaves_ranking_until_expiry()
    {
        var data = TestData.Build();
        var snooze = SnoozeStore.Create("ald", 4, "Waiting on ISP", TestData.AsOf);
        var snoozes = new Dictionary<string, Snooze> { ["ald"] = snooze };

        var during = Ranker.Rank(data, snoozes, TestData.AsOf.AddHours(1), Ranker.DefaultWindow);
        Assert.DoesNotContain(during.NeedsMe, r => r.Client.Id == "ald");
        var s = Assert.Single(during.Snoozed);
        Assert.Equal("Waiting on ISP", s.Reason);
        Assert.Equal(Level.Red, s.LevelBeneath);

        var after = Ranker.Rank(data, snoozes, TestData.AsOf.AddHours(4), Ranker.DefaultWindow);
        Assert.Empty(after.Snoozed);
    }

    [Fact]
    public void Unmatched_events_do_not_create_clients()
    {
        var board = Ranker.Rank(TestData.Build(), NoSnoozes, TestData.AsOf, Ranker.DefaultWindow);

        Assert.Equal(5, board.NeedsMe.Count + board.Quiet.Count);
    }

    [Fact]
    public void Timeline_is_newest_first_and_hides_noise_by_default()
    {
        var data = TestData.Build();
        var items = Ranker.Timeline(data, TestData.AsOf, Ranker.DefaultWindow, includeNoise: false, null, 100);

        Assert.Equal(items.OrderByDescending(i => i.At).Select(i => i.EventId), items.Select(i => i.EventId));
        Assert.DoesNotContain(items, i => i.Level == Level.Noise);
        Assert.Contains(items, i => i.ClientId is null);

        var all = Ranker.Timeline(data, TestData.AsOf, Ranker.DefaultWindow, includeNoise: true, null, 100);
        Assert.Contains(all, i => i.Level == Level.Noise);
    }

    [Fact]
    public void Timeline_filters_by_client_and_limit()
    {
        var data = TestData.Build();

        var ald = Ranker.Timeline(data, TestData.AsOf, TimeSpan.FromDays(30), includeNoise: true, "ald", 100);
        Assert.Equal(2, ald.Count);
        Assert.All(ald, i => Assert.Equal("Alder Roofing", i.ClientName));

        Assert.Single(Ranker.Timeline(data, TestData.AsOf, TimeSpan.FromDays(30), includeNoise: true, null, 1));
    }

    [Fact]
    public void Window_must_be_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Ranker.Rank(TestData.Build(), NoSnoozes, TestData.AsOf, TimeSpan.Zero));
    }
}

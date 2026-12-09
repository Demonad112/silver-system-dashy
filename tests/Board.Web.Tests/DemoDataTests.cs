using Board.DemoData;
using Board.Web.Model;

namespace Board.Web.Tests;

public class DemoDataTests
{
    private static readonly DateTimeOffset End = new(2026, 12, 9, 7, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Generates_75_clients_over_30_days_ending_at_end()
    {
        var set = DemoDataGenerator.Generate(End);

        Assert.Equal(75, set.Clients.Count);
        Assert.Equal(75, set.Clients.Select(c => c.Id).Distinct().Count());
        Assert.Equal(75, set.Clients.Select(c => c.Name).Distinct().Count());
        Assert.True(set.Events.Count >= 30 * DemoDataGenerator.DefaultEventsPerDay);
        Assert.All(set.Events, e => Assert.InRange(e.At, End.AddDays(-30), End));
        Assert.True(set.Events[0].At < End.AddDays(-29));
        Assert.Equal(set.Events.Count, set.Events.Select(e => e.Id).Distinct().Count());
    }

    [Fact]
    public void Same_seed_and_end_give_identical_data()
    {
        var a = DemoDataGenerator.Generate(End);
        var b = DemoDataGenerator.Generate(End);

        Assert.Equal(a.Events, b.Events);
        Assert.NotEqual(a.Events.Select(e => e.Id), DemoDataGenerator.Generate(End, seed: 1).Events.Select(e => e.Id));
    }

    [Fact]
    public void Demo_subjects_hold_no_addresses_or_urls()
    {
        var set = DemoDataGenerator.Generate(End);

        Assert.All(set.Events, e =>
        {
            Assert.DoesNotContain("@", e.Subject, StringComparison.Ordinal);
            Assert.DoesNotContain("://", e.Subject, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Demo_source_classifies_with_real_rules_and_audits_once()
    {
        var audit = new RecordingAudit();
        var source = new DemoBoardDataSource(RulesLocator.Find(null), audit);

        var data = await source.LoadAsync(End, CancellationToken.None);

        Assert.Equal(DemoBoardDataSource.Label, data.SourceLabel);
        Assert.Equal(75, data.Clients.Count);
        Assert.NotEmpty(data.Threads);
        Assert.Contains(data.Events, e => e.Classification.Level == Board.Rules.Model.Level.Red);
        var record = Assert.Single(audit.Records);
        Assert.Equal("classify", record.Action);
        Assert.Contains(data.RuleHash, record.Detail, StringComparison.Ordinal);

        var board = Ranker.Rank(data, new Dictionary<string, Snooze>(), End, Ranker.DefaultWindow);
        Assert.All(board.NeedsMe.Concat(board.Quiet), r => Assert.False(string.IsNullOrWhiteSpace(r.Reason)));
        Assert.InRange(board.NeedsMe.Count, 5, 45);
    }

    [Fact]
    public void Rules_locator_rejects_missing_explicit_dir()
    {
        Assert.Throws<DirectoryNotFoundException>(() => RulesLocator.Find(Path.Combine(Path.GetTempPath(), "no-such-rules-dir-b06")));
    }

    [Fact]
    public void Demo_exposure_is_all_off()
    {
        Assert.All(new DemoExposureBudget().Current(), p => Assert.False(p.Enabled));
    }
}

using Board.Core.Calls;
using Board.Store;

namespace Board.Collectors.Calls.Tests;

public class ReconcileTests
{
    private static readonly TimeZoneInfo Mountain = Fixtures.Utc7;

    private static CarrierCsvRead Fixture()
    {
        using var r = new StreamReader(Repo.Calls("carrier-statement.csv"));
        return CarrierCsvReader.Read(r, Mountain);
    }

    [Fact]
    public void Carrier_csv_parses_local_times_durations_and_skips_bad_rows_by_line()
    {
        var read = Fixture();

        Assert.Equal([4], read.SkippedLines);
        Assert.Equal(6, read.Calls.Count);
        var first = read.Calls[0];
        Assert.Equal(2, first.Line);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero), first.At);
        Assert.Equal(754, first.DurationSeconds);
        Assert.Equal(CallDirection.Outgoing, first.Direction);
        Assert.Equal("4035550100", first.Number);
    }

    [Theory]
    [InlineData("1:02:03", false, 3723)]
    [InlineData("12:34", false, 754)]
    [InlineData("75", false, 75)]
    [InlineData("2.5", true, 150)]
    [InlineData("3", true, 180)]
    public void Durations_parse(string text, bool minutes, int seconds)
    {
        Assert.True(CarrierCsvReader.TryDuration(text, minutes, out var s));
        Assert.Equal(seconds, s);
    }

    [Fact]
    public void Csv_with_quoted_commas_and_a_combined_datetime_column()
    {
        const string csv = "\"Start Time\",\"Phone Number\",\"Duration (min)\",Direction,Notes\n\"2026-12-01 08:00\",\"(403) 555-0100\",3,OUT,\"a, b\"\n";
        var read = CarrierCsvReader.Read(new StringReader(csv), Mountain);

        var call = Assert.Single(read.Calls);
        Assert.Equal(180, call.DurationSeconds);
        Assert.Equal(CallDirection.Outgoing, call.Direction);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero), call.At);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Date,Time,Duration\n")]
    [InlineData("Number,Duration\n")]
    public void Csv_without_the_needed_columns_is_refused(string csv)
    {
        Assert.Throws<InvalidDataException>(() => CarrierCsvReader.Read(new StringReader(csv), Mountain));
    }

    [Fact]
    public void Flags_connected_calls_with_no_draft_and_matches_by_number_or_client()
    {
        var factory = Fixtures.Factory();
        var calls = Fixture().Calls.Select(c =>
        {
            var (hash, last4, client) = factory.Identify(c.Number);
            return new ReconcileCall(c.Line.ToString(System.Globalization.CultureInfo.InvariantCulture), c.At, c.DurationSeconds, c.Direction, hash, last4, client);
        }).ToList();
        var byLine = calls.ToDictionary(c => c.Key);
        var drafts = new List<TimeDraftHeader>
        {
            // Line 2 (acme, 08:00 MT) logged by number, 5 minutes later.
            new("d-number", "e1", "acme", byLine["2"].NumberHash, byLine["2"].At.AddMinutes(5), 13),

            // Line 5 (bir, 09:35 MT) logged without a number but for the client.
            new("d-client", "e2", "bir", null, byLine["5"].At.AddMinutes(-3), 21),

            // Outside the 15-minute window of line 7: does not count.
            new("d-late", "e3", "acme", byLine["7"].NumberHash, byLine["7"].At.AddMinutes(40), 30),
        };

        var rows = Reconciler.Reconcile(calls, drafts, TimeSpan.FromMinutes(15), 60).ToDictionary(r => r.Call.Key);

        Assert.Equal(ReconcileStatus.Logged, rows["2"].Status);
        Assert.Equal("d-number", rows["2"].DraftId);
        Assert.Equal(ReconcileStatus.Logged, rows["5"].Status);
        Assert.Equal(ReconcileStatus.NoTimeLogged, rows["3"].Status); // acme office, 5:12, no draft
        Assert.Equal(ReconcileStatus.Short, rows["6"].Status);        // 45 s
        Assert.Equal(ReconcileStatus.NoTimeLogged, rows["7"].Status); // 30 min, draft 40 min later
        Assert.Equal(ReconcileStatus.Short, rows["8"].Status);        // 30 s
        Assert.Equal(["3", "7"], rows.Values.Where(r => r.Status == ReconcileStatus.NoTimeLogged).Select(r => r.Call.Key).Order());
    }

    [Fact]
    public void One_draft_covers_one_call_nearest_first()
    {
        var at = Fixtures.Now;
        var calls = new[]
        {
            new ReconcileCall("a", at, 600, CallDirection.Outgoing, "h", "0100", "acme"),
            new ReconcileCall("b", at.AddMinutes(10), 600, CallDirection.Outgoing, "h", "0100", "acme"),
        };
        var rows = Reconciler.Reconcile(calls, [new TimeDraftHeader("d", "e", "acme", "h", at.AddMinutes(9), 10)], TimeSpan.FromMinutes(15), 60);

        Assert.Equal(ReconcileStatus.NoTimeLogged, rows.Single(r => r.Call.Key == "a").Status);
        Assert.Equal(ReconcileStatus.Logged, rows.Single(r => r.Call.Key == "b").Status);
    }

    [Fact]
    public void Missed_and_zero_length_calls_are_not_connected()
    {
        var at = Fixtures.Now;
        var rows = Reconciler.Reconcile(
            [new ReconcileCall("m", at, 120, CallDirection.Missed, "h", null, null), new ReconcileCall("z", at, 0, CallDirection.Incoming, "h", null, null)],
            [],
            TimeSpan.FromMinutes(15),
            60);
        Assert.All(rows, r => Assert.Equal(ReconcileStatus.NotConnected, r.Status));
    }
}

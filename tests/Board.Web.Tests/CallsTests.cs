using System.Net;
using Board.Collectors.Calls;
using Board.Core.Calls;
using Board.Core.Clients;
using Board.Core.Security;
using Board.Platform.Secrets;
using Board.Shell;
using Board.Store;
using Board.Web.Model;
using Board.Web.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Web.Tests;

/// <summary>B07 quick-log: form, save (audit first, fail closed), validation, calls page.</summary>
public class CallsTests
{
    private static string StartedField(string html)
    {
        const string marker = "name=\"started\" value=\"";
        var i = html.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        return WebUtility.HtmlDecode(html[i..html.IndexOf('"', i)]);
    }

    [Fact]
    public async Task Form_lists_clients_focuses_the_client_and_carries_the_server_start_time()
    {
        await using var h = await WebHarness.StartAsync();

        var html = await h.Client.GetStringAsync("/calls/new");

        Assert.Contains("<select id=\"call-client\" name=\"client\" autofocus>", html, StringComparison.Ordinal);
        Assert.Contains("<option value=\"ald\">Alder Roofing</option>", html, StringComparison.Ordinal);
        Assert.Equal(TestData.AsOf, DateTimeOffset.Parse(StartedField(html), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Contains(h.Audit.Records, r => r.Action == "view" && r.Subject == "board:calls.new");
    }

    [Fact]
    public async Task Saving_audits_first_then_logs_elapsed_minutes_and_shows_the_saved_call()
    {
        await using var h = await WebHarness.StartAsync();
        var started = StartedField(await h.Client.GetStringAsync("/calls/new"));
        h.Clock.Now = TestData.AsOf.AddMinutes(7).AddSeconds(30);

        var res = await h.PostFormAsync("/calls", new Dictionary<string, string>
        {
            ["started"] = started,
            ["client"] = "ald",
            ["summary"] = "Reset VPN for front desk",
            ["direction"] = "incoming",
            ["number"] = "(403) 555-0100",
            ["minutes"] = string.Empty,
        });

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/calls?saved=", res.Headers.Location?.OriginalString, StringComparison.Ordinal);
        var audit = Assert.Single(h.Audit.Records, r => r.Action == "call.log");
        Assert.Equal("client:ald", audit.Subject);
        Assert.Equal("direction=incoming;minutes=8;number=1;summary_len=24", audit.Detail);

        var page = await h.Client.GetStringAsync(res.Headers.Location!.OriginalString);
        Assert.Contains("Call saved: Alder Roofing, 8 min draft time entry.", page, StringComparison.Ordinal);
        Assert.Contains("…0100", page, StringComparison.Ordinal);
        Assert.DoesNotContain("555-0100", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Reset VPN", page, StringComparison.Ordinal);
        Assert.Contains(h.Audit.Records, r => r.Action == "view" && r.Subject == "board:calls");
    }

    [Fact]
    public async Task Typed_minutes_win_over_the_timer()
    {
        var log = new InMemoryCallLog();
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<ICallLog>(log));

        await h.PostFormAsync("/calls", new Dictionary<string, string> { ["client"] = "bir", ["minutes"] = "25", ["started"] = TestData.AsOf.ToString("o") });

        var call = Assert.Single(await log.RecentAsync(TestData.AsOf.AddDays(-1), 10, CancellationToken.None));
        Assert.Equal(25, call.DraftMinutes);
        Assert.Equal(25 * 60, call.DurationSeconds);
        Assert.Equal(TestData.AsOf.AddMinutes(-25), call.At);
        Assert.Equal(CallDirection.Outgoing, call.Direction);
    }

    [Fact]
    public async Task No_client_is_allowed_and_logs_at_least_one_minute()
    {
        var log = new InMemoryCallLog();
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<ICallLog>(log));

        var res = await h.PostFormAsync("/calls", new Dictionary<string, string> { ["client"] = string.Empty, ["started"] = TestData.AsOf.ToString("o") });

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var call = Assert.Single(await log.RecentAsync(TestData.AsOf.AddDays(-1), 10, CancellationToken.None));
        Assert.Null(call.ClientId);
        Assert.Equal(1, call.DraftMinutes);
        Assert.Equal("call:unmatched", Assert.Single(h.Audit.Records, r => r.Action == "call.log").Subject);
    }

    [Theory]
    [InlineData("client", "nobody", "Pick a client")]
    [InlineData("minutes", "0", "Minutes must be")]
    [InlineData("minutes", "abc", "Minutes must be")]
    [InlineData("minutes", "1441", "Minutes must be")]
    [InlineData("number", "403-555-CALL", "digits, spaces")]
    [InlineData("direction", "sideways", "Direction must be")]
    public async Task Invalid_input_is_rejected_and_nothing_is_logged(string field, string value, string message)
    {
        var log = new InMemoryCallLog();
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<ICallLog>(log));
        var form = new Dictionary<string, string> { ["client"] = "ald", ["started"] = TestData.AsOf.ToString("o"), [field] = value };

        var res = await h.PostFormAsync("/calls", form);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains(message, await res.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(await log.RecentAsync(TestData.AsOf.AddDays(-1), 10, CancellationToken.None));
        Assert.DoesNotContain(h.Audit.Records, r => r.Action == "call.log");
    }

    [Fact]
    public async Task A_too_long_summary_is_rejected()
    {
        await using var h = await WebHarness.StartAsync();
        var res = await h.PostFormAsync("/calls", new Dictionary<string, string> { ["summary"] = new string('x', QuickLog.MaxSummaryLength + 1) });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task A_future_or_stale_start_time_is_not_trusted()
    {
        var log = new InMemoryCallLog();
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<ICallLog>(log));

        await h.PostFormAsync("/calls", new Dictionary<string, string> { ["client"] = "ald", ["started"] = TestData.AsOf.AddHours(1).ToString("o") });
        await h.PostFormAsync("/calls", new Dictionary<string, string> { ["client"] = "ald", ["started"] = TestData.AsOf.AddDays(-2).ToString("o") });

        Assert.All(await log.RecentAsync(TestData.AsOf.AddDays(-3), 10, CancellationToken.None), c => Assert.Equal((TestData.AsOf, 1), (c.At, c.DraftMinutes!.Value)));
    }

    [Fact]
    public async Task Audit_failure_returns_503_and_saves_nothing()
    {
        var log = new InMemoryCallLog();
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<ICallLog>(log));
        h.Audit.FailAppends = true;

        var res = await h.PostFormAsync("/calls", new Dictionary<string, string> { ["client"] = "ald" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Empty(await log.RecentAsync(TestData.AsOf.AddDays(-1), 10, CancellationToken.None));
    }

    [Fact]
    public async Task Cross_origin_posts_are_refused()
    {
        await using var h = await WebHarness.StartAsync();
        var res = await h.PostFormAsync("/calls", new Dictionary<string, string> { ["client"] = "ald" }, origin: "http://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.DoesNotContain(h.Audit.Records, r => r.Action == "call.log");
    }

    [Fact]
    public async Task Calls_page_shows_flags_and_hides_numbers()
    {
        var pages = new BoardPages(new BoardWebOptions { TimeZone = TimeZoneInfo.Utc });
        var at = TestData.AsOf;
        var html = pages.CallsBody(
            [
                new LoggedCall("e1", at, "ald", CallDirection.Outgoing, 754, "0100", CallOrigin.Xml, CallTimeStatus.NoTimeLogged, null),
                new LoggedCall("e2", at.AddHours(-1), "bir", CallDirection.Incoming, 300, "0150", CallOrigin.Manual, CallTimeStatus.Logged, 5),
                new LoggedCall("e3", at.AddHours(-2), null, CallDirection.Missed, 0, null, CallOrigin.Xml, CallTimeStatus.NotConnected, null),
            ],
            [TestData.Alder, TestData.Birch],
            null);

        await Verify(html, extension: "html").UseDirectory("Snapshots").UseFileName("calls");
    }

    [Fact]
    public Task Quick_log_form_snapshot() =>
        Verify(new BoardPages(new BoardWebOptions { TimeZone = TimeZoneInfo.Utc }).QuickLogBody([TestData.Birch, TestData.Alder], TestData.AsOf, "Pick a client from the list, or choose no client."), extension: "html")
            .UseDirectory("Snapshots").UseFileName("quick-log");

    [Fact]
    public async Task Store_call_log_saves_event_and_draft_and_reconciles_imported_calls()
    {
        var dir = Path.Combine(Path.GetTempPath(), "board-web-calls-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = await BoardStore.OpenAsync(Path.Combine(dir, "board.db"), new StaticKeyProvider(Enumerable.Repeat((byte)3, IKeyProvider.KeyLength).ToArray()), CancellationToken.None);
            var clients = new[] { new Board.Config.ClientConfig("ald", "Alder Roofing", PrivacyTier.Standard, CollectionMode.Api, false, [], [], [], null, null, [], ["403 555 0100"]) };
            var factory = new CallEventFactory(new NumberHasher(new InMemorySecretStore()), new NumberMatcher(clients, "1"), "1");
            var log = new StoreCallLog(store, factory, CallsSettings.Defaults, new FixedClock(TestData.AsOf));
            var at = TestData.AsOf.AddHours(-3);

            // Two imported calls from the phone: the first gets covered by the quick-log below, the second does not.
            var (e1, c1) = factory.FromImport(new RawCall("4035550100", at, 600, CallDirection.Outgoing));
            var (e2, c2) = factory.FromImport(new RawCall("4035550100", at.AddHours(2), 900, CallDirection.Incoming));
            await store.Calls.RecordAsync([c1, c2], CancellationToken.None);
            await store.Events.UpsertAsync([e1, e2], CancellationToken.None);

            var saved = await log.LogAsync(new QuickLogEntry("ald", CallDirection.Outgoing, "+1 (403) 555-0100", at.AddMinutes(2), 600, 10, "ZZ-SUMMARY"), CancellationToken.None);

            var ev = await store.Events.GetAsync(saved.EventId, CancellationToken.None);
            Assert.NotNull(ev);
            Assert.Equal((Board.Core.Events.Source.Call, Board.Core.Events.Kind.Call, "ald"), (ev.Source, ev.Kind, ev.ClientId));
            Assert.Equal("Outgoing call (logged), 10 min (…0100)", ev.Subject);

            var recent = await log.RecentAsync(at.AddDays(-1), 50, CancellationToken.None);
            Assert.Equal(3, recent.Count);
            Assert.Equal(CallTimeStatus.Logged, recent.Single(c => c.EventId == e1.Id).Status);
            Assert.Equal(10, recent.Single(c => c.EventId == e1.Id).DraftMinutes);
            Assert.Equal(CallTimeStatus.NoTimeLogged, recent.Single(c => c.EventId == e2.Id).Status);
            Assert.Equal(CallTimeStatus.Logged, recent.Single(c => c.EventId == saved.EventId).Status);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
                // temp
            }
        }
    }
}

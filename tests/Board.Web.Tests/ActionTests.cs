using System.Net;

namespace Board.Web.Tests;

public class ActionTests
{
    private static Dictionary<string, string> SnoozeForm(string hours, string reason) => new() { ["hours"] = hours, ["reason"] = reason };

    [Fact]
    public async Task Snooze_moves_client_to_snoozed_section_with_reason()
    {
        await using var h = await WebHarness.StartAsync();

        var res = await h.PostFormAsync("/clients/ald/snooze", SnoozeForm("4", "Waiting on ISP"));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/clients/ald", res.Headers.Location?.OriginalString);
        var audit = Assert.Single(h.Audit.Records);
        Assert.Equal("snooze", audit.Action);
        Assert.Equal("client:ald", audit.Subject);
        Assert.DoesNotContain("ISP", audit.Detail, StringComparison.Ordinal);

        var html = await h.Client.GetStringAsync("/");
        Assert.Contains("Snoozed (1)", html, StringComparison.Ordinal);
        Assert.Contains("Waiting on ISP", html, StringComparison.Ordinal);

        h.Clock.Now = TestData.AsOf.AddHours(5);
        Assert.DoesNotContain("Snoozed (", await h.Client.GetStringAsync("/"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Snooze_without_reason_is_rejected_and_not_applied()
    {
        await using var h = await WebHarness.StartAsync();

        var res = await h.PostFormAsync("/clients/ald/snooze", SnoozeForm("4", " "));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("needs a reason", await res.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain("Snoozed (", await h.Client.GetStringAsync("/"), StringComparison.Ordinal);
        Assert.DoesNotContain(h.Audit.Records, r => r.Action == "snooze");
    }

    [Fact]
    public async Task Snooze_is_not_applied_when_audit_fails()
    {
        await using var h = await WebHarness.StartAsync();
        h.Audit.FailAppends = true;

        var res = await h.PostFormAsync("/clients/ald/snooze", SnoozeForm("4", "Waiting on ISP"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        h.Audit.FailAppends = false;
        Assert.DoesNotContain("Snoozed (", await h.Client.GetStringAsync("/"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unsnooze_returns_client_to_ranking()
    {
        await using var h = await WebHarness.StartAsync();
        await h.PostFormAsync("/clients/ald/snooze", SnoozeForm("24", "Waiting on ISP"));

        var page = await h.Client.GetStringAsync("/clients/ald");
        Assert.Contains("End snooze", page, StringComparison.Ordinal);
        var res = await h.PostFormAsync("/clients/ald/unsnooze");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.DoesNotContain("Snoozed (", await h.Client.GetStringAsync("/"), StringComparison.Ordinal);
        Assert.Contains(h.Audit.Records, r => r.Action == "unsnooze");
    }

    [Fact]
    public async Task Note_is_saved_audited_and_shown()
    {
        await using var h = await WebHarness.StartAsync();

        var res = await h.PostFormAsync("/clients/bir/notes", new Dictionary<string, string> { ["text"] = "Owner prefers calls <after 3pm>" });

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var page = await h.Client.GetStringAsync("/clients/bir");
        Assert.Contains("Owner prefers calls &lt;after 3pm&gt;", page, StringComparison.Ordinal);
        var audit = Assert.Single(h.Audit.Records, r => r.Action == "note.add");
        Assert.Equal("len=31", audit.Detail);
    }

    [Fact]
    public async Task Empty_note_is_rejected()
    {
        await using var h = await WebHarness.StartAsync();

        var res = await h.PostFormAsync("/clients/bir/notes", new Dictionary<string, string> { ["text"] = "" });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("No notes yet.", await res.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Actions_on_unknown_client_are_404()
    {
        await using var h = await WebHarness.StartAsync();

        var res = await h.PostFormAsync("/clients/nope/snooze", SnoozeForm("4", "Waiting on ISP"));

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Empty(h.Audit.Records);
    }

    [Fact]
    public async Task Lock_hides_all_client_data_until_unlock()
    {
        await using var h = await WebHarness.StartAsync();

        var res = await h.PostFormAsync("/lock");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);

        foreach (var path in new[] { "/", "/timeline", "/tiles", "/clients/ald" })
        {
            var html = await h.Client.GetStringAsync(path);
            Assert.Contains("Board locked", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Alder", html, StringComparison.Ordinal);
            Assert.DoesNotContain("SRV-ALD01", html, StringComparison.Ordinal);
        }

        Assert.Equal(HttpStatusCode.OK, (await h.PostFormAsync("/clients/ald/notes", new Dictionary<string, string> { ["text"] = "x" })).StatusCode);
        Assert.DoesNotContain(h.Audit.Records, r => r.Action == "note.add");

        await h.PostFormAsync("/unlock");
        Assert.Contains("Alder Roofing", await h.Client.GetStringAsync("/"), StringComparison.Ordinal);
        Assert.Equal(["session.lock", "session.unlock"], h.Audit.Records.Where(r => r.Action.StartsWith("session.", StringComparison.Ordinal)).Select(r => r.Action));
    }

    [Fact]
    public async Task Lock_still_applies_when_audit_fails_but_unlock_does_not()
    {
        await using var h = await WebHarness.StartAsync();
        h.Audit.FailAppends = true;

        await h.PostFormAsync("/lock");
        Assert.Contains("Board locked", await h.Client.GetStringAsync("/"), StringComparison.Ordinal);

        var unlock = await h.PostFormAsync("/unlock");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unlock.StatusCode);
        Assert.Contains("Board locked", await h.Client.GetStringAsync("/"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_badge_shows_failure()
    {
        await using var h = await WebHarness.StartAsync();
        h.Audit.LastStatus = new Board.Audit.AuditStatus(Board.Audit.AuditState.Failed, 10, 4, "hash mismatch", TestData.AsOf);

        var html = await h.Client.GetStringAsync("/");

        Assert.Contains("audit-failed", html, StringComparison.Ordinal);
        Assert.Contains("Audit FAILED at entry 4: hash mismatch", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Exposure_panel_lists_every_path_with_text_state()
    {
        await using var h = await WebHarness.StartAsync();

        var html = await h.Client.GetStringAsync("/");

        Assert.Contains(">ON</span> Microsoft 365 (mail)", html, StringComparison.Ordinal);
        Assert.Contains(">OFF</span> Weather/news widgets", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Palette_lists_every_client_and_view()
    {
        await using var h = await WebHarness.StartAsync();

        var html = await h.Client.GetStringAsync("/");

        Assert.Contains("<dialog id=\"palette\"", html, StringComparison.Ordinal);
        foreach (var name in new[] { "Alder Roofing", "Cedar Dental", "Elm Street Bakery", "View: Timeline", "View: Tiles" })
        {
            Assert.Contains($">{name}</a>", html, StringComparison.Ordinal);
        }
    }
}

using System.Net;
using Board.Web.Model;
using Board.Web.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Web.Tests;

/// <summary>B06d: "Unmatched mail" count on the board and its read-only list (pointers and times; subjects only on an audited reveal).</summary>
public class UnmatchedMailTests
{
    private const string Secret = "ZZ unmatched subject";

    internal static FakeUnmatched Fixture() => new(
    [
        new UnmatchedMail("e-new", TestData.AsOf.AddHours(-2), "mail-msgid", "<u2.synthetic@stranger.example>"),
        new UnmatchedMail("e-old", TestData.AsOf.AddDays(-3), "mail-msgid", "<u1.synthetic@stranger.example>"),
    ]);

    [Fact]
    public async Task Ranked_view_shows_the_count_and_links_to_the_list()
    {
        var source = Fixture();
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<IUnmatchedMailSource>(source));

        var html = await h.Client.GetStringAsync("/");

        Assert.Contains("<a href=\"/unmatched\">Unmatched mail (last 30 days): 2</a>", html, StringComparison.Ordinal);
        Assert.Equal(TestData.AsOf.AddDays(-30), source.LastSince);
        Assert.Single(h.Audit.Records); // the count is metadata; only the view itself is audited
    }

    [Fact]
    public async Task Ranked_view_without_unmatched_mail_says_none_without_a_link()
    {
        await using var h = await WebHarness.StartAsync();

        var html = await h.Client.GetStringAsync("/");

        Assert.Contains("<p class=\"unmatched\">Unmatched mail (last 30 days): none</p>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"/unmatched\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_shows_pointers_and_times_only_and_is_audited()
    {
        var source = Fixture();
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<IUnmatchedMailSource>(source));

        var res = await h.Client.GetAsync("/unmatched");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("&lt;u2.synthetic@stranger.example&gt;", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/unmatched/e-new\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, html, StringComparison.Ordinal);
        Assert.Equal(0, source.SubjectReads);
        var view = Assert.Single(h.Audit.Records);
        Assert.Equal(("view", "board:unmatched", "items=2"), (view.Action, view.Subject, view.Detail));
    }

    [Fact]
    public async Task Subject_is_decrypted_only_on_view_and_audited_first()
    {
        var source = Fixture();
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<IUnmatchedMailSource>(source));

        var html = await h.Client.GetStringAsync("/unmatched/e-new");

        Assert.Contains(Secret, html, StringComparison.Ordinal);
        var entry = Assert.Single(h.Audit.Records);
        Assert.Equal(("view", "mail.subject", "event=e-new"), (entry.Action, entry.Subject, entry.Detail));
        Assert.Equal(1, source.SubjectReads);
    }

    [Fact]
    public async Task Subject_is_not_shown_when_audit_fails()
    {
        var source = Fixture();
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<IUnmatchedMailSource>(source));
        h.Audit.FailAppends = true;

        var res = await h.Client.GetAsync("/unmatched/e-new");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.DoesNotContain(Secret, await res.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, source.SubjectReads);
    }

    [Fact]
    public async Task Unknown_or_matched_event_is_404()
    {
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<IUnmatchedMailSource>(Fixture()));

        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.GetAsync("/unmatched/nope")).StatusCode);
    }

    [Fact]
    public async Task Locked_board_shows_neither_list_nor_subject()
    {
        var source = Fixture();
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<IUnmatchedMailSource>(source));
        await h.PostFormAsync("/lock");

        Assert.DoesNotContain("stranger.example", await h.Client.GetStringAsync("/unmatched"), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, await h.Client.GetStringAsync("/unmatched/e-new"), StringComparison.Ordinal);
        Assert.Equal(0, source.SubjectReads);
    }

    internal sealed class FakeUnmatched(IReadOnlyList<UnmatchedMail> items) : IUnmatchedMailSource
    {
        public DateTimeOffset? LastSince { get; private set; }

        public int SubjectReads { get; private set; }

        public Task<int> CountAsync(DateTimeOffset since, CancellationToken ct)
        {
            LastSince = since;
            return Task.FromResult(items.Count(i => i.At >= since));
        }

        public Task<IReadOnlyList<UnmatchedMail>> ListAsync(DateTimeOffset since, int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<UnmatchedMail>>(items.Where(i => i.At >= since).Take(limit).ToList());

        public Task<UnmatchedMail?> FindAsync(string eventId, CancellationToken ct) =>
            Task.FromResult(items.FirstOrDefault(i => i.EventId == eventId));

        public Task<string?> SubjectAsync(string eventId, CancellationToken ct)
        {
            if (items.All(i => i.EventId != eventId))
            {
                return Task.FromResult<string?>(null);
            }

            SubjectReads++;
            return Task.FromResult<string?>(Secret);
        }
    }
}

/// <summary>B06d snapshots for the unmatched-mail views.</summary>
public class UnmatchedSnapshotTests
{
    private static readonly BoardPages Pages = new(new BoardWebOptions { TimeZone = TimeZoneInfo.Utc });

    private static Task Check(string html, string name) =>
        Verify(html, extension: "html").UseDirectory("Snapshots").UseFileName(name);

    [Fact]
    public Task UnmatchedList() => Check(
        Pages.UnmatchedBody(
            [
                new UnmatchedMail("e-new", TestData.AsOf.AddHours(-2), "mail-msgid", "<u2.synthetic@stranger.example>"),
                new UnmatchedMail("e-old", TestData.AsOf.AddDays(-3), "mail-msgid", "<u1.synthetic@stranger.example>"),
            ],
            2),
        "unmatched");

    [Fact]
    public Task UnmatchedEmpty() => Check(Pages.UnmatchedBody([], 0), "unmatched-empty");

    [Fact]
    public Task UnmatchedSubject() => Check(
        Pages.UnmatchedSubjectBody(new UnmatchedMail("e-new", TestData.AsOf.AddHours(-2), "mail-msgid", "<u2.synthetic@stranger.example>"), "Invoice overdue <script>"),
        "unmatched-subject");

    [Fact]
    public Task UnmatchedCountLine() => Check(BoardPages.UnmatchedCountLine(2) + BoardPages.UnmatchedCountLine(0), "unmatched-count");
}

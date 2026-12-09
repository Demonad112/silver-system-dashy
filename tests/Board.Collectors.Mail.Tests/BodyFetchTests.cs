using System.Net;
using Board.Collectors.Mail.Eml;
using Board.Core.Events;

namespace Board.Collectors.Mail.Tests;

public sealed class BodyFetchTests
{
    private static readonly Pointer M001 = new(MailEventFactory.PointerScheme, "<m001.synthetic@alder-roofing.example>");

    private static async Task<string> ReadAll(Stream? s)
    {
        Assert.NotNull(s);
        using var reader = new StreamReader(s!);
        return await reader.ReadToEndAsync();
    }

    [Fact]
    public async Task Graph_body_is_fetched_by_message_id_as_text_and_audited_first()
    {
        var graph = new FakeGraph().EnqueueFile("body-m001.json");
        var audit = new RecordingAudit();
        var fetcher = new AuditedBodyFetcher(new GraphBodyFetcher(Fixtures.Transport(graph), Fixtures.Graph), audit);

        var body = await ReadAll(await fetcher.OpenAsync(M001, CancellationToken.None));

        Assert.Contains("zx-body-canary-01", body, StringComparison.Ordinal);
        var req = graph.Requests[^1];
        var url = Uri.UnescapeDataString(req.Uri.AbsoluteUri);
        Assert.Contains("/users/collector@msp.example/messages?$filter=internetMessageId eq '<m001.synthetic@alder-roofing.example>'", url, StringComparison.Ordinal);
        Assert.Contains("$select=body", url, StringComparison.Ordinal);
        Assert.Contains("outlook.body-content-type=\"text\"", req.Prefer);
        var record = Assert.Single(audit.Records);
        Assert.Equal(("view", "mail.body", $"event={M001.EventId(Source.Mail)}"), (record.Action, record.Subject, record.Detail));
    }

    [Fact]
    public async Task Quotes_in_message_ids_are_escaped_in_the_filter()
    {
        var graph = new FakeGraph().Enqueue(HttpStatusCode.OK, """{"value":[]}""");
        var fetcher = new GraphBodyFetcher(Fixtures.Transport(graph), Fixtures.Graph);
        Assert.Null(await fetcher.OpenAsync(new Pointer(MailEventFactory.PointerScheme, "<a'b@x.example>"), CancellationToken.None));
        Assert.Contains("internetMessageId eq '<a''b@x.example>'", Uri.UnescapeDataString(graph.Requests[^1].Uri.AbsoluteUri), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Throttled_body_view_fails_fast_instead_of_waiting_out_the_collector_budget()
    {
        var graph = new FakeGraph().Enqueue(HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromSeconds(10));
        var fetcher = new GraphBodyFetcher(Fixtures.Transport(graph), Fixtures.Graph);
        var ex = await Assert.ThrowsAsync<Board.Platform.Collectors.RateLimitedException>(() => fetcher.OpenAsync(M001, CancellationToken.None));
        Assert.Equal(TimeSpan.FromSeconds(10), ex.RetryAfter);
        Assert.Empty(graph.Delays);
        Assert.Single(graph.Requests, r => r.Uri.Host == "graph.microsoft.com");
    }

    [Fact]
    public async Task Body_view_retries_a_5xx_once_briefly_then_gives_up()
    {
        var graph = new FakeGraph().Enqueue(HttpStatusCode.ServiceUnavailable).Enqueue(HttpStatusCode.ServiceUnavailable);
        var fetcher = new GraphBodyFetcher(Fixtures.Transport(graph), Fixtures.Graph);
        await Assert.ThrowsAsync<Board.Collectors.Mail.Graph.GraphUnavailableException>(() => fetcher.OpenAsync(M001, CancellationToken.None));
        Assert.Equal([TimeSpan.FromMilliseconds(500)], graph.Delays);
        Assert.Equal(0, graph.Pending);
    }

    [Fact]
    public async Task Audit_failure_blocks_the_view()
    {
        var graph = new FakeGraph();
        var fetcher = new AuditedBodyFetcher(new GraphBodyFetcher(Fixtures.Transport(graph), Fixtures.Graph), new RecordingAudit { Fail = true });
        await Assert.ThrowsAsync<Board.Audit.AuditWriteException>(() => fetcher.OpenAsync(M001, CancellationToken.None));
        Assert.Empty(graph.Requests);
    }

    [Fact]
    public async Task Non_mail_pointers_are_refused()
    {
        var fetcher = new AuditedBodyFetcher(new EmlBodyFetcher(Repo.Mail("eml"), new EmlIndex()), new RecordingAudit());
        await Assert.ThrowsAsync<ArgumentException>(() => fetcher.OpenAsync(new Pointer("datto-alert", "a-1"), CancellationToken.None));
    }

    [Fact]
    public async Task Eml_body_is_read_from_the_watch_folder_on_demand()
    {
        var fetcher = new EmlBodyFetcher(Repo.Mail("eml"), new EmlIndex());
        var body = await ReadAll(await fetcher.OpenAsync(M001, CancellationToken.None));
        Assert.StartsWith("zx-body-canary-01", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Message-ID:", body, StringComparison.Ordinal);
        Assert.Null(await fetcher.OpenAsync(new Pointer(MailEventFactory.PointerScheme, "<unknown@x.example>"), CancellationToken.None));
    }
}

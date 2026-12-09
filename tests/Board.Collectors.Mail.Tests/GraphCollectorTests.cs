using System.Net;
using Board.Collectors.Mail.Graph;
using Board.Core.Clients;
using Board.Core.Events;
using Board.Platform.Collectors;

namespace Board.Collectors.Mail.Tests;

public sealed class GraphCollectorTests
{
    private static readonly CollectorContext Context = new(Array.Empty<ClientRecord>(), Fixtures.Now);

    private static (GraphMailCollector Collector, MemoryMailState State, HashSet<string> Persisted) Build(FakeGraph graph, Board.Platform.Secrets.ISecretStore? secrets = null)
    {
        secrets ??= Fixtures.Secrets();
        var state = new MemoryMailState();
        var persisted = new HashSet<string>(StringComparer.Ordinal);
        var cursor = new DeltaCursor(state, (id, _) => Task.FromResult(persisted.Contains(id)));
        var collector = new GraphMailCollector(
            new GraphMailReader(Fixtures.Transport(graph, secrets), Fixtures.Graph),
            cursor,
            Fixtures.Factory(secrets),
            TimeSpan.FromDays(30));
        return (collector, state, persisted);
    }

    [Fact]
    public async Task Initial_sync_pages_through_delta_and_returns_pointer_events()
    {
        var graph = new FakeGraph().EnqueueFile("delta-page1.json").EnqueueFile("delta-page2.json");
        var (collector, _, _) = Build(graph);

        var events = await collector.CollectAsync(Context, CancellationToken.None);

        Assert.Equal(6, events.Count);
        Assert.All(events, e =>
        {
            Assert.Equal(Source.Mail, e.Source);
            Assert.Equal(Kind.Message, e.Kind);
            Assert.Equal(MailEventFactory.PointerScheme, e.Pointer.Scheme);
            Assert.Equal(e.Pointer.EventId(Source.Mail), e.Id);
            Assert.Equal(0, e.UrgencyHint);
            Assert.Null(e.DeviceKey);
            Assert.NotNull(e.SenderHash);
        });
        Assert.Equal(events.OrderBy(e => e.At).Select(e => e.Id), events.Select(e => e.Id));
        var byMsg = events.ToDictionary(e => e.Pointer.Id);
        Assert.Equal("alder-roofing", byMsg["<m001.synthetic@alder-roofing.example>"].ClientId);
        Assert.Equal("birch-plumbing", byMsg["<m002.synthetic@mx.birch-plumbing.example>"].ClientId);
        Assert.Equal("Printer not working – urgent", byMsg["<m002.synthetic@mx.birch-plumbing.example>"].Subject);
        Assert.Equal("alder-roofing", byMsg["<m003.synthetic@freemail.example>"].ClientId);
        Assert.Null(byMsg["<m004.synthetic@vendor-news.example>"].ClientId);
        Assert.Null(byMsg["<m005.synthetic@shared-office.example>"].ClientId);
        Assert.Equal("cedar-electric", byMsg["<m006.synthetic@mail.cedar-group.example>"].ClientId);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 7, 58, 12, TimeSpan.Zero), byMsg["<m001.synthetic@alder-roofing.example>"].At);
        Assert.Equal(new MailRunStats(6, 4, 1, 1, 1), collector.LastRun);
    }

    [Fact]
    public async Task Requests_select_only_metadata_with_the_initial_window()
    {
        var graph = new FakeGraph().EnqueueFile("delta-page1.json").EnqueueFile("delta-page2.json");
        var (collector, _, _) = Build(graph);
        await collector.CollectAsync(Context, CancellationToken.None);

        var token = graph.Requests[0];
        Assert.Equal(HttpMethod.Post, token.Method);
        Assert.Equal("https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001/oauth2/v2.0/token", token.Uri.AbsoluteUri);
        Assert.Contains("grant_type=client_credentials", token.Body, StringComparison.Ordinal);
        Assert.Contains("scope=https%3A%2F%2Fgraph.microsoft.com%2F.default", token.Body, StringComparison.Ordinal);

        var first = graph.Requests[1];
        var url = Uri.UnescapeDataString(first.Uri.AbsoluteUri);
        Assert.StartsWith("https://graph.microsoft.com/v1.0/users/collector@msp.example/mailFolders/inbox/messages/delta?", url, StringComparison.Ordinal);
        Assert.Contains("$select=id,internetMessageId,subject,from,receivedDateTime", url, StringComparison.Ordinal);
        Assert.Contains("$filter=receivedDateTime ge 2026-11-01T12:00:00Z", url, StringComparison.Ordinal);
        Assert.DoesNotContain("body", url, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Bearer test-token-1", first.Auth);
        Assert.Contains("odata.maxpagesize=50", first.Prefer);
        Assert.Equal("https://graph.microsoft.com/v1.0/users/collector%40msp.example/mailFolders/inbox/messages/delta?$skiptoken=synthetic-page-2", graph.Requests[2].Uri.OriginalString);
        Assert.Equal(1, graph.TokenCalls);
    }

    [Fact]
    public async Task Delta_link_is_committed_only_after_the_events_are_stored()
    {
        var graph = new FakeGraph().EnqueueFile("delta-page1.json").EnqueueFile("delta-page2.json");
        var (collector, state, persisted) = Build(graph);

        var first = await collector.CollectAsync(Context, CancellationToken.None);
        Assert.False(state.Values.ContainsKey(DeltaCursor.Key)); // staged, not committed

        // the host failed to persist: the next run re-reads from the start (still no committed cursor)
        graph.EnqueueFile("delta-page1.json").EnqueueFile("delta-page2.json");
        var reread = await collector.CollectAsync(Context, CancellationToken.None);
        Assert.Equal(first.Select(e => e.Id), reread.Select(e => e.Id));
        Assert.Contains("receivedDateTime", Uri.UnescapeDataString(graph.Requests[^2].Uri.AbsoluteUri), StringComparison.Ordinal);

        // now they are stored: the following run commits the deltaLink and uses it
        foreach (var e in reread)
        {
            persisted.Add(e.Id);
        }

        graph.EnqueueFile("delta-incremental.json");
        var incremental = await collector.CollectAsync(Context, CancellationToken.None);
        Assert.EndsWith("$deltatoken=synthetic-delta-1", state.Values[DeltaCursor.Key], StringComparison.Ordinal);
        Assert.EndsWith("$deltatoken=synthetic-delta-1", graph.Requests[^1].Uri.OriginalString, StringComparison.Ordinal);
        var only = Assert.Single(incremental);
        Assert.Equal("cedar-electric", only.ClientId);
        persisted.Add(only.Id);

        graph.EnqueueFile("delta-incremental.json");
        await collector.CollectAsync(Context, CancellationToken.None);
        Assert.EndsWith("$deltatoken=synthetic-delta-2", state.Values[DeltaCursor.Key], StringComparison.Ordinal);
        Assert.EndsWith("$deltatoken=synthetic-delta-2", graph.Requests[^1].Uri.OriginalString, StringComparison.Ordinal);
        Assert.Equal(0, graph.Pending);
    }

    [Fact]
    public async Task Empty_rounds_commit_the_cursor_at_once()
    {
        var graph = new FakeGraph().Enqueue(HttpStatusCode.OK, """{"value":[],"@odata.deltaLink":"https://graph.microsoft.com/v1.0/x?$deltatoken=empty"}""");
        var (collector, state, _) = Build(graph);
        Assert.Empty(await collector.CollectAsync(Context, CancellationToken.None));
        Assert.EndsWith("$deltatoken=empty", state.Values[DeltaCursor.Key], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Expired_delta_token_restarts_with_an_initial_sync()
    {
        var graph = new FakeGraph()
            .Enqueue(HttpStatusCode.Gone, """{"error":{"code":"SyncStateNotFound","message":"zx-not-logged"}}""")
            .EnqueueFile("delta-page1.json").EnqueueFile("delta-page2.json");
        var (collector, state, _) = Build(graph);
        state.Values[DeltaCursor.Key] = "https://graph.microsoft.com/v1.0/old?$deltatoken=stale";

        var events = await collector.CollectAsync(Context, CancellationToken.None);

        Assert.Equal(6, events.Count);
        Assert.Equal(string.Empty, state.Values[DeltaCursor.Key]);
        Assert.Contains("$filter=receivedDateTime", Uri.UnescapeDataString(graph.Requests[2].Uri.AbsoluteUri), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Links_outside_graph_are_refused()
    {
        var graph = new FakeGraph().Enqueue(HttpStatusCode.OK, """{"value":[],"@odata.nextLink":"https://evil.example/next"}""");
        var (collector, _, _) = Build(graph);
        await Assert.ThrowsAsync<InvalidDataException>(() => collector.CollectAsync(Context, CancellationToken.None));
    }

    [Fact]
    public async Task Stored_cursor_outside_graph_is_refused()
    {
        var graph = new FakeGraph();
        var (collector, state, _) = Build(graph);
        state.Values[DeltaCursor.Key] = "https://evil.example/delta";
        await Assert.ThrowsAsync<InvalidDataException>(() => collector.CollectAsync(Context, CancellationToken.None));
        Assert.Empty(graph.Requests);
    }

    [Fact]
    public async Task Page_cap_stops_early_and_resumes_from_the_next_link()
    {
        var graph = new FakeGraph().EnqueueFile("delta-page1.json");
        var state = new MemoryMailState();
        var persisted = new HashSet<string>(StringComparer.Ordinal);
        var collector = new GraphMailCollector(
            new GraphMailReader(Fixtures.Transport(graph), Fixtures.Graph, maxPages: 1),
            new DeltaCursor(state, (id, _) => Task.FromResult(persisted.Contains(id))),
            Fixtures.Factory(),
            TimeSpan.FromDays(30));

        var first = await collector.CollectAsync(Context, CancellationToken.None);
        Assert.Equal(3, first.Count);
        persisted.UnionWith(first.Select(e => e.Id));
        graph.EnqueueFile("delta-page2.json");
        var second = await collector.CollectAsync(Context, CancellationToken.None);
        Assert.Equal(3, second.Count);
        Assert.EndsWith("$skiptoken=synthetic-page-2", graph.Requests[^1].Uri.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_client_secret_fails_with_a_named_secret_not_a_value()
    {
        var graph = new FakeGraph();
        var (collector, _, _) = Build(graph, new Board.Platform.Secrets.InMemorySecretStore());
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => collector.CollectAsync(Context, CancellationToken.None));
        Assert.Contains(GraphSettings.ClientSecretName, ex.Message, StringComparison.Ordinal);
        Assert.Empty(graph.Requests);
    }

    [Fact]
    public async Task Token_is_cached_and_refreshed_on_expiry_or_401()
    {
        var clock = new FakeClock();
        var graph = new FakeGraph();
        var transport = Fixtures.Transport(graph, clock: clock);
        var uri = new Uri("https://graph.microsoft.com/v1.0/x");
        graph.Enqueue(HttpStatusCode.OK).Enqueue(HttpStatusCode.OK);
        (await transport.GetJsonAsync(uri, [], CancellationToken.None)).Dispose();
        (await transport.GetJsonAsync(uri, [], CancellationToken.None)).Dispose();
        Assert.Equal(1, graph.TokenCalls);

        clock.Advance(TimeSpan.FromMinutes(56));
        graph.Enqueue(HttpStatusCode.OK);
        (await transport.GetJsonAsync(uri, [], CancellationToken.None)).Dispose();
        Assert.Equal(2, graph.TokenCalls);

        graph.Enqueue(HttpStatusCode.Unauthorized).Enqueue(HttpStatusCode.OK);
        (await transport.GetJsonAsync(uri, [], CancellationToken.None)).Dispose();
        Assert.Equal(3, graph.TokenCalls);
        Assert.Equal("Bearer test-token-3", graph.Requests[^1].Auth);

        graph.Enqueue(HttpStatusCode.Unauthorized).Enqueue(HttpStatusCode.Unauthorized);
        var ex = await Assert.ThrowsAsync<GraphRequestException>(() => transport.GetJsonAsync(uri, [], CancellationToken.None));
        Assert.Equal(HttpStatusCode.Unauthorized, ex.Status);
    }

    [Fact]
    public async Task Token_errors_report_the_code_without_echoing_the_response()
    {
        var graph = new FakeGraph
        {
            TokenResponse = () => new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":"invalid_client","error_description":"zx-description-not-logged"}"""),
            },
        };
        var ex = await Assert.ThrowsAsync<GraphRequestException>(() => Fixtures.Transport(graph).GetJsonAsync(new Uri("https://graph.microsoft.com/v1.0/x"), [], CancellationToken.None));
        Assert.Equal("invalid_client", ex.Code);
        Assert.DoesNotContain("zx-description", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preview_reads_the_window_without_touching_the_cursor()
    {
        var graph = new FakeGraph().EnqueueFile("delta-page1.json").EnqueueFile("delta-page2.json");
        var (collector, state, _) = Build(graph);
        state.Values[DeltaCursor.Key] = "https://graph.microsoft.com/v1.0/keep?$deltatoken=kept";
        var (events, stats) = await collector.PreviewAsync(Fixtures.Now, CancellationToken.None);
        Assert.Equal(6, events.Count);
        Assert.Equal(6, stats.Messages);
        Assert.Equal("https://graph.microsoft.com/v1.0/keep?$deltatoken=kept", state.Values[DeltaCursor.Key]);
    }
}

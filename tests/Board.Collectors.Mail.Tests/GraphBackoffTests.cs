using System.Net;
using Board.Collectors.Mail.Graph;
using Board.Platform.Collectors;

namespace Board.Collectors.Mail.Tests;

public sealed class GraphBackoffTests
{
    private static readonly Uri Url = new("https://graph.microsoft.com/v1.0/x");

    [Fact]
    public async Task Honours_retry_after_on_429_then_succeeds()
    {
        var graph = new FakeGraph().Enqueue(HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromSeconds(7)).Enqueue(HttpStatusCode.OK);
        (await Fixtures.Transport(graph).GetJsonAsync(Url, [], CancellationToken.None)).Dispose();
        Assert.Equal([TimeSpan.FromSeconds(7)], graph.Delays);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task Retries_5xx_with_exponential_backoff(HttpStatusCode status)
    {
        var graph = new FakeGraph().Enqueue(status).Enqueue(status).Enqueue(status).Enqueue(HttpStatusCode.OK);
        (await Fixtures.Transport(graph).GetJsonAsync(Url, [], CancellationToken.None)).Dispose();
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)], graph.Delays);
    }

    [Fact]
    public async Task Persistent_429_surfaces_as_rate_limited_for_the_host()
    {
        var graph = new FakeGraph();
        for (var i = 0; i < 4; i++)
        {
            graph.Enqueue(HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromSeconds(3));
        }

        var ex = await Assert.ThrowsAsync<RateLimitedException>(() => Fixtures.Transport(graph).GetJsonAsync(Url, [], CancellationToken.None));
        Assert.Equal(TimeSpan.FromSeconds(3), ex.RetryAfter);
        Assert.Equal(3, graph.Delays.Count);
        Assert.Equal(0, graph.Pending);
    }

    [Fact]
    public async Task Long_retry_after_is_handed_to_the_host_without_waiting()
    {
        var graph = new FakeGraph().Enqueue(HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromMinutes(10));
        var ex = await Assert.ThrowsAsync<RateLimitedException>(() => Fixtures.Transport(graph).GetJsonAsync(Url, [], CancellationToken.None));
        Assert.Equal(TimeSpan.FromMinutes(10), ex.RetryAfter);
        Assert.Empty(graph.Delays);
    }

    [Fact]
    public async Task Long_retry_after_on_503_is_unavailable_without_waiting()
    {
        var graph = new FakeGraph().Enqueue(HttpStatusCode.ServiceUnavailable, retryAfter: TimeSpan.FromMinutes(10));
        await Assert.ThrowsAsync<GraphUnavailableException>(() => Fixtures.Transport(graph).GetJsonAsync(Url, [], CancellationToken.None));
        Assert.Empty(graph.Delays);
    }

    [Fact]
    public async Task Persistent_5xx_surfaces_as_unavailable()
    {
        var graph = new FakeGraph();
        for (var i = 0; i < 4; i++)
        {
            graph.Enqueue(HttpStatusCode.ServiceUnavailable);
        }

        var ex = await Assert.ThrowsAsync<GraphUnavailableException>(() => Fixtures.Transport(graph).GetJsonAsync(Url, [], CancellationToken.None));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.Status);
    }

    [Fact]
    public async Task Client_errors_are_not_retried()
    {
        var graph = new FakeGraph().Enqueue(HttpStatusCode.Forbidden, """{"error":{"code":"ErrorAccessDenied","message":"zx-message-not-logged"}}""");
        var ex = await Assert.ThrowsAsync<GraphRequestException>(() => Fixtures.Transport(graph).GetJsonAsync(Url, [], CancellationToken.None));
        Assert.Equal("ErrorAccessDenied", ex.Code);
        Assert.DoesNotContain("zx-message", ex.Message, StringComparison.Ordinal);
        Assert.Empty(graph.Delays);
    }

    [Fact]
    public async Task Collector_host_backs_off_after_graph_rate_limits_a_whole_run()
    {
        var graph = new FakeGraph();
        for (var i = 0; i < 4; i++)
        {
            graph.Enqueue(HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromSeconds(20));
        }

        var clock = new FakeClock();
        var collector = new GraphMailCollector(
            new GraphMailReader(Fixtures.Transport(graph, clock: clock), Fixtures.Graph),
            new DeltaCursor(new MemoryMailState(), (_, _) => Task.FromResult(false)),
            Fixtures.Factory(),
            TimeSpan.FromDays(30));
        var audit = new RecordingAudit();
        var host = new CollectorHost(
            [new CollectorRegistration(collector, TimeSpan.FromMinutes(5))],
            _ => Task.FromResult<IReadOnlyList<Board.Core.Clients.ClientRecord>>([]),
            new ListSink(),
            audit,
            clock,
            new CollectorHostOptions { JitterFraction = 0 });

        await host.TickAsync(CancellationToken.None);

        var status = Assert.Single(host.Status());
        Assert.Equal(nameof(RateLimitedException), status.LastError);
        Assert.Equal(Fixtures.Now + TimeSpan.FromSeconds(20), status.NextDue);
        Assert.Contains(audit.Records, r => r.Action == "collector.rate_limited" && r.Subject == GraphMailCollector.CollectorName);
    }
}

using System.Net;
using Board.Audit;
using Board.Platform.Egress;

namespace Board.Platform.Tests;

public sealed class EgressTests
{
    private const string Yaml = """
        version: 1
        destinations:
          graph:
            purpose: Read mailbox
            enabled: true
            hosts: [graph.microsoft.com]
          datto:
            purpose: Datto API
            enabled: true
            hosts: ["*.centrastage.net"]
          cw:
            purpose: CW API
            enabled: false
            hosts: [api-na.myconnectwise.net]
        """;

    [Fact]
    public void Default_policy_ships_everything_disabled()
    {
        var policy = NetworkPolicy.Default();
        Assert.Equal(["connectwise", "datto-rmm", "m365-graph"], policy.Destinations.Select(d => d.Name));
        Assert.Empty(policy.Enabled);
    }

    [Fact]
    public void Committed_config_file_equals_the_embedded_default()
    {
        var path = Path.Combine(RepoRoot.Find(), "config", "network.yaml");
        var fromFile = NetworkPolicy.Parse(File.ReadAllText(path));
        Assert.Equal(NetworkPolicy.Default().Destinations.Select(d => (d.Name, d.Enabled, string.Join(",", d.Hosts))), fromFile.Destinations.Select(d => (d.Name, d.Enabled, string.Join(",", d.Hosts))));
    }

    [Theory]
    [InlineData("version: 2\ndestinations: {}")]
    [InlineData("version: 1\nsurprise: true")]
    [InlineData("version: 1\ndestinations:\n  a:\n    purpose: p\n    hosts: ['*']")]
    [InlineData("version: 1\ndestinations:\n  a:\n    purpose: p\n    hosts: ['*.com']")]
    [InlineData("version: 1\ndestinations:\n  a:\n    purpose: p\n    hosts: ['10.0.0.5']")]
    [InlineData("version: 1\ndestinations:\n  a:\n    purpose: p\n    hosts: ['example.com:8443']")]
    [InlineData("version: 1\ndestinations:\n  a:\n    purpose: p\n    hosts: ['localhost']")]
    [InlineData("version: 1\ndestinations:\n  a:\n    hosts: ['example.com']")]
    [InlineData("version: 1\ndestinations:\n  a:\n    purpose: p\n    hosts: []")]
    [InlineData("version: 1\ndestinations:\n  a:\n    purpose: p\n    enable: true\n    hosts: ['example.com']")]
    public void Invalid_policies_are_rejected(string yaml) => Assert.Throws<NetworkPolicyException>(() => NetworkPolicy.Parse(yaml));

    [Theory]
    [InlineData("*.centrastage.net", "pinotage-api.centrastage.net", true)]
    [InlineData("*.centrastage.net", "centrastage.net", false)]
    [InlineData("*.centrastage.net", "evilcentrastage.net", false)]
    [InlineData("*.centrastage.net", "centrastage.net.evil.com", false)]
    [InlineData("graph.microsoft.com", "GRAPH.microsoft.com", true)]
    [InlineData("graph.microsoft.com", "x.graph.microsoft.com", false)]
    public void Host_patterns_match_exactly(string pattern, string host, bool expected) =>
        Assert.Equal(expected, NetworkDestination.HostMatches(pattern, host));

    [Fact]
    public async Task Allowed_request_is_audited_with_host_and_purpose_before_it_is_sent()
    {
        using var env = await Env.CreateAsync();
        var inner = new RecordingHandler();
        using var factory = new EgressClientFactory(env.Guard(Yaml), inner);
        using var client = factory.CreateClient("graph");

        var response = await client.GetAsync(new Uri("https://graph.microsoft.com/v1.0/me/messages?$top=1"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, inner.Calls);
        var entry = Assert.Single(await env.AuditEntriesAsync());
        Assert.Equal("egress", entry.Action);
        Assert.Equal("graph.microsoft.com", entry.Subject);
        Assert.Contains("purpose=Read mailbox", entry.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("messages", entry.Detail, StringComparison.Ordinal);
        Assert.Equal("owner", entry.UserId);
    }

    [Theory]
    [InlineData("graph", "https://evil.example.com/x", "host not allowlisted")]
    [InlineData("graph", "https://pinotage-api.centrastage.net/x", "host not allowlisted")]
    [InlineData("datto", "https://graph.microsoft.com/x", "host not allowlisted")]
    [InlineData("cw", "https://api-na.myconnectwise.net/x", "destination disabled")]
    [InlineData("nope", "https://graph.microsoft.com/x", "unknown destination")]
    [InlineData("graph", "http://graph.microsoft.com/x", "https required")]
    [InlineData("graph", "https://graph.microsoft.com:8443/x", "port 443")]
    [InlineData("graph", "https://user:pw@graph.microsoft.com/x", "credentials in URL")]
    [InlineData("graph", "https://127.0.0.1/x", "host not allowlisted")]
    public async Task Disallowed_requests_throw_are_audited_and_never_reach_the_network(string destination, string url, string reason)
    {
        using var env = await Env.CreateAsync();
        var inner = new RecordingHandler();
        using var factory = new EgressClientFactory(env.Guard(Yaml), inner);
        using var client = factory.CreateClient(destination);

        var ex = await Assert.ThrowsAsync<EgressDeniedException>(() => client.GetAsync(new Uri(url)));

        Assert.Contains(reason, ex.Reason, StringComparison.Ordinal);
        Assert.Equal(0, inner.Calls);
        var entry = Assert.Single(await env.AuditEntriesAsync());
        Assert.Equal("egress.denied", entry.Action);
        Assert.DoesNotContain("pw@", entry.Detail ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_failure_blocks_the_request()
    {
        var inner = new RecordingHandler();
        var guard = new EgressGuard(NetworkPolicy.Parse(Yaml), new FailingAudit());
        using var factory = new EgressClientFactory(guard, inner);
        using var client = factory.CreateClient("graph");

        await Assert.ThrowsAsync<AuditWriteException>(() => client.GetAsync(new Uri("https://graph.microsoft.com/")));
        Assert.Equal(0, inner.Calls);
    }

    [Fact]
    public async Task Real_transport_does_not_follow_redirects()
    {
        using var env = await Env.CreateAsync();
        using var factory = new EgressClientFactory(env.Guard(Yaml));
        using var client = factory.CreateClient("graph");
        Assert.NotNull(client);
        var field = typeof(EgressClientFactory).GetField("_transport", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var handler = Assert.IsType<SocketsHttpHandler>(field.GetValue(factory));
        Assert.False(handler.AllowAutoRedirect);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class FailingAudit : IAuditLog
    {
        public int QueuedCount => 0;

        public AuditStatus? LastStatus => null;

        public Task<AuditEntry> AppendAsync(AuditRecord record, CancellationToken ct) => throw new AuditWriteException("down");

        public Task<bool> AppendViewAsync(AuditRecord record, CancellationToken ct) => throw new AuditWriteException("down");

        public Task<int> FlushQueuedAsync(CancellationToken ct) => Task.FromResult(0);

        public Task<AuditStatus> VerifyAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task<long> CountAsync(CancellationToken ct) => Task.FromResult(0L);

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(long fromIndex, int limit, CancellationToken ct) => Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditAnchor> ExportAnchorAsync(string path, CancellationToken ct) => throw new NotSupportedException();

        public Task<AuditStatus> VerifyAgainstAnchorAsync(string path, CancellationToken ct) => throw new NotSupportedException();
    }
}

internal static class RepoRoot
{
    public static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Board.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Board.sln not found above the test binaries.");
    }
}

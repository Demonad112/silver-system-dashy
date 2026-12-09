using System.Net;
using System.Text;
using Board.Collectors.Mail;
using Board.Collectors.Mail.Graph;
using Board.Config;
using Board.Platform.Secrets;

namespace Board.Collectors.Mail.Tests;

internal static class Repo
{
    public static string Root { get; } = Find();

    public static string Mail(params string[] parts) => Path.Combine([Root, "testdata", "mail", .. parts]);

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Board.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Board.sln not found above the test output directory.");
    }
}

internal sealed class FakeClock : TimeProvider
{
    private DateTimeOffset _now;

    public FakeClock(DateTimeOffset? now = null) => _now = now ?? Fixtures.Now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "board-mail-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // best effort on Windows where sqlite handles may linger
        }
    }
}

internal sealed class MemoryMailState : IMailStateStore
{
    public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

    public Task<string?> GetAsync(string key, CancellationToken ct) => Task.FromResult(Values.TryGetValue(key, out var v) ? v : null);

    public Task SetAsync(string key, string value, CancellationToken ct)
    {
        Values[key] = value;
        return Task.CompletedTask;
    }
}

/// <summary>Scripted Graph: token endpoint always answers; other requests are served from a queue in order.</summary>
internal sealed class FakeGraph
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses = new();

    public List<(HttpMethod Method, Uri Uri, string? Auth, string[] Prefer, string? Body)> Requests { get; } = [];

    public List<TimeSpan> Delays { get; } = [];

    public int TokenCalls { get; private set; }

    public Func<HttpResponseMessage>? TokenResponse { get; set; }

    public FakeGraph Enqueue(HttpStatusCode status, string? json = null, TimeSpan? retryAfter = null)
    {
        _responses.Enqueue(_ =>
        {
            var r = new HttpResponseMessage(status) { Content = new StringContent(json ?? "{}", Encoding.UTF8, "application/json") };
            if (retryAfter is { } ra)
            {
                r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(ra);
            }

            return r;
        });
        return this;
    }

    public FakeGraph EnqueueFile(string name) => Enqueue(HttpStatusCode.OK, File.ReadAllText(Repo.Mail("graph", name)));

    public int Pending => _responses.Count;

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), request.Headers.TryGetValues("Prefer", out var p) ? p.ToArray() : [], body));
        if (request.RequestUri!.Host == "login.microsoftonline.com")
        {
            TokenCalls++;
            return TokenResponse?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"{{\"token_type\":\"Bearer\",\"expires_in\":3600,\"access_token\":\"test-token-{TokenCalls}\"}}", Encoding.UTF8, "application/json"),
            };
        }

        if (_responses.Count == 0)
        {
            throw new InvalidOperationException($"Unexpected Graph request: {request.RequestUri}");
        }

        return _responses.Dequeue()(request);
    }

    public Task DelayAsync(TimeSpan delay, CancellationToken ct)
    {
        Delays.Add(delay);
        return Task.CompletedTask;
    }
}

internal static class Fixtures
{
    public static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    public static readonly GraphSettings Graph = new("00000000-0000-0000-0000-000000000001", "00000000-0000-0000-0000-000000000002", "collector@msp.example", "inbox");

    public static readonly string[] BodyCanaries = Enumerable.Range(1, 9).Select(i => $"zx-body-canary-0{i}").Append("zx-body-canary-fake-header").ToArray();

    public static IReadOnlyList<ClientConfig> Clients()
    {
        var load = ClientConfigLoader.LoadDirectoryAsync(Repo.Mail("config", "clients"), CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(load.IsValid, string.Join("; ", load.Issues.Select(i => i.Issue.Message)));
        return load.Configs;
    }

    public static InMemorySecretStore Secrets()
    {
        var s = new InMemorySecretStore();
        s.Set(GraphSettings.ClientSecretName, "fixture-not-a-real-credential");
        return s;
    }

    public static MailEventFactory Factory(ISecretStore? secrets = null) =>
        new(new SenderMatcher(Clients()), new SenderHasher(secrets ?? Secrets()));

    public static GraphTransport Transport(FakeGraph graph, ISecretStore? secrets = null, TimeProvider? clock = null, GraphRetryOptions? retry = null) =>
        new(graph.SendAsync, Graph, secrets ?? Secrets(), clock ?? new FakeClock(), graph.DelayAsync, retry);
}

internal sealed class RecordingAudit : Board.Audit.IAuditLog
{
    public List<Board.Audit.AuditRecord> Records { get; } = [];

    public bool Fail { get; set; }

    public int QueuedCount => 0;

    public Board.Audit.AuditStatus? LastStatus => null;

    public Task<Board.Audit.AuditEntry> AppendAsync(Board.Audit.AuditRecord record, CancellationToken ct)
    {
        if (Fail)
        {
            throw new Board.Audit.AuditWriteException("audit down (test)", new IOException());
        }

        Records.Add(record);
        return Task.FromResult(new Board.Audit.AuditEntry(Records.Count, Fixtures.Now, record.UserId, record.Action, record.Subject, record.Detail, string.Empty, string.Empty));
    }

    public Task<bool> AppendViewAsync(Board.Audit.AuditRecord record, CancellationToken ct)
    {
        Records.Add(record);
        return Task.FromResult(true);
    }

    public Task<int> FlushQueuedAsync(CancellationToken ct) => Task.FromResult(0);

    public Task<Board.Audit.AuditStatus> VerifyAsync(CancellationToken ct) => throw new NotSupportedException();

    public Task<long> CountAsync(CancellationToken ct) => Task.FromResult((long)Records.Count);

    public Task<IReadOnlyList<Board.Audit.AuditEntry>> ReadAsync(long fromIndex, int limit, CancellationToken ct) => throw new NotSupportedException();

    public Task<Board.Audit.AuditAnchor> ExportAnchorAsync(string path, CancellationToken ct) => throw new NotSupportedException();

    public Task<Board.Audit.AuditStatus> VerifyAgainstAnchorAsync(string path, CancellationToken ct) => throw new NotSupportedException();
}

internal sealed class ListSink : Board.Platform.Collectors.IEventSink
{
    public List<Board.Core.Events.Event> Events { get; } = [];

    public Task<int> PersistAsync(IReadOnlyList<Board.Core.Events.Event> events, CancellationToken ct)
    {
        Events.AddRange(events);
        return Task.FromResult(events.Count);
    }
}

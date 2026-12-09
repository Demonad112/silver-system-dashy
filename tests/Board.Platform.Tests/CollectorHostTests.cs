using Board.Audit;
using Board.Core.Clients;
using Board.Core.Events;
using Board.Platform.Collectors;

namespace Board.Platform.Tests;

public sealed class CollectorHostTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private static readonly CollectorHostOptions NoJitter = new() { JitterFraction = 0, BackoffBase = TimeSpan.FromSeconds(30), BackoffMax = TimeSpan.FromMinutes(10), CircuitThreshold = 3, CircuitCooldown = TimeSpan.FromMinutes(20) };

    private static readonly IReadOnlyList<ClientRecord> Clients =
    [
        new("acme-hvac", "Acme HVAC", PrivacyTier.Standard, CollectionMode.Api, false),
        new("mail-only-co", "Mail Only Co", PrivacyTier.Standard, CollectionMode.MailOnly, false),
    ];

    private static Event Ev(string id, string client = "acme-hvac") =>
        new(id, new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero), Source.Mail, Kind.Message, client, null, "Subject " + id, new Pointer("test", id));

    private static CollectorHost Host(Env env, ICollector collector, Func<CancellationToken, Task<IReadOnlyList<ClientRecord>>>? clients = null, IEventSink? sink = null, IAuditLog? audit = null, CollectorHostOptions? options = null) =>
        new([new CollectorRegistration(collector, Interval)], clients ?? (_ => Task.FromResult(Clients)), sink ?? new StoreEventSink(env.Store.Events), audit ?? env.Audit, env.Clock, options ?? NoJitter, () => 0.5);

    [Fact]
    public async Task Runs_on_schedule_and_persists_events_to_the_store()
    {
        using var env = await Env.CreateAsync();
        var collector = new ScriptedCollector("test-mail", requiresApi: false) { Next = () => [Ev("e1"), Ev("e2")] };
        var host = Host(env, collector);

        Assert.Equal(1, await host.TickAsync(CancellationToken.None));
        Assert.Equal(2, await env.Store.Events.CountAsync(CancellationToken.None));
        Assert.NotNull(await env.Store.Events.GetAsync("e1", CancellationToken.None));

        env.Clock.Advance(Interval - TimeSpan.FromSeconds(1));
        Assert.Equal(0, await host.TickAsync(CancellationToken.None));
        Assert.Equal(1, collector.Runs);

        env.Clock.Advance(TimeSpan.FromSeconds(1));
        collector.Next = () => [Ev("e3")];
        Assert.Equal(1, await host.TickAsync(CancellationToken.None));
        Assert.Equal(3, await env.Store.Events.CountAsync(CancellationToken.None));

        var ingest = (await env.AuditEntriesAsync()).Where(e => e.Action == "ingest").ToList();
        Assert.Equal(["events=2", "events=1"], ingest.Select(e => e.Detail));
        Assert.All(ingest, e => Assert.Equal("test-mail", e.Subject));
        var status = Assert.Single(host.Status());
        Assert.Equal(CircuitState.Closed, status.Circuit);
        Assert.Equal(1, status.LastEventCount);
    }

    [Fact]
    public async Task Failures_back_off_exponentially_and_success_resets()
    {
        using var env = await Env.CreateAsync();
        var collector = new ScriptedCollector("test-api", requiresApi: true) { Next = () => throw new InvalidOperationException("secret detail must not be logged") };
        var host = Host(env, collector, options: NoJitter with { CircuitThreshold = 99 });

        await host.TickAsync(CancellationToken.None);
        Assert.Equal(TimeSpan.FromSeconds(30), host.Status()[0].NextDue - env.Clock.GetUtcNow());
        env.Clock.Advance(TimeSpan.FromSeconds(30));
        await host.TickAsync(CancellationToken.None);
        Assert.Equal(TimeSpan.FromSeconds(60), host.Status()[0].NextDue - env.Clock.GetUtcNow());
        env.Clock.Advance(TimeSpan.FromSeconds(60));
        await host.TickAsync(CancellationToken.None);
        Assert.Equal(TimeSpan.FromSeconds(120), host.Status()[0].NextDue - env.Clock.GetUtcNow());

        collector.Next = () => [Ev("ok")];
        env.Clock.Advance(TimeSpan.FromSeconds(120));
        await host.TickAsync(CancellationToken.None);
        var status = host.Status()[0];
        Assert.Equal(0, status.ConsecutiveFailures);
        Assert.Equal(Interval, status.NextDue - env.Clock.GetUtcNow());

        var errors = (await env.AuditEntriesAsync()).Where(e => e.Action == "collector.error").ToList();
        Assert.Equal(3, errors.Count);
        Assert.All(errors, e => Assert.DoesNotContain("secret detail", e.Detail, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Backoff_is_capped()
    {
        using var env = await Env.CreateAsync();
        var collector = new ScriptedCollector("test-api", requiresApi: true) { Next = () => throw new InvalidOperationException() };
        var host = Host(env, collector, options: NoJitter with { CircuitThreshold = 99 });
        for (var i = 0; i < 12; i++)
        {
            env.Clock.Advance(TimeSpan.FromMinutes(15));
            await host.TickAsync(CancellationToken.None);
        }

        Assert.Equal(TimeSpan.FromMinutes(10), host.Status()[0].NextDue - env.Clock.GetUtcNow());
    }

    [Fact]
    public async Task Jitter_spreads_the_interval_within_the_configured_fraction()
    {
        using var env = await Env.CreateAsync();
        var collector = new ScriptedCollector("test-mail", requiresApi: false) { Next = () => [] };
        var low = new CollectorHost([new CollectorRegistration(collector, Interval)], _ => Task.FromResult(Clients), new StoreEventSink(env.Store.Events), env.Audit, env.Clock, NoJitter with { JitterFraction = 0.1 }, () => 0.0);
        var high = new CollectorHost([new CollectorRegistration(collector, Interval)], _ => Task.FromResult(Clients), new StoreEventSink(env.Store.Events), env.Audit, env.Clock, NoJitter with { JitterFraction = 0.1 }, () => 1.0);
        await low.TickAsync(CancellationToken.None);
        await high.TickAsync(CancellationToken.None);
        Assert.Equal(Interval * 0.9, low.Status()[0].NextDue - env.Clock.GetUtcNow());
        Assert.Equal(Interval * 1.1, high.Status()[0].NextDue - env.Clock.GetUtcNow());
    }

    [Fact]
    public async Task Rate_limit_honours_retry_after_without_opening_the_circuit()
    {
        using var env = await Env.CreateAsync();
        var collector = new ScriptedCollector("test-api", requiresApi: true) { Next = () => throw new RateLimitedException(TimeSpan.FromMinutes(7)) };
        var host = Host(env, collector);

        for (var i = 0; i < 5; i++)
        {
            await host.TickAsync(CancellationToken.None);
            Assert.Equal(TimeSpan.FromMinutes(7), host.Status()[0].NextDue - env.Clock.GetUtcNow());
            env.Clock.Advance(TimeSpan.FromMinutes(7));
        }

        var status = host.Status()[0];
        Assert.Equal(CircuitState.Closed, status.Circuit);
        Assert.Equal(0, status.ConsecutiveFailures);
        Assert.Equal(5, (await env.AuditEntriesAsync()).Count(e => e.Action == "collector.rate_limited"));
    }

    [Fact]
    public async Task Rate_limit_without_retry_after_uses_growing_backoff()
    {
        using var env = await Env.CreateAsync();
        var collector = new ScriptedCollector("test-api", requiresApi: true) { Next = () => throw new RateLimitedException() };
        var host = Host(env, collector);
        await host.TickAsync(CancellationToken.None);
        Assert.Equal(TimeSpan.FromSeconds(30), host.Status()[0].NextDue - env.Clock.GetUtcNow());
        env.Clock.Advance(TimeSpan.FromSeconds(30));
        await host.TickAsync(CancellationToken.None);
        Assert.Equal(TimeSpan.FromSeconds(60), host.Status()[0].NextDue - env.Clock.GetUtcNow());
    }

    [Fact]
    public async Task Circuit_opens_after_threshold_skips_while_open_then_half_open_trial_closes_it()
    {
        using var env = await Env.CreateAsync();
        var collector = new ScriptedCollector("test-api", requiresApi: true) { Next = () => throw new InvalidOperationException() };
        var host = Host(env, collector);

        for (var i = 0; i < 3; i++)
        {
            await host.TickAsync(CancellationToken.None);
            env.Clock.Advance(TimeSpan.FromMinutes(5));
        }

        Assert.Equal(CircuitState.Open, host.Status()[0].Circuit);
        Assert.Equal(3, collector.Runs);
        Assert.Equal(0, await host.TickAsync(CancellationToken.None));
        env.Clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(0, await host.TickAsync(CancellationToken.None));
        Assert.Equal(3, collector.Runs);

        env.Clock.Advance(TimeSpan.FromMinutes(7));
        collector.Next = () => [Ev("recovered")];
        Assert.Equal(1, await host.TickAsync(CancellationToken.None));
        Assert.Equal(CircuitState.Closed, host.Status()[0].Circuit);
        Assert.Contains(await env.AuditEntriesAsync(), e => e.Action == "collector.circuit_open");
    }

    [Fact]
    public async Task Failed_half_open_trial_reopens_the_circuit_immediately()
    {
        using var env = await Env.CreateAsync();
        var collector = new ScriptedCollector("test-api", requiresApi: true) { Next = () => throw new InvalidOperationException() };
        var host = Host(env, collector);
        for (var i = 0; i < 3; i++)
        {
            await host.TickAsync(CancellationToken.None);
            env.Clock.Advance(TimeSpan.FromMinutes(5));
        }

        env.Clock.Advance(TimeSpan.FromMinutes(30));
        await host.TickAsync(CancellationToken.None);
        var status = host.Status()[0];
        Assert.Equal(CircuitState.Open, status.Circuit);
        Assert.Equal(TimeSpan.FromMinutes(20), status.NextDue - env.Clock.GetUtcNow());
        Assert.Equal(4, collector.Runs);
    }

    [Fact]
    public async Task Api_collectors_never_see_mail_only_clients_and_skip_when_none_remain()
    {
        using var env = await Env.CreateAsync();
        var api = new ScriptedCollector("test-api", requiresApi: true) { Next = () => [] };
        var mail = new ScriptedCollector("test-mail", requiresApi: false) { Next = () => [] };
        var host = new CollectorHost(
            [new CollectorRegistration(api, Interval), new CollectorRegistration(mail, Interval)],
            _ => Task.FromResult(Clients),
            new StoreEventSink(env.Store.Events),
            env.Audit,
            env.Clock,
            NoJitter,
            () => 0.5);
        await host.TickAsync(CancellationToken.None);
        Assert.Equal(["acme-hvac"], api.LastClients!.Select(c => c.Id));
        Assert.Equal(["acme-hvac", "mail-only-co"], mail.LastClients!.Select(c => c.Id));

        var onlyMailOnly = Host(env, new ScriptedCollector("test-cw", requiresApi: true) { Next = () => [Ev("x")] }, _ => Task.FromResult<IReadOnlyList<ClientRecord>>([Clients[1]]));
        await onlyMailOnly.TickAsync(CancellationToken.None);
        Assert.Equal(0, await env.Store.Events.CountAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Audit_failure_means_nothing_is_persisted_and_the_collector_backs_off()
    {
        using var env = await Env.CreateAsync();
        var sink = new CountingSink();
        var collector = new ScriptedCollector("test-mail", requiresApi: false) { Next = () => [Ev("lost")] };
        var host = Host(env, collector, sink: sink, audit: new RejectingAudit());
        await host.TickAsync(CancellationToken.None);
        Assert.Equal(0, sink.Persisted);
        Assert.Equal(1, host.Status()[0].ConsecutiveFailures);
        Assert.Equal(nameof(AuditWriteException), host.Status()[0].LastError);
    }

    [Fact]
    public async Task Disabled_collectors_do_not_run_and_cancellation_propagates()
    {
        using var env = await Env.CreateAsync();
        var collector = new ScriptedCollector("test-mail", requiresApi: false) { Next = () => [] };
        var disabled = new CollectorHost([new CollectorRegistration(collector, Interval, Enabled: false)], _ => Task.FromResult(Clients), new CountingSink(), env.Audit, env.Clock, NoJitter, () => 0.5);
        Assert.Equal(0, await disabled.TickAsync(CancellationToken.None));
        Assert.Empty(disabled.EnabledNames());

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Host(env, collector).TickAsync(cts.Token));
    }

    [Fact]
    public async Task Duplicate_registrations_are_rejected()
    {
        using var env = await Env.CreateAsync();
        var c = new ScriptedCollector("same", requiresApi: false) { Next = () => [] };
        Assert.Throws<ArgumentException>(() => new CollectorHost([new CollectorRegistration(c, Interval), new CollectorRegistration(c, Interval)], _ => Task.FromResult(Clients), new CountingSink(), env.Audit, env.Clock));
    }

    private sealed class ScriptedCollector(string name, bool requiresApi) : ICollector
    {
        public string Name { get; } = name;

        public bool RequiresApi { get; } = requiresApi;

        public Func<IReadOnlyList<Event>> Next { get; set; } = () => [];

        public int Runs { get; private set; }

        public IReadOnlyList<ClientRecord>? LastClients { get; private set; }

        public Task<IReadOnlyList<Event>> CollectAsync(CollectorContext context, CancellationToken ct)
        {
            Runs++;
            LastClients = context.Clients;
            return Task.FromResult(Next());
        }
    }

    private sealed class CountingSink : IEventSink
    {
        public int Persisted { get; private set; }

        public Task<int> PersistAsync(IReadOnlyList<Event> events, CancellationToken ct)
        {
            Persisted += events.Count;
            return Task.FromResult(events.Count);
        }
    }

    private sealed class RejectingAudit : IAuditLog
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

using Board.Audit;
using Board.Core.Clients;
using Board.Core.Events;

namespace Board.Platform.Collectors;

/// <summary>
/// Scheduler for collectors: per-collector interval with jitter, exponential jittered backoff on failure,
/// Retry-After / backoff on 429, circuit breaker, and per-client <c>mode: mail-only</c> filtering.
/// Every ingest is audit-logged before events are persisted (fail closed).
/// </summary>
public sealed class CollectorHost
{
    private readonly IReadOnlyList<Slot> _slots;
    private readonly Func<CancellationToken, Task<IReadOnlyList<ClientRecord>>> _clients;
    private readonly IEventSink _sink;
    private readonly IAuditLog _audit;
    private readonly TimeProvider _clock;
    private readonly CollectorHostOptions _options;
    private readonly Func<double> _random;

    public CollectorHost(
        IEnumerable<CollectorRegistration> registrations,
        Func<CancellationToken, Task<IReadOnlyList<ClientRecord>>> clients,
        IEventSink sink,
        IAuditLog audit,
        TimeProvider clock,
        CollectorHostOptions? options = null,
        Func<double>? random = null)
    {
        _clients = clients;
        _sink = sink;
        _audit = audit;
        _clock = clock;
        _options = options ?? new CollectorHostOptions();
        _random = random ?? Random.Shared.NextDouble;
        var now = clock.GetUtcNow();
        var slots = registrations.Select(r => new Slot(r, now)).ToList();
        foreach (var dup in slots.GroupBy(s => s.Name, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            throw new ArgumentException($"Collector '{dup.Key}' is registered twice.", nameof(registrations));
        }

        _slots = slots;
    }

    /// <summary>Names of enabled collectors (for the exposure budget).</summary>
    public IReadOnlyList<string> EnabledNames() => _slots.Where(s => s.Registration.Enabled).Select(s => s.Name).ToList();

    public IReadOnlyList<CollectorStatus> Status() => _slots.Select(s => s.ToStatus()).ToList();

    /// <summary>Runs every enabled collector that is due. Returns how many ran.</summary>
    public async Task<int> TickAsync(CancellationToken ct)
    {
        var ran = 0;
        foreach (var slot in _slots)
        {
            ct.ThrowIfCancellationRequested();
            var now = _clock.GetUtcNow();
            if (!slot.Registration.Enabled || now < slot.NextDue)
            {
                continue;
            }

            if (slot.Circuit == CircuitState.Open)
            {
                slot.Circuit = CircuitState.HalfOpen;
            }

            await RunOneAsync(slot, ct).ConfigureAwait(false);
            ran++;
        }

        return ran;
    }

    /// <summary>Loops until cancelled, sleeping until the next collector is due (checked at least every 30 s).</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await TickAsync(ct).ConfigureAwait(false);
            var now = _clock.GetUtcNow();
            var next = _slots.Where(s => s.Registration.Enabled).Select(s => s.NextDue).DefaultIfEmpty(now + TimeSpan.FromSeconds(30)).Min();
            var wait = Clamp(next - now, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30));
            try
            {
                await Task.Delay(wait, _clock, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RunOneAsync(Slot slot, CancellationToken ct)
    {
        var collector = slot.Registration.Collector;
        var now = _clock.GetUtcNow();
        try
        {
            var all = await _clients(ct).ConfigureAwait(false);
            var clients = collector.RequiresApi ? all.Where(c => c.Mode == CollectionMode.Api).ToList() : all.ToList();
            if (collector.RequiresApi && clients.Count == 0)
            {
                slot.LastEventCount = 0;
                slot.NextDue = now + Jitter(slot.Registration.Interval);
                return;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_options.RunTimeout);
            IReadOnlyList<Event> events;
            try
            {
                events = await collector.CollectAsync(new CollectorContext(clients, now), timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException("Collector run exceeded its time limit.");
            }

            await _audit.AppendAsync(new AuditRecord("ingest", collector.Name, $"events={events.Count}"), ct).ConfigureAwait(false);
            await _sink.PersistAsync(events, ct).ConfigureAwait(false);
            slot.RecordSuccess(now, events.Count);
            slot.NextDue = now + Jitter(slot.Registration.Interval);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (RateLimitedException rl)
        {
            slot.RateLimitStrikes++;
            var wait = rl.RetryAfter is { } ra && ra > TimeSpan.Zero ? Min(ra, _options.RetryAfterMax) : Backoff(slot.RateLimitStrikes);
            slot.LastError = nameof(RateLimitedException);
            slot.NextDue = now + Jitter(wait);
            await TryAuditAsync(new AuditRecord("collector.rate_limited", collector.Name, $"wait_s={(int)wait.TotalSeconds}"), ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            slot.ConsecutiveFailures++;
            slot.LastError = ex.GetType().Name;
            if (slot.Circuit == CircuitState.HalfOpen || slot.ConsecutiveFailures >= _options.CircuitThreshold)
            {
                slot.Circuit = CircuitState.Open;
                slot.NextDue = now + _options.CircuitCooldown;
                await TryAuditAsync(new AuditRecord("collector.circuit_open", collector.Name, $"failures={slot.ConsecutiveFailures}"), ct).ConfigureAwait(false);
            }
            else
            {
                slot.NextDue = now + Jitter(Backoff(slot.ConsecutiveFailures));
            }

            if (ex is not AuditWriteException)
            {
                await TryAuditAsync(new AuditRecord("collector.error", collector.Name, $"type={ex.GetType().Name}"), ct).ConfigureAwait(false);
            }
        }
    }

    private async Task TryAuditAsync(AuditRecord record, CancellationToken ct)
    {
        try
        {
            await _audit.AppendAsync(record, ct).ConfigureAwait(false);
        }
        catch (AuditWriteException)
        {
            // audit is down: the collector is already failing closed, nothing more to do here
        }
    }

    private TimeSpan Backoff(int attempt)
    {
        var factor = Math.Pow(2, Math.Min(Math.Max(attempt, 1) - 1, 20));
        return Min(TimeSpan.FromTicks((long)Math.Min(_options.BackoffBase.Ticks * factor, _options.BackoffMax.Ticks)), _options.BackoffMax);
    }

    private TimeSpan Jitter(TimeSpan span)
    {
        var factor = 1 + (_options.JitterFraction * ((2 * _random()) - 1));
        return TimeSpan.FromTicks((long)(span.Ticks * factor));
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static TimeSpan Clamp(TimeSpan v, TimeSpan lo, TimeSpan hi) => v < lo ? lo : (v > hi ? hi : v);

    private sealed class Slot
    {
        public Slot(CollectorRegistration registration, DateTimeOffset now)
        {
            Registration = registration;
            NextDue = now;
        }

        public CollectorRegistration Registration { get; }

        public string Name => Registration.Collector.Name;

        public DateTimeOffset NextDue { get; set; }

        public CircuitState Circuit { get; set; }

        public int ConsecutiveFailures { get; set; }

        public int RateLimitStrikes { get; set; }

        public DateTimeOffset? LastSuccess { get; private set; }

        public int LastEventCount { get; set; }

        public string? LastError { get; set; }

        public void RecordSuccess(DateTimeOffset now, int count)
        {
            LastSuccess = now;
            LastEventCount = count;
            ConsecutiveFailures = 0;
            RateLimitStrikes = 0;
            Circuit = CircuitState.Closed;
            LastError = null;
        }

        public CollectorStatus ToStatus() =>
            new(Name, Registration.Enabled, Circuit, NextDue, LastSuccess, ConsecutiveFailures, LastEventCount, LastError);
    }
}

using Board.Core.Clients;
using Board.Core.Events;

namespace Board.Platform.Collectors;

/// <summary>What a collector may look at for one run. Clients in <c>mail-only</c> mode are removed for API collectors.</summary>
public sealed record CollectorContext(IReadOnlyList<ClientRecord> Clients, DateTimeOffset Now);

/// <summary>A source of content-free events. Implementations must use <c>EgressClientFactory</c> for any network access.</summary>
public interface ICollector
{
    /// <summary>Stable lowercase name used in audit records and status.</summary>
    public string Name { get; }

    /// <summary>True for Datto/ConnectWise style collectors that must skip clients with <c>mode: mail-only</c>.</summary>
    public bool RequiresApi { get; }

    public Task<IReadOnlyList<Event>> CollectAsync(CollectorContext context, CancellationToken ct);
}

/// <summary>Thrown by a collector on HTTP 429 (or equivalent). Does not count toward the circuit breaker.</summary>
public sealed class RateLimitedException : Exception
{
    public RateLimitedException(TimeSpan? retryAfter = null)
        : base("Rate limited by the upstream service.")
    {
        RetryAfter = retryAfter;
    }

    public TimeSpan? RetryAfter { get; }
}

/// <summary>Schedules one collector. B05+ register these through DI.</summary>
public sealed record CollectorRegistration(ICollector Collector, TimeSpan Interval, bool Enabled = true);

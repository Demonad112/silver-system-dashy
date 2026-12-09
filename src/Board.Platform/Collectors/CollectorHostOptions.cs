namespace Board.Platform.Collectors;

public sealed record CollectorHostOptions
{
    /// <summary>Fraction (0..1) of random spread applied to intervals and backoff, e.g. 0.1 = +-10%.</summary>
    public double JitterFraction { get; init; } = 0.1;

    public TimeSpan BackoffBase { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan BackoffMax { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>Consecutive non-429 failures that open the circuit.</summary>
    public int CircuitThreshold { get; init; } = 5;

    public TimeSpan CircuitCooldown { get; init; } = TimeSpan.FromMinutes(15);

    public TimeSpan RunTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Longest wait honoured from a Retry-After value.</summary>
    public TimeSpan RetryAfterMax { get; init; } = TimeSpan.FromHours(1);
}

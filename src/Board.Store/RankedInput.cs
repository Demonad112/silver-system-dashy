namespace Board.Store;

/// <summary>Per-client aggregate over a time window; the input to ranking (B03/B06).</summary>
public sealed record RankedInput(
    string ClientId,
    int EventCount,
    int AlertCount,
    int MaxUrgencyHint,
    DateTimeOffset LatestAt);

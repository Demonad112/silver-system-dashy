namespace Board.Platform.Collectors;

public enum CircuitState
{
    Closed,
    Open,
    HalfOpen,
}

/// <summary>Read-only view of one collector for the UI. <c>LastError</c> is an exception type name, never a message.</summary>
public sealed record CollectorStatus(
    string Name,
    bool Enabled,
    CircuitState Circuit,
    DateTimeOffset NextDue,
    DateTimeOffset? LastSuccess,
    int ConsecutiveFailures,
    int LastEventCount,
    string? LastError);

namespace Board.Audit;

/// <summary>A stored chain link. <c>UserId</c> is always set.</summary>
public sealed record AuditEntry(
    long Index,
    DateTimeOffset At,
    string UserId,
    string Action,
    string? Subject,
    string? Detail,
    string PrevHash,
    string Hash);

namespace Board.Audit;

public enum AuditState
{
    /// <summary>Chain verified.</summary>
    Ok,

    /// <summary>Verification found tampering or corruption; see <see cref="AuditStatus.FirstBadIndex"/>.</summary>
    Failed,
}

/// <summary>Result of a verification pass; the UI can show it directly.</summary>
/// <param name="State">Ok or Failed.</param>
/// <param name="EntryCount">Entries examined (Ok) or entries the head claims (Failed when known).</param>
/// <param name="FirstBadIndex">Index of the first entry that does not verify; null when Ok.</param>
/// <param name="Reason">Human-readable cause; empty when Ok.</param>
/// <param name="CheckedAt">When verification ran.</param>
public sealed record AuditStatus(AuditState State, long EntryCount, long? FirstBadIndex, string Reason, DateTimeOffset CheckedAt)
{
    public bool IsOk => State == AuditState.Ok;
}

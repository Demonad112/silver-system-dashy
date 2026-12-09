namespace Board.Audit;

/// <summary>What a caller asks to be audited. Never carries message bodies or attachments (hard rule).</summary>
/// <param name="Action">Dotted verb, e.g. <c>ingest</c>, <c>view</c>, <c>classify</c>, <c>approval</c>, <c>egress</c>.</param>
/// <param name="Subject">Opaque target id (event id, client id, host). Never content.</param>
/// <param name="Detail">Short metadata only, capped at <see cref="MaxDetailLength"/>.</param>
/// <param name="UserId">Defaults to <see cref="DefaultUserId"/>; blank values normalise to it.</param>
public sealed record AuditRecord(string Action, string? Subject = null, string? Detail = null, string UserId = AuditRecord.DefaultUserId)
{
    public const string DefaultUserId = "owner";

    public const int MaxDetailLength = 512;

    public const int MaxFieldLength = 256;

    internal AuditRecord Normalised()
    {
        if (string.IsNullOrWhiteSpace(Action))
        {
            throw new ArgumentException("Audit action is required.", nameof(Action));
        }

        if (Action.Length > MaxFieldLength || (Subject?.Length ?? 0) > MaxFieldLength || UserId?.Length > MaxFieldLength)
        {
            throw new ArgumentException($"Audit action, subject and user id are capped at {MaxFieldLength} chars.");
        }

        if ((Detail?.Length ?? 0) > MaxDetailLength)
        {
            throw new ArgumentException($"Audit detail is capped at {MaxDetailLength} chars; log ids and counts, never content.");
        }

        return this with { UserId = string.IsNullOrWhiteSpace(UserId) ? DefaultUserId : UserId };
    }
}

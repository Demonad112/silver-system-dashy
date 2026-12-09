namespace Board.Audit;

/// <summary>An audit write failed. Callers must fail the operation being audited (fail closed).</summary>
public sealed class AuditWriteException : Exception
{
    public AuditWriteException(string message)
        : base(message)
    {
    }

    public AuditWriteException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

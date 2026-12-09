namespace Board.Store;

/// <summary>A migration cannot be applied safely (checksum drift, unknown applied version, bad name).</summary>
public sealed class MigrationException : Exception
{
    public MigrationException(string message)
        : base(message)
    {
    }

    public MigrationException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

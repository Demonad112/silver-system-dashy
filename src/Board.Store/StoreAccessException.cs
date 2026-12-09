namespace Board.Store;

/// <summary>The store could not be opened: wrong key, not an encrypted database, or no SQLCipher. Fails closed.</summary>
public sealed class StoreAccessException : Exception
{
    public StoreAccessException(string message)
        : base(message)
    {
    }

    public StoreAccessException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

namespace Board.Core.Security;

/// <summary>A required key does not exist and the caller must not create one (read-only tools). The message names the key, never a value.</summary>
public sealed class KeyUnavailableException : Exception
{
    public KeyUnavailableException(string message)
        : base(message)
    {
    }

    public KeyUnavailableException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

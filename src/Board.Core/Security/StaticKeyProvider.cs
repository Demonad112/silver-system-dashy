namespace Board.Core.Security;

/// <summary>Fixed in-memory key. For tests and tools only; never persists anything.</summary>
public sealed class StaticKeyProvider : IKeyProvider
{
    private readonly byte[] _key;

    public StaticKeyProvider(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != IKeyProvider.KeyLength)
        {
            throw new ArgumentException($"Key must be {IKeyProvider.KeyLength} bytes.", nameof(key));
        }

        _key = (byte[])key.Clone();
    }

    public byte[] GetOrCreateKey() => (byte[])_key.Clone();
}

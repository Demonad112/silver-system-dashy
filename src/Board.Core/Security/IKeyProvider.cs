namespace Board.Core.Security;

/// <summary>
/// Supplies the 256-bit store master key. B01 ships a DPAPI-wrapped file provider;
/// B04 swaps in Credential Manager/TPM behind this interface.
/// </summary>
public interface IKeyProvider
{
    /// <summary>Length in bytes of every key returned.</summary>
    public const int KeyLength = 32;

    /// <summary>Returns the existing key, or creates and persists a new one.</summary>
    public byte[] GetOrCreateKey();
}

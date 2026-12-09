using System.Security.Cryptography;
using Board.Core.Security;

namespace Board.Platform.Secrets;

/// <summary>
/// <see cref="IKeyProvider"/> backed by an <see cref="ISecretStore"/> (Credential Manager in production).
/// Replaces B01's DPAPI file provider; the 256-bit key is created once and stored base64-encoded.
/// </summary>
public sealed class SecretKeyProvider : IKeyProvider
{
    private readonly ISecretStore _store;
    private readonly string _name;

    public SecretKeyProvider(ISecretStore store, string name)
    {
        SecretNames.Validate(name);
        _store = store;
        _name = name;
    }

    public byte[] GetOrCreateKey()
    {
        var existing = _store.Get(_name);
        if (existing is not null)
        {
            return Decode(existing);
        }

        var key = RandomNumberGenerator.GetBytes(IKeyProvider.KeyLength);
        _store.Set(_name, Convert.ToBase64String(key));
        return key;
    }

    private byte[] Decode(string stored)
    {
        try
        {
            var key = Convert.FromBase64String(stored);
            if (key.Length == IKeyProvider.KeyLength)
            {
                return key;
            }
        }
        catch (FormatException)
        {
            // fall through to the single, value-free error below
        }

        throw new InvalidOperationException($"Stored key '{_name}' is corrupt; refusing to create a replacement over existing data.");
    }
}

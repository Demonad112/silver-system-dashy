using Board.Core.Security;

namespace Board.Platform.Secrets;

/// <summary>
/// Read-only <see cref="IKeyProvider"/> over an <see cref="ISecretStore"/>: returns the stored key and throws
/// <see cref="KeyUnavailableException"/> when it is missing, instead of creating one. For tools that must never
/// write secrets (B06d: <c>board-cli audit</c>).
/// </summary>
public sealed class ExistingSecretKeyProvider : IKeyProvider
{
    private readonly ISecretStore _store;
    private readonly string _name;
    private readonly SecretKeyProvider _reader;

    public ExistingSecretKeyProvider(ISecretStore store, string name)
    {
        _reader = new SecretKeyProvider(store, name);
        _store = store;
        _name = name;
    }

    public byte[] GetOrCreateKey()
    {
        if (_store.Get(_name) is null)
        {
            throw new KeyUnavailableException($"Key '{_name}' is not in the secret store; run the board app once (or restore the key) before using this command.");
        }

        return _reader.GetOrCreateKey();
    }
}

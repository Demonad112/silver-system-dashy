using System.Security.Cryptography;
using System.Text;

namespace Board.Store;

/// <summary>
/// Field-level AES-256-GCM for subject text (D4 second layer). Sub-key is derived from the master key with HKDF;
/// the event id is bound as associated data so a ciphertext cannot be moved to another row.
/// Layout: nonce(12) | tag(16) | ciphertext.
/// </summary>
public sealed class SubjectProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _key;

    public SubjectProtector(byte[] masterKey)
    {
        ArgumentNullException.ThrowIfNull(masterKey);
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, 32, salt: null, info: "board.subject.v1"u8.ToArray());
    }

    public byte[] Protect(string eventId, string subject)
    {
        var plain = Encoding.UTF8.GetBytes(subject);
        var output = new byte[NonceSize + TagSize + plain.Length];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var gcm = new AesGcm(_key, TagSize);
        gcm.Encrypt(nonce, plain, output.AsSpan(NonceSize + TagSize), output.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(eventId));
        return output;
    }

    public string Unprotect(string eventId, byte[] blob)
    {
        ArgumentNullException.ThrowIfNull(blob);
        if (blob.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Subject ciphertext is truncated.");
        }

        var plain = new byte[blob.Length - NonceSize - TagSize];
        using var gcm = new AesGcm(_key, TagSize);
        gcm.Decrypt(
            blob.AsSpan(0, NonceSize),
            blob.AsSpan(NonceSize + TagSize),
            blob.AsSpan(NonceSize, TagSize),
            plain,
            Encoding.UTF8.GetBytes(eventId));
        return Encoding.UTF8.GetString(plain);
    }
}

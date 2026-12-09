using System.Security.Cryptography;
using System.Text;

namespace Board.Store;

/// <summary>
/// Field-level AES-256-GCM (D4 second layer). Each field type derives its own sub-key from the master key with
/// HKDF (<c>info</c> separates the domains); a row binding string is the associated data so a ciphertext cannot
/// be moved to another row. Layout: nonce(12) | tag(16) | ciphertext.
/// </summary>
public abstract class FieldProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _key;

    protected FieldProtector(byte[] masterKey, string info)
    {
        ArgumentNullException.ThrowIfNull(masterKey);
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, 32, salt: null, info: Encoding.UTF8.GetBytes(info));
    }

    public byte[] Protect(string binding, string text)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(text);
        var plain = Encoding.UTF8.GetBytes(text);
        var output = new byte[NonceSize + TagSize + plain.Length];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var gcm = new AesGcm(_key, TagSize);
        gcm.Encrypt(nonce, plain, output.AsSpan(NonceSize + TagSize), output.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(binding));
        return output;
    }

    public string Unprotect(string binding, byte[] blob)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(blob);
        if (blob.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Field ciphertext is truncated.");
        }

        var plain = new byte[blob.Length - NonceSize - TagSize];
        using var gcm = new AesGcm(_key, TagSize);
        gcm.Decrypt(
            blob.AsSpan(0, NonceSize),
            blob.AsSpan(NonceSize + TagSize),
            blob.AsSpan(NonceSize, TagSize),
            plain,
            Encoding.UTF8.GetBytes(binding));
        return Encoding.UTF8.GetString(plain);
    }
}

/// <summary>Subject text; the event id is the binding.</summary>
public sealed class SubjectProtector(byte[] masterKey) : FieldProtector(masterKey, "board.subject.v1");

/// <summary>Owner-written free text (note text, snooze reason); the binding names the row and its client (B06d).</summary>
public sealed class NoteProtector(byte[] masterKey) : FieldProtector(masterKey, "board.note.v1");

/// <summary>Draft time-entry summaries (B07); the binding names the draft and its client.</summary>
public sealed class DraftProtector(byte[] masterKey) : FieldProtector(masterKey, "board.timedraft.v1");

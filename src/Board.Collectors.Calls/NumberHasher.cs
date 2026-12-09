using System.Security.Cryptography;
using System.Text;
using Board.Platform.Secrets;

namespace Board.Collectors.Calls;

/// <summary>
/// D9: phone numbers are stored only as an HMAC-SHA256 pseudonym (per-install key in <see cref="ISecretStore"/>,
/// created on first use, 128-bit truncated hex) plus a last-4 hint. Input must be a normalised E.164 number so that
/// "+1 403 555 0100" and "(403) 555-0100" hash the same.
/// </summary>
public sealed class NumberHasher
{
    public const string KeyName = "calls-number-hash-key";

    private readonly byte[] _key;

    public NumberHasher(ISecretStore secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        var stored = secrets.Get(KeyName);
        if (stored is null)
        {
            stored = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            secrets.Set(KeyName, stored);
        }

        _key = Convert.FromBase64String(stored);
        if (_key.Length < 32)
        {
            throw new InvalidOperationException($"Secret '{KeyName}' is shorter than 256 bits.");
        }
    }

    /// <summary>32 hex chars for a normalised number.</summary>
    public string Hash(string normalized)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalized);
        return Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(normalized)), 0, 16).ToLowerInvariant();
    }
}

using System.Security.Cryptography;
using System.Text;
using Board.Platform.Secrets;

namespace Board.Collectors.Mail;

/// <summary>
/// D9-style sender pseudonym: HMAC-SHA256 over the lower-case address with a per-install key kept in
/// <see cref="ISecretStore"/>. The raw address is never stored. The same hasher must be used to turn a client's
/// <c>vip_senders</c> into <c>ClientContext.VipSenderHashes</c> so the <c>sender_vip</c> rule can match.
/// </summary>
public sealed class SenderHasher
{
    public const string KeyName = "mail-sender-hash-key";

    private readonly byte[] _key;

    public SenderHasher(ISecretStore secrets)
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

    /// <summary>Returns a 32-hex-char pseudonym, or null for a null/blank address.</summary>
    public string? Hash(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var mac = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(address.Trim().ToLowerInvariant()));
        return Convert.ToHexString(mac, 0, 16).ToLowerInvariant();
    }

    /// <summary>Hashes a client's VIP sender list for the classifier's <c>ClientContext</c>.</summary>
    public IReadOnlySet<string> HashAll(IEnumerable<string> addresses) =>
        addresses.Select(Hash).OfType<string>().ToHashSet(StringComparer.Ordinal);
}

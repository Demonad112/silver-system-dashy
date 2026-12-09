using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Board.Audit;

/// <summary>Canonical encoding + HMAC-SHA256. The HMAC key is distinct from the database key.</summary>
internal sealed class AuditHasher
{
    public static readonly string GenesisHash = new('0', 64);

    private readonly byte[] _key;

    public AuditHasher(byte[] hmacKey)
    {
        _key = (byte[])hmacKey.Clone();
    }

    public static string FormatTime(DateTimeOffset at) => at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    public string EntryHash(long index, string atUtc, string userId, string action, string? subject, string? detail, string prevHash)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            w.Write("board.audit.entry.v1");
            w.Write(index);
            w.Write(atUtc);
            w.Write(userId);
            w.Write(action);
            WriteNullable(w, subject);
            WriteNullable(w, detail);
            w.Write(prevHash);
        }

        return Convert.ToHexString(HMACSHA256.HashData(_key, ms.ToArray())).ToLowerInvariant();
    }

    public string HeadMac(long count, string lastHash)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            w.Write("board.audit.head.v1");
            w.Write(count);
            w.Write(lastHash);
        }

        return Convert.ToHexString(HMACSHA256.HashData(_key, ms.ToArray())).ToLowerInvariant();
    }

    private static void WriteNullable(BinaryWriter w, string? value)
    {
        w.Write(value is not null);
        if (value is not null)
        {
            w.Write(value);
        }
    }
}

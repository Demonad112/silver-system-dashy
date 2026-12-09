using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Board.Collectors.Mail.Eml;

/// <summary>
/// Reads the header block of an RFC 5322 message and stops at the first empty line, so the body is never read
/// into memory by the collector. Handles folding, RFC 2047 encoded words, raw UTF-8 and the common date forms.
/// </summary>
public static partial class EmlHeaderReader
{
    /// <summary>Header blocks larger than this are rejected (malformed or hostile input).</summary>
    public const int MaxHeaderBytes = 256 * 1024;

    /// <summary>Parses the headers of one message. Throws <see cref="InvalidDataException"/> on malformed input.</summary>
    public static MailMessageMeta Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var headers = ReadHeaderBlock(stream);
        return ToMeta(headers);
    }

    /// <summary>Returns unfolded (name, raw value) pairs in file order.</summary>
    internal static IReadOnlyList<KeyValuePair<string, string>> ReadHeaderBlock(Stream stream)
    {
        var bytes = new List<byte>(4096);
        var lineStart = 0;
        int b;
        var ended = false;
        while ((b = stream.ReadByte()) >= 0)
        {
            if (bytes.Count >= MaxHeaderBytes)
            {
                throw new InvalidDataException($"Header block exceeds {MaxHeaderBytes} bytes.");
            }

            if (b == '\n')
            {
                var len = bytes.Count - lineStart;
                if (len == 0 || (len == 1 && bytes[^1] == '\r'))
                {
                    ended = true;
                    break;
                }

                bytes.Add((byte)b);
                lineStart = bytes.Count;
                continue;
            }

            bytes.Add((byte)b);
        }

        if (!ended && bytes.Count == 0)
        {
            throw new InvalidDataException("Empty message.");
        }

        var text = DecodeRaw(bytes.ToArray());
        var result = new List<KeyValuePair<string, string>>();
        string? name = null;
        var value = new StringBuilder();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            if (line[0] is ' ' or '\t')
            {
                if (name is null)
                {
                    throw new InvalidDataException("Continuation line before the first header.");
                }

                value.Append(' ').Append(line.TrimStart());
                continue;
            }

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                throw new InvalidDataException("Header line without a name.");
            }

            if (name is not null)
            {
                result.Add(new(name, value.ToString().Trim()));
            }

            name = line[..colon].Trim();
            value.Clear().Append(line[(colon + 1)..]);
        }

        if (name is not null)
        {
            result.Add(new(name, value.ToString().Trim()));
        }

        return result;
    }

    internal static MailMessageMeta ToMeta(IReadOnlyList<KeyValuePair<string, string>> headers)
    {
        string? First(string n) => headers.FirstOrDefault(h => string.Equals(h.Key, n, StringComparison.OrdinalIgnoreCase)).Value;

        var messageId = NormalizeMessageId(First("Message-ID"))
            ?? throw new InvalidDataException("Message has no Message-ID header.");
        var from = ParseAddress(DecodeWords(First("From") ?? string.Empty));
        var subject = DecodeWords(First("Subject") ?? string.Empty);
        var received = First("Received") is { } r && r.LastIndexOf(';') is var semi and >= 0 ? ParseDate(r[(semi + 1)..]) : null;
        var at = received ?? ParseDate(First("Date") ?? string.Empty)
            ?? throw new InvalidDataException("Message has no parseable Received or Date header.");
        return new MailMessageMeta(messageId, from, subject, at.ToUniversalTime());
    }

    /// <summary>Normalises a Message-ID to its first <c>&lt;...&gt;</c> token; null when there is none.</summary>
    public static string? NormalizeMessageId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var m = MessageIdPattern().Match(raw);
        if (m.Success)
        {
            return $"<{m.Groups[1].Value}>";
        }

        var bare = raw.Trim();
        return bare.Contains('@', StringComparison.Ordinal) && !bare.Any(char.IsWhiteSpace) ? $"<{bare}>" : null;
    }

    /// <summary>Extracts a lower-case addr-spec from a From value; null when none is present.</summary>
    public static string? ParseAddress(string? from)
    {
        if (string.IsNullOrWhiteSpace(from))
        {
            return null;
        }

        var angle = AngleAddressPattern().Matches(from);
        var candidate = angle.Count > 0
            ? angle[^1].Groups[1].Value
            : from.Split([' ', ',', ';', '"'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(t => t.Contains('@', StringComparison.Ordinal));
        if (candidate is null)
        {
            return null;
        }

        candidate = candidate.Trim().Trim('<', '>').ToLowerInvariant();
        var at = candidate.LastIndexOf('@');
        return at > 0 && at < candidate.Length - 1 && !candidate.Any(char.IsWhiteSpace) ? candidate : null;
    }

    /// <summary>Decodes RFC 2047 encoded words; whitespace between adjacent encoded words is dropped.</summary>
    public static string DecodeWords(string value)
    {
        if (!value.Contains("=?", StringComparison.Ordinal))
        {
            return value;
        }

        var joined = AdjacentWordsPattern().Replace(value, "$1$2");
        return EncodedWordPattern().Replace(joined, m =>
        {
            var charset = m.Groups[1].Value;
            var star = charset.IndexOf('*', StringComparison.Ordinal);
            if (star >= 0)
            {
                charset = charset[..star];
            }

            var encoding = FindEncoding(charset);
            if (encoding is null)
            {
                return m.Value;
            }

            try
            {
                var payload = m.Groups[3].Value;
                var raw = m.Groups[2].Value is "B" or "b" ? Convert.FromBase64String(payload) : DecodeQ(payload);
                return encoding.GetString(raw);
            }
            catch (FormatException)
            {
                return m.Value;
            }
        });
    }

    /// <summary>Parses RFC 5322 dates (with or without weekday, seconds, comments; numeric or named zones).</summary>
    public static DateTimeOffset? ParseDate(string value)
    {
        var cleaned = CommentPattern().Replace(value, " ").Trim();
        var m = DatePattern().Match(cleaned);
        if (!m.Success)
        {
            return null;
        }

        var months = new[] { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
        var month = Array.IndexOf(months, m.Groups["mon"].Value.ToLowerInvariant()) + 1;
        if (month == 0)
        {
            return null;
        }

        var year = int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture);
        if (m.Groups["y"].Value.Length == 2)
        {
            year += year < 50 ? 2000 : 1900;
        }

        var offset = ParseZone(m.Groups["z"].Value);
        if (offset is null)
        {
            return null;
        }

        try
        {
            return new DateTimeOffset(
                year,
                month,
                int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups["min"].Value, CultureInfo.InvariantCulture),
                m.Groups["s"].Success ? int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture) : 0,
                offset.Value);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static TimeSpan? ParseZone(string zone)
    {
        if (zone.Length == 5 && zone[0] is '+' or '-' && zone[1..].All(char.IsAsciiDigit))
        {
            var h = int.Parse(zone.AsSpan(1, 2), CultureInfo.InvariantCulture);
            var mm = int.Parse(zone.AsSpan(3, 2), CultureInfo.InvariantCulture);
            if (h > 14 || mm > 59)
            {
                return null;
            }

            var span = new TimeSpan(h, mm, 0);
            return zone[0] == '-' ? -span : span;
        }

        return zone.ToUpperInvariant() switch
        {
            "" or "UT" or "GMT" or "Z" or "UTC" => TimeSpan.Zero,
            "EST" => TimeSpan.FromHours(-5),
            "EDT" => TimeSpan.FromHours(-4),
            "CST" => TimeSpan.FromHours(-6),
            "CDT" => TimeSpan.FromHours(-5),
            "MST" => TimeSpan.FromHours(-7),
            "MDT" => TimeSpan.FromHours(-6),
            "PST" => TimeSpan.FromHours(-8),
            "PDT" => TimeSpan.FromHours(-7),
            _ => TimeSpan.Zero, // RFC 5322 4.3: unknown alphabetic zones are treated as +0000
        };
    }

    private static byte[] DecodeQ(string payload)
    {
        var output = new List<byte>(payload.Length);
        for (var i = 0; i < payload.Length; i++)
        {
            var c = payload[i];
            if (c == '_')
            {
                output.Add((byte)' ');
            }
            else if (c == '=' && i + 2 < payload.Length && Uri.IsHexDigit(payload[i + 1]) && Uri.IsHexDigit(payload[i + 2]))
            {
                output.Add(Convert.ToByte(payload.Substring(i + 1, 2), 16));
                i += 2;
            }
            else
            {
                output.Add((byte)c);
            }
        }

        return output.ToArray();
    }

    private static Encoding? FindEncoding(string charset)
    {
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(charset) ?? Encoding.GetEncoding(charset);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string DecodeRaw(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    [GeneratedRegex(@"<([^<>\s]+@[^<>\s]+)>", RegexOptions.CultureInvariant)]
    private static partial Regex MessageIdPattern();

    [GeneratedRegex(@"<([^<>]*)>", RegexOptions.CultureInvariant)]
    private static partial Regex AngleAddressPattern();

    [GeneratedRegex(@"(\?=)\s+(=\?)", RegexOptions.CultureInvariant)]
    private static partial Regex AdjacentWordsPattern();

    [GeneratedRegex(@"=\?([^?\s]+)\?([BbQq])\?([^?\s]*)\?=", RegexOptions.CultureInvariant)]
    private static partial Regex EncodedWordPattern();

    [GeneratedRegex(@"\([^()]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex CommentPattern();

    [GeneratedRegex(@"^(?:[A-Za-z]{3},?\s*)?(?<d>\d{1,2})\s+(?<mon>[A-Za-z]{3})\s+(?<y>\d{2}|\d{4})\s+(?<h>\d{1,2}):(?<min>\d{2})(?::(?<s>\d{2}))?\s*(?<z>[+-]\d{4}|[A-Za-z]{1,5})?", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();
}

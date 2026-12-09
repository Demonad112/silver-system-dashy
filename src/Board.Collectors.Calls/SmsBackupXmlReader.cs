using System.Globalization;
using System.Xml;
using Board.Core.Calls;

namespace Board.Collectors.Calls;

/// <summary>Result of reading one call-log export: the calls plus how many <c>call</c> elements were unusable.</summary>
public sealed record CallLogRead(IReadOnlyList<RawCall> Calls, int SkippedElements);

/// <summary>
/// Reads an SMS Backup &amp; Restore call-log export (<c>&lt;calls&gt;&lt;call number= date= duration= type= .../&gt;</c>).
/// Only <c>number</c>, <c>date</c> (Unix ms), <c>duration</c> (s) and <c>type</c> are read; every other attribute
/// (contact_name, readable_date, subscription ids, ...) and any unknown element is ignored, so new app versions are
/// tolerated and contact names never enter the board. DTDs and external entities are refused.
/// </summary>
public static class SmsBackupXmlReader
{
    /// <summary>Upper bound on calls read from one file (an export of years of history is ~100k calls).</summary>
    public const int MaxCalls = 200_000;

    /// <exception cref="InvalidDataException">The file is not well-formed XML or not a call-log export.</exception>
    public static CallLogRead Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
            MaxCharactersInDocument = 256L * 1024 * 1024,
            CloseInput = false,
        };

        var calls = new List<RawCall>();
        var skipped = 0;
        try
        {
            using var reader = XmlReader.Create(stream, settings);
            if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "calls")
            {
                throw new InvalidDataException("Not a call-log export (root element must be <calls>).");
            }

            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "call" || reader.Depth != 1)
                {
                    continue;
                }

                if (calls.Count >= MaxCalls)
                {
                    skipped++;
                    continue;
                }

                if (TryParse(reader, out var call))
                {
                    calls.Add(call);
                }
                else
                {
                    skipped++;
                }
            }
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"Call-log export is not well-formed XML (line {ex.LineNumber}).", ex);
        }

        return new CallLogRead(calls, skipped);
    }

    private static bool TryParse(XmlReader reader, out RawCall call)
    {
        call = null!;
        if (!long.TryParse(reader.GetAttribute("date"), NumberStyles.None, CultureInfo.InvariantCulture, out var ms)
            || ms is <= 0 or > 253_402_300_799_999)
        {
            return false;
        }

        var durationText = reader.GetAttribute("duration");
        var duration = 0;
        if (!string.IsNullOrEmpty(durationText)
            && (!int.TryParse(durationText, NumberStyles.None, CultureInfo.InvariantCulture, out duration) || duration > 86_400))
        {
            return false;
        }

        _ = int.TryParse(reader.GetAttribute("type"), NumberStyles.None, CultureInfo.InvariantCulture, out var type);
        var direction = type switch
        {
            1 => CallDirection.Incoming,
            2 => CallDirection.Outgoing,
            3 => CallDirection.Missed,
            4 => CallDirection.Voicemail,
            5 => CallDirection.Rejected,
            6 => CallDirection.Blocked,
            _ => CallDirection.Other,
        };
        call = new RawCall(reader.GetAttribute("number"), DateTimeOffset.FromUnixTimeMilliseconds(ms), duration, direction);
        return true;
    }
}

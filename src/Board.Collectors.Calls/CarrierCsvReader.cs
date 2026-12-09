using System.Globalization;
using System.Text;
using Board.Core.Calls;

namespace Board.Collectors.Calls;

/// <summary>One call from a carrier statement. <see cref="Line"/> is the 1-based CSV line for messages.</summary>
public sealed record CarrierCall(int Line, DateTimeOffset At, string? Number, int DurationSeconds, CallDirection Direction);

public sealed record CarrierCsvRead(IReadOnlyList<CarrierCall> Calls, IReadOnlyList<int> SkippedLines);

/// <summary>
/// Reads a carrier call-detail CSV (D134). Carriers differ, so columns are found by header name (case-insensitive):
/// a date+time column or separate date and time columns, a number column, a duration column, and optionally a
/// direction column. Durations may be <c>h:mm:ss</c>, <c>m:ss</c>, seconds, or minutes when the header says "min".
/// Dates are ISO or North American month-first, in <paramref name="zone"/>. Rows that do not parse are skipped and
/// reported by line number only (values are never echoed).
/// </summary>
public static class CarrierCsvReader
{
    private static readonly string[] DateTimeHeaders = ["date/time", "datetime", "date & time", "date time", "start time", "start", "call start", "call date/time"];
    private static readonly string[] DateHeaders = ["date", "call date"];
    private static readonly string[] TimeHeaders = ["time", "call time"];
    private static readonly string[] NumberHeaders = ["number", "phone number", "other number", "other party", "to/from", "called number", "calling number", "destination", "origin", "phone", "number called"];
    private static readonly string[] DurationHeaders = ["duration", "duration (sec)", "duration (s)", "duration (secs)", "seconds", "duration (min)", "duration (mins)", "minutes", "mins", "min"];
    private static readonly string[] DirectionHeaders = ["direction", "type", "call type", "in/out"];

    private static readonly string[] Formats =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd h:mm tt", "yyyy-MM-dd h:mm:ss tt",
        "M/d/yyyy H:mm", "M/d/yyyy H:mm:ss", "M/d/yyyy h:mm tt", "M/d/yyyy h:mm:ss tt",
        "MM/dd/yyyy HH:mm", "MM/dd/yyyy HH:mm:ss", "MM/dd/yyyy hh:mm tt", "MM/dd/yyyy hh:mm:ss tt",
    ];

    /// <exception cref="InvalidDataException">No header row, or a required column is missing.</exception>
    public static CarrierCsvRead Read(TextReader reader, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(zone);
        var header = ReadRecord(reader, out _);
        if (header is null)
        {
            throw new InvalidDataException("The carrier CSV is empty.");
        }

        var names = header.Select(h => h.Trim().Trim('﻿').ToLowerInvariant()).ToList();
        int Find(string[] options) => names.FindIndex(options.Contains);
        var dateTimeCol = Find(DateTimeHeaders);
        var dateCol = Find(DateHeaders);
        var timeCol = Find(TimeHeaders);
        var numberCol = Find(NumberHeaders);
        var durationCol = Find(DurationHeaders);
        var directionCol = Find(DirectionHeaders);
        if (dateTimeCol < 0 && (dateCol < 0 || timeCol < 0))
        {
            throw new InvalidDataException("The carrier CSV needs a date/time column, or a date and a time column.");
        }

        if (numberCol < 0 || durationCol < 0)
        {
            throw new InvalidDataException("The carrier CSV needs a number column and a duration column.");
        }

        var minutes = names[durationCol].Contains("min", StringComparison.Ordinal);
        var calls = new List<CarrierCall>();
        var skipped = new List<int>();
        var line = 1;
        while (ReadRecord(reader, out var lines) is { } row)
        {
            var at = line + 1;
            line += lines;
            if (row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            string Cell(int i) => i >= 0 && i < row.Count ? row[i].Trim() : string.Empty;
            var when = dateTimeCol >= 0 ? Cell(dateTimeCol) : Cell(dateCol) + " " + Cell(timeCol);
            if (!DateTime.TryParseExact(when, Formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var local)
                || !TryDuration(Cell(durationCol), minutes, out var seconds))
            {
                skipped.Add(at);
                continue;
            }

            var offset = zone.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
            var number = Cell(numberCol);
            calls.Add(new CarrierCall(at, new DateTimeOffset(local, offset).ToUniversalTime(), number.Length == 0 ? null : number, seconds, Direction(Cell(directionCol))));
        }

        return new CarrierCsvRead(calls, skipped);
    }

    internal static bool TryDuration(string text, bool minutes, out int seconds)
    {
        seconds = 0;
        if (text.Length == 0)
        {
            return false;
        }

        if (text.Contains(':', StringComparison.Ordinal))
        {
            var parts = text.Split(':');
            if (parts.Length is < 2 or > 3)
            {
                return false;
            }

            var total = 0;
            foreach (var p in parts)
            {
                if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v < 0)
                {
                    return false;
                }

                total = checked(total * 60 + v);
            }

            seconds = total;
            return seconds <= 86_400;
        }

        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n))
        {
            return false;
        }

        seconds = (int)Math.Round(minutes ? n * 60 : n, MidpointRounding.AwayFromZero);
        return seconds <= 86_400;
    }

    private static CallDirection Direction(string text) => text.Trim().ToLowerInvariant() switch
    {
        "in" or "incoming" or "inbound" or "received" or "rcvd" => CallDirection.Incoming,
        "out" or "outgoing" or "outbound" or "dialed" or "dialled" => CallDirection.Outgoing,
        "missed" => CallDirection.Missed,
        "voicemail" or "vm" => CallDirection.Voicemail,
        _ => CallDirection.Other,
    };

    /// <summary>RFC 4180 record: quoted fields may hold commas, doubled quotes and line breaks.</summary>
    private static List<string>? ReadRecord(TextReader reader, out int lines)
    {
        lines = 0;
        var first = reader.ReadLine();
        if (first is null)
        {
            return null;
        }

        lines = 1;
        var fields = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        var text = first;
        var i = 0;
        while (true)
        {
            if (i >= text.Length)
            {
                if (quoted)
                {
                    var next = reader.ReadLine();
                    if (next is null)
                    {
                        break;
                    }

                    lines++;
                    sb.Append('\n');
                    text = next;
                    i = 0;
                    continue;
                }

                break;
            }

            var c = text[i++];
            if (quoted)
            {
                if (c == '"' && i < text.Length && text[i] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    sb.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }

        fields.Add(sb.ToString());
        return fields;
    }
}

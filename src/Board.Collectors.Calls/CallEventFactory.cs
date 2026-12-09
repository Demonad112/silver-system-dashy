using System.Globalization;
using Board.Core.Calls;
using Board.Core.Events;
using Board.Store;

namespace Board.Collectors.Calls;

/// <summary>
/// Turns a call into a content-free <see cref="Event"/> plus its <see cref="StoredCall"/> row. The number is normalised,
/// hashed and cut to a last-4 hint here and goes no further (D9).
/// </summary>
public sealed class CallEventFactory
{
    /// <summary>Imported calls: pointer = number hash + start ms + direction, so a re-import gives the same event id.</summary>
    public const string ImportedScheme = "call-log";

    /// <summary>Quick-logged calls: a random id per entry.</summary>
    public const string ManualScheme = "call-manual";

    private readonly NumberHasher _hasher;
    private readonly NumberMatcher _matcher;
    private readonly string _countryCode;

    public CallEventFactory(NumberHasher hasher, NumberMatcher matcher, string defaultCountryCode)
    {
        _hasher = hasher;
        _matcher = matcher;
        _countryCode = defaultCountryCode;
    }

    /// <summary>Hash, last-4 and matched client for a raw number (all null when it is private or not E.164).</summary>
    public (string? Hash, string? Last4, string? ClientId) Identify(string? rawNumber)
    {
        var n = PhoneNumber.Normalize(rawNumber, _countryCode);
        return n is null ? (null, null, null) : (_hasher.Hash(n), PhoneNumber.Last4(n), _matcher.Match(n));
    }

    public (Event Event, StoredCall Call) FromImport(RawCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var (hash, last4, client) = Identify(call.Number);
        var at = call.At.ToUniversalTime();
        var pointer = new Pointer(
            ImportedScheme,
            string.Create(CultureInfo.InvariantCulture, $"{hash ?? "private"}:{at.ToUnixTimeMilliseconds()}:{(int)call.Direction}"));
        return Build(pointer, client, hash, last4, call.Direction, at, call.DurationSeconds, CallOrigin.Xml);
    }

    /// <summary>A quick-logged call. <paramref name="clientId"/> chosen on the form wins over the number match.</summary>
    public (Event Event, StoredCall Call) FromQuickLog(string entryId, string? clientId, string? rawNumber, CallDirection direction, DateTimeOffset startedAt, int durationSeconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var (hash, last4, matched) = Identify(rawNumber);
        return Build(new Pointer(ManualScheme, entryId), clientId ?? matched, hash, last4, direction, startedAt.ToUniversalTime(), durationSeconds, CallOrigin.Manual);
    }

    /// <summary>Short title, e.g. "Incoming call, 4 min (…0123)". Encrypted in the store like every subject.</summary>
    public static string Describe(CallDirection direction, int durationSeconds, string? last4, CallOrigin origin)
    {
        var what = direction switch
        {
            CallDirection.Incoming => "Incoming call",
            CallDirection.Outgoing => "Outgoing call",
            CallDirection.Missed => "Missed call",
            CallDirection.Voicemail => "Voicemail",
            CallDirection.Rejected => "Rejected call",
            CallDirection.Blocked => "Blocked call",
            _ => "Call",
        };
        var parts = new List<string> { origin == CallOrigin.Manual ? what + " (logged)" : what };
        if (durationSeconds > 0)
        {
            parts[0] += ", " + Duration(durationSeconds);
        }

        return last4 is null ? parts[0] : $"{parts[0]} (…{last4})";
    }

    public static string Duration(int seconds) => seconds < 60
        ? string.Create(CultureInfo.InvariantCulture, $"{seconds} s")
        : string.Create(CultureInfo.InvariantCulture, $"{(seconds + 59) / 60} min");

    private static (Event, StoredCall) Build(Pointer pointer, string? client, string? hash, string? last4, CallDirection direction, DateTimeOffset at, int duration, CallOrigin origin)
    {
        var id = pointer.EventId(Source.Call);
        var ev = new Event(id, at, Source.Call, Kind.Call, client, null, Describe(direction, duration, last4, origin), pointer, hash, 0);
        return (ev, new StoredCall(id, client, hash, last4, direction, at, Math.Max(0, duration), origin));
    }
}

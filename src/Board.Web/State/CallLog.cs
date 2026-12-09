using System.Collections.Concurrent;
using System.Globalization;
using Board.Core.Calls;
using Microsoft.AspNetCore.Http;

namespace Board.Web.Model;

/// <summary>
/// A validated quick-log entry (B07). <see cref="Number"/> is the raw number as typed and lives in memory only: the
/// store-backed log hashes it and keeps the last four digits (D9). <see cref="Summary"/> becomes the draft time entry's
/// note and is stored encrypted.
/// </summary>
public sealed record QuickLogEntry(
    string? ClientId,
    CallDirection Direction,
    string? Number,
    DateTimeOffset StartedAt,
    int DurationSeconds,
    int Minutes,
    string Summary);

/// <summary>Whether a call has time logged against it (B07 reconciliation).</summary>
public enum CallTimeStatus
{
    Logged,
    NoTimeLogged,
    Short,
    NotConnected,
}

/// <summary>A call as the calls page shows it: no number beyond the last four digits.</summary>
public sealed record LoggedCall(
    string EventId,
    DateTimeOffset At,
    string? ClientId,
    CallDirection Direction,
    int DurationSeconds,
    string? Last4,
    CallOrigin Origin,
    CallTimeStatus Status,
    int? DraftMinutes);

/// <summary>Where quick-logged calls go. Live mode: the encrypted store (event + call row + draft in one transaction). Demo: memory.</summary>
public interface ICallLog
{
    public Task<LoggedCall> LogAsync(QuickLogEntry entry, CancellationToken ct);

    /// <summary>Calls since <paramref name="since"/>, newest first, each with its time status.</summary>
    public Task<IReadOnlyList<LoggedCall>> RecentAsync(DateTimeOffset since, int limit, CancellationToken ct);
}

/// <summary>Form rules for the quick-log (shared by every <see cref="ICallLog"/>).</summary>
public static class QuickLog
{
    public const int MaxSummaryLength = 500;
    public const int MaxMinutes = 1440;
    public const int MaxNumberLength = 32;

    /// <summary>How long a form may stay open and still count its elapsed time (older forms use the minutes field or now).</summary>
    public static readonly TimeSpan MaxOpen = TimeSpan.FromHours(12);

    /// <summary>Validates the posted form; throws <see cref="BoardInputException"/> with a user-facing message.</summary>
    public static QuickLogEntry Parse(IFormCollection form, DateTimeOffset now, IReadOnlyList<BoardClient> clients)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(clients);
        var clientId = Trimmed(form["client"]);
        if (clientId is not null && !clients.Any(c => string.Equals(c.Id, clientId, StringComparison.Ordinal)))
        {
            throw new BoardInputException("Pick a client from the list, or choose no client.");
        }

        var direction = (Trimmed(form["direction"]) ?? "outgoing") switch
        {
            "outgoing" => CallDirection.Outgoing,
            "incoming" => CallDirection.Incoming,
            _ => throw new BoardInputException("Direction must be outgoing or incoming."),
        };

        var number = Trimmed(form["number"]);
        if (number is not null && (number.Length > MaxNumberLength || !number.All(c => char.IsAsciiDigit(c) || c is '+' or ' ' or '-' or '.' or '(' or ')')))
        {
            throw new BoardInputException("The number may hold digits, spaces and + - . ( ) only.");
        }

        var summary = Trimmed(form["summary"]) ?? string.Empty;
        if (summary.Length > MaxSummaryLength)
        {
            throw new BoardInputException($"The summary must be at most {MaxSummaryLength} characters.");
        }

        var started = now;
        if (DateTimeOffset.TryParse(form["started"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var s) && s <= now && now - s <= MaxOpen)
        {
            started = s;
        }

        var elapsed = (int)Math.Clamp((now - started).TotalSeconds, 0, MaxMinutes * 60);
        int minutes;
        var typed = Trimmed(form["minutes"]);
        if (typed is not null)
        {
            if (!int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out minutes) || minutes is < 1 or > MaxMinutes)
            {
                throw new BoardInputException($"Minutes must be a whole number from 1 to {MaxMinutes}.");
            }
        }
        else
        {
            minutes = Math.Max(1, (elapsed + 59) / 60);
        }

        return new QuickLogEntry(clientId, direction, number, typed is null ? started : now.AddMinutes(-minutes), typed is null ? elapsed : minutes * 60, minutes, summary);
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Calls in memory (demo data and tests). Numbers are cut to the last four digits here too.</summary>
public sealed class InMemoryCallLog : ICallLog
{
    private readonly ConcurrentDictionary<string, LoggedCall> calls = new(StringComparer.Ordinal);

    public Task<LoggedCall> LogAsync(QuickLogEntry entry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var digits = new string((entry.Number ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        var call = new LoggedCall(
            Guid.NewGuid().ToString("N"),
            entry.StartedAt,
            entry.ClientId,
            entry.Direction,
            entry.DurationSeconds,
            digits.Length >= 4 ? digits[^4..] : null,
            CallOrigin.Manual,
            CallTimeStatus.Logged,
            entry.Minutes);
        calls[call.EventId] = call;
        return Task.FromResult(call);
    }

    public Task<IReadOnlyList<LoggedCall>> RecentAsync(DateTimeOffset since, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LoggedCall>>(calls.Values.Where(c => c.At >= since).OrderByDescending(c => c.At).ThenBy(c => c.EventId, StringComparer.Ordinal).Take(limit).ToList());
}

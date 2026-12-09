using Board.Core.Events;
using Board.Rules.Correlation;
using Board.Rules.Model;

namespace Board.Web.Model;

/// <summary>Open item counts per level inside the attention window.</summary>
public sealed record LevelCounts(int Red, int Amber, int Info)
{
    public static LevelCounts Empty { get; } = new(0, 0, 0);

    public int Total => Red + Amber + Info;
}

/// <summary>One row of the ranked list. <see cref="Reason"/> is never empty.</summary>
public sealed record RankedClient(
    int Rank,
    BoardClient Client,
    Level Level,
    int Score,
    string Reason,
    LevelCounts Counts,
    DateTimeOffset? LastAt);

/// <summary>A client hidden from the ranking until <see cref="Until"/>, with the reason Addy gave.</summary>
public sealed record SnoozedClient(BoardClient Client, DateTimeOffset Until, string Reason, Level LevelBeneath, LevelCounts Counts);

/// <summary>The morning screen: who needs me (red/amber), who is quiet, who is snoozed.</summary>
public sealed record RankedBoard(
    DateTimeOffset AsOf,
    TimeSpan Window,
    IReadOnlyList<RankedClient> NeedsMe,
    IReadOnlyList<RankedClient> Quiet,
    IReadOnlyList<SnoozedClient> Snoozed);

/// <summary>One line in the unified timeline or a client's vault timeline.</summary>
public sealed record TimelineItem(
    string EventId,
    DateTimeOffset At,
    Level Level,
    int Score,
    Source Source,
    Kind Kind,
    string? ClientId,
    string? ClientName,
    string Subject,
    string Reason);

/// <summary>Pure ranking and timeline logic. No I/O, no clock: callers pass <c>asOf</c>.</summary>
public static class Ranker
{
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromHours(24);

    public static RankedBoard Rank(BoardData data, IReadOnlyDictionary<string, Snooze> snoozes, DateTimeOffset asOf, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(snoozes);
        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "Window must be positive.");
        }

        var from = asOf - window;
        var byClient = data.Threads
            .Where(t => t.ClientId is not null && t.LastAt > from && t.LastAt <= asOf)
            .GroupBy(t => t.ClientId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var rows = new List<(BoardClient Client, Level Level, int Score, string Reason, LevelCounts Counts, DateTimeOffset? LastAt)>();
        var snoozed = new List<SnoozedClient>();

        foreach (var client in data.Clients)
        {
            var threads = byClient.TryGetValue(client.Id, out var list) ? list : [];
            var counts = Count(threads);
            var top = threads
                .Where(t => t.Level >= Level.Info)
                .OrderByDescending(t => t.Level)
                .ThenByDescending(t => t.Score)
                .ThenByDescending(t => t.LastAt)
                .ThenBy(t => t.ThreadId, StringComparer.Ordinal)
                .FirstOrDefault();
            var level = top?.Level ?? Level.Noise;
            var score = top?.Score ?? 0;
            DateTimeOffset? lastAt = threads.Count == 0 ? null : threads.Max(t => t.LastAt);

            if (snoozes.TryGetValue(client.Id, out var snooze) && snooze.Until > asOf)
            {
                snoozed.Add(new SnoozedClient(client, snooze.Until, snooze.Reason, level, counts));
                continue;
            }

            rows.Add((client, level, score, ReasonFor(top, counts, window), counts, lastAt));
        }

        var ordered = rows
            .OrderByDescending(r => r.Level)
            .ThenByDescending(r => r.Score)
            .ThenByDescending(r => r.Counts.Red)
            .ThenByDescending(r => r.Counts.Amber)
            .ThenByDescending(r => r.Client.Vip)
            .ThenByDescending(r => r.LastAt ?? DateTimeOffset.MinValue)
            .ThenBy(r => r.Client.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Client.Id, StringComparer.Ordinal)
            .Select((r, i) => new RankedClient(i + 1, r.Client, r.Level, r.Score, r.Reason, r.Counts, r.LastAt))
            .ToList();

        return new RankedBoard(
            asOf,
            window,
            ordered.Where(r => r.Level >= Level.Amber).ToList(),
            ordered.Where(r => r.Level < Level.Amber).ToList(),
            snoozed.OrderBy(s => s.Until).ThenBy(s => s.Client.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    public static IReadOnlyList<TimelineItem> Timeline(
        BoardData data,
        DateTimeOffset asOf,
        TimeSpan window,
        bool includeNoise,
        string? clientId,
        int limit)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var from = asOf - window;
        var names = data.Clients.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);
        return data.Events
            .Where(e => e.Event.At > from && e.Event.At <= asOf)
            .Where(e => includeNoise || e.Classification.Level >= Level.Info)
            .Where(e => clientId is null || string.Equals(e.Event.ClientId, clientId, StringComparison.Ordinal))
            .OrderByDescending(e => e.Event.At)
            .ThenBy(e => e.Event.Id, StringComparer.Ordinal)
            .Take(limit)
            .Select(e => new TimelineItem(
                e.Event.Id,
                e.Event.At,
                e.Classification.Level,
                e.Classification.Score,
                e.Event.Source,
                e.Event.Kind,
                e.Event.ClientId,
                e.Event.ClientId is not null && names.TryGetValue(e.Event.ClientId, out var n) ? n : null,
                e.Event.Subject,
                e.Classification.Explanation.Summary))
            .ToList();
    }

    internal static LevelCounts Count(IReadOnlyCollection<IncidentThread> threads) => new(
        threads.Count(t => t.Level == Level.Red),
        threads.Count(t => t.Level == Level.Amber),
        threads.Count(t => t.Level == Level.Info));

    internal static string ReasonFor(IncidentThread? top, LevelCounts counts, TimeSpan window)
    {
        var hours = (int)Math.Round(window.TotalHours);
        if (top is null)
        {
            return $"Nothing needs you in the last {hours} h";
        }

        var parts = new List<string>();
        if (counts.Red > 0)
        {
            parts.Add($"{counts.Red} red");
        }

        if (counts.Amber > 0)
        {
            parts.Add($"{counts.Amber} amber");
        }

        if (counts.Info > 0)
        {
            parts.Add($"{counts.Info} info");
        }

        return $"{top.Reason} · {string.Join(", ", parts)}";
    }
}

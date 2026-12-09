using Board.Core.Events;
using Board.Rules.Model;

namespace Board.Rules.Correlation;

/// <summary>An event with its classification.</summary>
public sealed record ClassifiedEvent(Event Event, Classification Classification);

/// <summary>
/// Events about one device at one client within a time window, collapsed into a single line.
/// Level and score are the maximum of the members; the reason is the top member's explanation.
/// </summary>
public sealed record IncidentThread(
    string ThreadId,
    string? ClientId,
    string? DeviceKey,
    IReadOnlyList<ClassifiedEvent> Items)
{
    public Level Level => Items.Max(i => i.Classification.Level);

    public int Score => Items.Max(i => i.Classification.Score);

    public DateTimeOffset FirstAt => Items.Min(i => i.Event.At);

    public DateTimeOffset LastAt => Items.Max(i => i.Event.At);

    public IReadOnlyList<Source> Sources => Items.Select(i => i.Event.Source).Distinct().OrderBy(s => s).ToList();

    /// <summary>Why this thread ranks where it does: the explanation of its highest-scoring member.</summary>
    public string Reason => Items
        .OrderByDescending(i => i.Classification.Score)
        .ThenBy(i => i.Event.At)
        .ThenBy(i => i.Event.Id, StringComparer.Ordinal)
        .First().Classification.Explanation.Summary;
}

/// <summary>
/// Groups classified events by client + device. A new thread starts when the gap to the previous
/// event on the same key exceeds the window. Events with no client or no resolvable device stand alone.
/// </summary>
public sealed class Correlator
{
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromHours(2);

    private readonly TimeSpan window;

    public Correlator(TimeSpan? window = null)
    {
        this.window = window ?? DefaultWindow;
        if (this.window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "Window must be positive.");
        }
    }

    public IReadOnlyList<IncidentThread> Correlate(
        IEnumerable<ClassifiedEvent> items,
        Func<string?, ClientContext?> contextLookup)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(contextLookup);

        var ordered = items
            .OrderBy(i => i.Event.At)
            .ThenBy(i => i.Event.Id, StringComparer.Ordinal)
            .ToList();

        var open = new Dictionary<(string Client, string Device), List<ClassifiedEvent>>();
        var threads = new List<List<ClassifiedEvent>>();
        var keys = new List<(string? Client, string? Device)>();

        foreach (var item in ordered)
        {
            var client = item.Event.ClientId;
            var device = client is null ? null : ResolveDevice(item.Event, contextLookup(client));
            if (client is null || device is null)
            {
                threads.Add([item]);
                keys.Add((client, device));
                continue;
            }

            var key = (client, device);
            if (open.TryGetValue(key, out var current) && item.Event.At - current[^1].Event.At <= window)
            {
                current.Add(item);
                continue;
            }

            var fresh = new List<ClassifiedEvent> { item };
            open[key] = fresh;
            threads.Add(fresh);
            keys.Add((client, device));
        }

        return threads
            .Select((t, i) => new IncidentThread($"t-{t[0].Event.Id}", keys[i].Client, keys[i].Device, t))
            .ToList();
    }

    /// <summary>Device key on the event, else the first known device alias named in the subject. Upper-cased.</summary>
    public static string? ResolveDevice(Event ev, ClientContext? ctx)
    {
        if (!string.IsNullOrWhiteSpace(ev.DeviceKey))
        {
            return ev.DeviceKey.Trim().ToUpperInvariant();
        }

        if (ctx is null)
        {
            return null;
        }

        foreach (var alias in ctx.DeviceAliases.OrderBy(a => a, StringComparer.Ordinal))
        {
            if (alias.Length > 0 && ev.Subject.Contains(alias, StringComparison.OrdinalIgnoreCase))
            {
                return alias.ToUpperInvariant();
            }
        }

        return null;
    }
}

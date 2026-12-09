using Board.Core.Events;

namespace Board.Collectors.Mail;

/// <summary>Counts from one collection run. No addresses, subjects or ids: safe to print and audit.</summary>
public sealed record MailRunStats(int Messages, int Matched, int Unmatched, int Ambiguous, int Skipped)
{
    public static MailRunStats Empty { get; } = new(0, 0, 0, 0, 0);

    public override string ToString() =>
        $"messages={Messages} matched={Matched} unmatched={Unmatched} ambiguous={Ambiguous} skipped={Skipped}";

    /// <summary>Builds events in a stable order (received time, then id), one per message id, and counts the matches.</summary>
    internal static (IReadOnlyList<Event> Events, MailRunStats Stats) Build(MailEventFactory factory, IEnumerable<MailMessageMeta> messages, int skipped)
    {
        var byId = new Dictionary<string, (Event Event, MatchKind Match)>(StringComparer.Ordinal);
        foreach (var m in messages)
        {
            var built = factory.CreateWithMatch(m);
            byId[built.Event.Id] = built;
        }

        var ordered = byId.Values.OrderBy(v => v.Event.At).ThenBy(v => v.Event.Id, StringComparer.Ordinal).ToList();
        var stats = new MailRunStats(
            ordered.Count,
            ordered.Count(v => v.Match is MatchKind.Domain or MatchKind.VipAddress),
            ordered.Count(v => v.Match == MatchKind.None),
            ordered.Count(v => v.Match == MatchKind.Ambiguous),
            skipped);
        return (ordered.Select(v => v.Event).ToList(), stats);
    }
}

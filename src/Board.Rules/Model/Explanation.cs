namespace Board.Rules.Model;

/// <summary>One rule that fired. Reasons come from rule files, never from message content.</summary>
public sealed record RuleHit(string RuleId, int Points, string Reason);

/// <summary>"Why is this red": the ordered list of rules that fired and what they added.</summary>
public sealed record Explanation(IReadOnlyList<RuleHit> Hits)
{
    /// <summary>Human-readable one-liner, e.g. <c>Server offline (+50); VIP client (+10)</c>.</summary>
    public string Summary => Hits.Count == 0
        ? "No rule matched"
        : string.Join("; ", Hits.Select(h => $"{h.Reason} ({(h.Points >= 0 ? "+" : string.Empty)}{h.Points})"));
}

/// <summary>Result of classifying one event.</summary>
/// <param name="EventId">Event id.</param>
/// <param name="Level">Attention level.</param>
/// <param name="Score">Clamped 0..100 score.</param>
/// <param name="Explanation">Rules that fired.</param>
/// <param name="RuleHash">Hash of the rule set used, so approvals can bind to it.</param>
public sealed record Classification(string EventId, Level Level, int Score, Explanation Explanation, string RuleHash);

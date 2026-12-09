namespace Board.Rules.Model;

/// <summary>An ordered, validated rule set with a stable content hash.</summary>
public sealed record RuleSet(Thresholds Thresholds, IReadOnlyList<Rule> Rules, string RuleHash);

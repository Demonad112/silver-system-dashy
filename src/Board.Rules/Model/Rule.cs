using Board.Core.Events;

namespace Board.Rules.Model;

/// <summary>
/// All set conditions must hold for a rule to fire. Regex lists: <c>SubjectAll</c> every pattern,
/// <c>SubjectAny</c> at least one, <c>SubjectNone</c> no pattern. Patterns are case-insensitive.
/// </summary>
public sealed record RuleCondition(
    IReadOnlyList<Source> Sources,
    IReadOnlyList<Kind> Kinds,
    IReadOnlyList<string> SubjectAll,
    IReadOnlyList<string> SubjectAny,
    IReadOnlyList<string> SubjectNone,
    int? MinUrgencyHint,
    int? MaxUrgencyHint,
    bool? ClientVip,
    bool? SenderVip,
    bool? ClientKeyword,
    bool? SubjectNamesDevice,
    double? MinAgeHours,
    int? MinScoreSoFar);

/// <summary>One scoring rule: when the condition holds, add <c>Score</c> and record <c>Reason</c>.</summary>
public sealed record Rule(string Id, string Description, RuleCondition When, int Score, string Reason);

/// <summary>Score cut-offs: a score at or above each threshold maps to that level.</summary>
public sealed record Thresholds(int Red, int Amber, int Info)
{
    public static Thresholds Default { get; } = new(70, 40, 10);

    public Level LevelFor(int score) =>
        score >= Red ? Level.Red :
        score >= Amber ? Level.Amber :
        score >= Info ? Level.Info :
        Level.Noise;
}

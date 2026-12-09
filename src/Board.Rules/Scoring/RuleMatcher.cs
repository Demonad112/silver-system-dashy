using System.Text.RegularExpressions;
using Board.Core.Events;
using Board.Rules.Model;

namespace Board.Rules.Scoring;

/// <summary>A rule with its regexes compiled once.</summary>
internal sealed class CompiledRule
{
    public CompiledRule(Rule rule)
    {
        Rule = rule;
        All = rule.When.SubjectAll.Select(RuleMatcher.Compile).ToList();
        Any = rule.When.SubjectAny.Select(RuleMatcher.Compile).ToList();
        None = rule.When.SubjectNone.Select(RuleMatcher.Compile).ToList();
    }

    public Rule Rule { get; }

    public IReadOnlyList<Regex> All { get; }

    public IReadOnlyList<Regex> Any { get; }

    public IReadOnlyList<Regex> None { get; }
}

/// <summary>Evaluates one rule condition against one event. Pure; no I/O.</summary>
public static class RuleMatcher
{
    /// <summary>NonBacktracking keeps regex cost linear, so a bad pattern cannot stall ingest.</summary>
    public const RegexOptions RegexOptionsFor =
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    public static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    internal static Regex Compile(string pattern) => new(pattern, RegexOptionsFor, RegexTimeout);

    internal static bool Matches(
        CompiledRule compiled,
        Event ev,
        ClientContext ctx,
        double ageHours,
        int scoreSoFar)
    {
        var w = compiled.Rule.When;
        if (w.Sources.Count > 0 && !w.Sources.Contains(ev.Source))
        {
            return false;
        }

        if (w.Kinds.Count > 0 && !w.Kinds.Contains(ev.Kind))
        {
            return false;
        }

        if ((w.MinUrgencyHint is { } min && ev.UrgencyHint < min) ||
            (w.MaxUrgencyHint is { } max && ev.UrgencyHint > max))
        {
            return false;
        }

        if (w.ClientVip is { } cv && cv != ctx.Vip)
        {
            return false;
        }

        if (w.SenderVip is { } sv && sv != (ev.SenderHash is not null && ctx.VipSenderHashes.Contains(ev.SenderHash)))
        {
            return false;
        }

        if (w.ClientKeyword is { } ck && ck != ContainsAny(ev.Subject, ctx.Keywords))
        {
            return false;
        }

        if (w.SubjectNamesDevice is { } nd && nd != ContainsAny(ev.Subject, ctx.DeviceAliases))
        {
            return false;
        }

        if (w.MinAgeHours is { } age && ageHours < age)
        {
            return false;
        }

        if (w.MinScoreSoFar is { } floor && scoreSoFar < floor)
        {
            return false;
        }

        return compiled.All.All(r => r.IsMatch(ev.Subject)) &&
               (compiled.Any.Count == 0 || compiled.Any.Any(r => r.IsMatch(ev.Subject))) &&
               !compiled.None.Any(r => r.IsMatch(ev.Subject));
    }

    private static bool ContainsAny(string subject, IReadOnlyList<string> needles)
    {
        foreach (var n in needles)
        {
            if (n.Length > 0 && subject.Contains(n, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

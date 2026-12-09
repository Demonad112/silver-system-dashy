using Board.Core.Events;
using Board.Rules.Model;

namespace Board.Rules.Scoring;

/// <summary>Hook for audit logging every classification (B02 wires the audit log here).</summary>
public interface IClassificationObserver
{
    void OnClassified(Event ev, Classification classification);
}

/// <summary>
/// Scores an event against a <see cref="RuleSet"/>: rules run in order, points add up, the total is
/// clamped to 0..100 and mapped to a <see cref="Level"/> by the thresholds.
/// </summary>
public sealed class RuleEngine
{
    private readonly RuleSet ruleSet;
    private readonly IReadOnlyList<CompiledRule> compiled;
    private readonly IClassificationObserver? observer;

    public RuleEngine(RuleSet ruleSet, IClassificationObserver? observer = null)
    {
        ArgumentNullException.ThrowIfNull(ruleSet);
        this.ruleSet = ruleSet;
        this.observer = observer;
        compiled = ruleSet.Rules.Select(r => new CompiledRule(r)).ToList();
    }

    public RuleSet RuleSet => ruleSet;

    /// <summary>Classify one event as seen at <paramref name="asOf"/> (age = asOf - event time).</summary>
    public Classification Classify(Event ev, ClientContext? context, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(ev);
        var ctx = context ?? ClientContext.Unknown(ev.ClientId);
        var ageHours = Math.Max(0, (asOf - ev.At).TotalHours);
        var hits = new List<RuleHit>();
        var running = 0;

        foreach (var c in compiled)
        {
            if (RuleMatcher.Matches(c, ev, ctx, ageHours, running))
            {
                running += c.Rule.Score;
                hits.Add(new RuleHit(c.Rule.Id, c.Rule.Score, c.Rule.Reason));
            }
        }

        var score = Math.Clamp(running, 0, 100);
        var result = new Classification(ev.Id, ruleSet.Thresholds.LevelFor(score), score, new Explanation(hits), ruleSet.RuleHash);
        observer?.OnClassified(ev, result);
        return result;
    }
}

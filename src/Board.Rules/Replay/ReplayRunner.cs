using System.Globalization;
using System.Text;
using Board.Rules.Correlation;
using Board.Rules.Model;
using Board.Rules.Scoring;

namespace Board.Rules.Replay;

/// <summary>A misclassified corpus event, kept for diagnosis.</summary>
public sealed record ReplayMiss(CorpusEvent Event, Level Actual, string Summary);

/// <summary>Replay outcome: accuracy, confusion matrix (expected x actual), per-rule hits, thread collapse.</summary>
public sealed record ReplayReport(
    string RuleHash,
    int Total,
    int Correct,
    IReadOnlyDictionary<(Level Expected, Level Actual), int> Confusion,
    IReadOnlyDictionary<string, int> RuleHits,
    IReadOnlyList<string> UnusedRules,
    int Threads,
    int RedWithoutReason,
    IReadOnlyList<ReplayMiss> Misses)
{
    public double Accuracy => Total == 0 ? 0 : (double)Correct / Total;

    public string Format(int maxMisses = 10)
    {
        var levels = new[] { Level.Red, Level.Amber, Level.Info, Level.Noise };
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"rule_hash: {RuleHash}\n");
        sb.Append(CultureInfo.InvariantCulture, $"events: {Total}  threads: {Threads}\n");
        sb.Append(CultureInfo.InvariantCulture, $"accuracy: {Accuracy * 100:0.00}% ({Correct}/{Total})\n");
        sb.Append(CultureInfo.InvariantCulture, $"red without rule id/reason: {RedWithoutReason}\n\n");
        sb.Append("confusion (rows expected, columns actual)\n");
        sb.Append(string.Concat("expected".PadRight(10), string.Concat(levels.Select(l => l.ToString().PadLeft(8))), "\n"));
        foreach (var e in levels)
        {
            sb.Append(e.ToString().PadRight(10));
            foreach (var a in levels)
            {
                sb.Append(Confusion.GetValueOrDefault((e, a)).ToString(CultureInfo.InvariantCulture).PadLeft(8));
            }

            sb.Append('\n');
        }

        sb.Append("\nrule hits\n");
        foreach (var (id, n) in RuleHits.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal))
        {
            sb.Append(CultureInfo.InvariantCulture, $"  {n,6}  {id}\n");
        }

        if (UnusedRules.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"unused rules: {string.Join(", ", UnusedRules)}\n");
        }

        if (Misses.Count > 0)
        {
            sb.Append("\nsample misses (expected -> actual: subject)\n");
            foreach (var m in Misses.Take(maxMisses))
            {
                sb.Append(CultureInfo.InvariantCulture, $"  {m.Event.Label} -> {m.Actual}: {m.Event.Subject}\n");
            }
        }

        return sb.ToString();
    }
}

/// <summary>Runs a rule set over a labeled corpus.</summary>
public static class ReplayRunner
{
    public static ReplayReport Run(Corpus corpus, RuleSet ruleSet)
    {
        ArgumentNullException.ThrowIfNull(corpus);
        ArgumentNullException.ThrowIfNull(ruleSet);

        var engine = new RuleEngine(ruleSet);
        var contexts = corpus.Clients.ToDictionary(c => c.Id, c => c.ToContext(), StringComparer.Ordinal);
        ClientContext? Lookup(string? id) => id is not null && contexts.TryGetValue(id, out var c) ? c : null;

        var confusion = new Dictionary<(Level, Level), int>();
        var hits = ruleSet.Rules.ToDictionary(r => r.Id, _ => 0, StringComparer.Ordinal);
        var misses = new List<ReplayMiss>();
        var classified = new List<ClassifiedEvent>();
        var correct = 0;
        var redWithoutReason = 0;

        foreach (var ce in corpus.Events)
        {
            var ev = ce.ToEvent();
            var cls = engine.Classify(ev, Lookup(ev.ClientId), ev.At.AddHours(ce.AgeHours));
            classified.Add(new ClassifiedEvent(ev, cls));
            confusion[(ce.Label, cls.Level)] = confusion.GetValueOrDefault((ce.Label, cls.Level)) + 1;
            foreach (var h in cls.Explanation.Hits)
            {
                hits[h.RuleId]++;
            }

            if (cls.Level == ce.Label)
            {
                correct++;
            }
            else
            {
                misses.Add(new ReplayMiss(ce, cls.Level, cls.Explanation.Summary));
            }

            if (cls.Level == Level.Red && !cls.Explanation.Hits.Any(h => h.RuleId.Length > 0 && h.Reason.Length > 0 && h.Points > 0))
            {
                redWithoutReason++;
            }
        }

        var threads = new Correlator().Correlate(classified, Lookup);
        var unused = hits.Where(k => k.Value == 0).Select(k => k.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        return new ReplayReport(ruleSet.RuleHash, corpus.Events.Count, correct, confusion, hits, unused, threads.Count, redWithoutReason, misses);
    }
}

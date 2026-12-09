using Board.Core.Events;
using Board.Rules.Loading;
using Board.Rules.Model;
using Board.Rules.Replay;
using CorpusGen;

namespace Board.Rules.Tests;

public class ReplayTests
{
    [Fact]
    public void Committed_corpus_is_the_deterministic_output_of_the_generator()
    {
        var temp = Path.Combine(Path.GetTempPath(), "corpus-" + Guid.NewGuid().ToString("N"));
        try
        {
            CorpusIo.Write(temp, CorpusGenerator.Generate());
            foreach (var f in new[] { CorpusIo.EventsFile, CorpusIo.ClientsFile, CorpusIo.ManifestFile })
            {
                Assert.Equal(
                    File.ReadAllText(Path.Combine(RepoPaths.Corpus, f)),
                    File.ReadAllText(Path.Combine(temp, f)));
            }
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void Generator_is_deterministic_and_seed_sensitive()
    {
        var a = CorpusGenerator.Generate(1).Events;
        var b = CorpusGenerator.Generate(1).Events;
        var c = CorpusGenerator.Generate(2).Events;
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }

    [Fact]
    public void Corpus_shape_matches_the_batch_card()
    {
        var corpus = CorpusIo.Read(RepoPaths.Corpus);
        Assert.Equal(14, corpus.Manifest.Days);
        Assert.InRange(corpus.Events.Count, 14 * 280, 14 * 320);
        Assert.Equal(corpus.Events.Count, corpus.Events.Select(e => e.ToEvent().Id).Distinct().Count());
        Assert.Contains(corpus.Events, e => e.Label == Level.Red);
        Assert.Contains(corpus.Events, e => e.Label == Level.Noise);
    }

    [Fact]
    public void Corpus_is_content_free_and_synthetic()
    {
        var text = File.ReadAllText(Path.Combine(RepoPaths.Corpus, CorpusIo.EventsFile));
        Assert.DoesNotContain("@", text, StringComparison.Ordinal);
        Assert.DoesNotContain("http", text, StringComparison.OrdinalIgnoreCase);
        var props = typeof(CorpusEvent).GetProperties().Select(p => p.Name.ToLowerInvariant());
        Assert.DoesNotContain(props, n => n.Contains("body", StringComparison.Ordinal) || n.Contains("attach", StringComparison.Ordinal));
    }

    [Fact]
    public void Report_counts_accuracy_confusion_and_rule_hits_on_a_tiny_corpus()
    {
        var set = RuleSetLoader.Parse([("a.yaml", "rules:\n  - id: t.hello\n    when: { sources: [mail], subject_any: ['hello'] }\n    score: 80\n    reason: Hello\n  - id: t.unused\n    when: { sources: [datto] }\n    score: 1\n    reason: Unused\n")]);
        CorpusEvent E(string subject, Level label, int n) =>
            new(TestEvents.T0.AddMinutes(n), Source.Mail, Kind.Message, "c1", null, subject, "x", $"r{n}", 0, null, 0, label);
        var corpus = new Corpus(
            new CorpusManifest("t", 1, 0, 1, 3, "x"),
            [new CorpusClient("c1", "C", false, [], [], [])],
            [E("hello there", Level.Red, 1), E("hello again", Level.Amber, 2), E("quiet", Level.Noise, 3)]);

        var report = ReplayRunner.Run(corpus, set);

        Assert.Equal(3, report.Total);
        Assert.Equal(2, report.Correct);
        Assert.Equal(2d / 3, report.Accuracy, 6);
        Assert.Equal(1, report.Confusion[(Level.Amber, Level.Red)]);
        Assert.Equal(2, report.RuleHits["t.hello"]);
        Assert.Equal(["t.unused"], report.UnusedRules);
        Assert.Single(report.Misses);
        Assert.Contains("accuracy: 66.67%", report.Format(), StringComparison.Ordinal);
    }

    [Fact]
    public void Replay_regression_gate_default_rules_meet_the_bar_in_constraints_md()
    {
        var bar = ConstraintsReader.ReadMinAccuracy(RepoPaths.Root);
        Assert.True(bar >= 0.80, "bar must never drop below 80%");

        var report = ReplayRunner.Run(CorpusIo.Read(RepoPaths.Corpus), RuleSetLoader.LoadDirectory(RepoPaths.DefaultRules));

        Assert.True(report.Accuracy >= bar, $"accuracy {report.Accuracy:P2} below bar {bar:P0}\n{report.Format(25)}");
    }

    [Fact]
    public void Every_red_in_the_corpus_carries_a_rule_id_and_human_readable_reason()
    {
        var corpus = CorpusIo.Read(RepoPaths.Corpus);
        var set = RuleSetLoader.LoadDirectory(RepoPaths.DefaultRules);
        var engine = new Scoring.RuleEngine(set);
        var contexts = corpus.Clients.ToDictionary(c => c.Id, c => c.ToContext());
        var reds = 0;
        foreach (var ce in corpus.Events)
        {
            var ev = ce.ToEvent();
            var cls = engine.Classify(ev, ev.ClientId is not null ? contexts[ev.ClientId] : null, ev.At.AddHours(ce.AgeHours));
            if (cls.Level != Level.Red)
            {
                continue;
            }

            reds++;
            Assert.NotEmpty(cls.Explanation.Hits);
            Assert.All(cls.Explanation.Hits, h =>
            {
                Assert.False(string.IsNullOrWhiteSpace(h.RuleId));
                Assert.False(string.IsNullOrWhiteSpace(h.Reason));
            });
            Assert.Contains(cls.Explanation.Hits, h => h.Points > 0);
        }

        Assert.True(reds > 100, "corpus should exercise red results");
        Assert.Equal(0, ReplayRunner.Run(corpus, set).RedWithoutReason);
    }

    [Fact]
    public void Corpus_incidents_collapse_into_fewer_threads_than_events()
    {
        var report = ReplayRunner.Run(CorpusIo.Read(RepoPaths.Corpus), RuleSetLoader.LoadDirectory(RepoPaths.DefaultRules));
        Assert.True(report.Threads < report.Total - 14, $"{report.Threads} threads for {report.Total} events");
    }

    [Fact]
    public void Constraints_reader_never_returns_below_the_floor()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cons-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "CONSTRAINTS.md"), "| Rules replay accuracy (from B03) | >= 50% |\n");
            Assert.Equal(0.80, ConstraintsReader.ReadMinAccuracy(dir));
            File.WriteAllText(Path.Combine(dir, "CONSTRAINTS.md"), "| Rules replay accuracy (from B03) | >= 90% |\n");
            Assert.Equal(0.90, ConstraintsReader.ReadMinAccuracy(dir), 6);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

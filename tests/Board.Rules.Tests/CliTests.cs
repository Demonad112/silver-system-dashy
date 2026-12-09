using Board.Cli;

namespace Board.Rules.Tests;

public class CliTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = CliRunner.Run(args, o, e, RepoPaths.Root);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void Replay_on_committed_corpus_passes_and_prints_report()
    {
        var (code, output, _) = Run("rules", "replay", "--corpus", "testdata/corpus");
        Assert.Equal(0, code);
        Assert.Contains("accuracy:", output, StringComparison.Ordinal);
        Assert.Contains("confusion", output, StringComparison.Ordinal);
        Assert.Contains("rule hits", output, StringComparison.Ordinal);
        Assert.Contains("rule_hash:", output, StringComparison.Ordinal);
        Assert.Contains("PASS", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Replay_fails_the_gate_with_a_rule_set_that_does_not_classify()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rules-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.yaml"), "rules:\n  - id: t.never\n    when: { subject_any: ['zzzz-never'] }\n    score: 1\n    reason: Never\n");
            var (code, output, _) = Run("rules", "replay", "--corpus", "testdata/corpus", "--rules", dir);
            Assert.Equal(1, code);
            Assert.Contains("FAIL", output, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData]
    [InlineData("rules")]
    [InlineData("rules", "replay")]
    [InlineData("rules", "replay", "--corpus")]
    [InlineData("rules", "replay", "--bogus", "x")]
    public void Bad_usage_exits_2(params string[] args)
    {
        var (code, _, err) = Run(args);
        Assert.Equal(2, code);
        Assert.Contains("usage", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_corpus_exits_2_with_a_message()
    {
        var (code, _, err) = Run("rules", "replay", "--corpus", "testdata/nope");
        Assert.Equal(2, code);
        Assert.Contains("error:", err, StringComparison.Ordinal);
    }
}

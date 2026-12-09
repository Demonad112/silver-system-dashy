using Board.Rules.Loading;

namespace Board.Rules.Tests;

public class RuleSetLoaderTests
{
    private const string Good = """
        rules:
          - id: a.one
            when: { sources: [mail], subject_any: ['hello'] }
            score: 10
            reason: Says hello
        """;

    [Fact]
    public void Parses_rules_and_default_thresholds()
    {
        var set = RuleSetLoader.Parse([("10.yaml", Good)]);
        Assert.Single(set.Rules);
        Assert.Equal(70, set.Thresholds.Red);
        Assert.Equal(64, set.RuleHash.Length);
    }

    public static TheoryData<string, string> BadFiles => new()
    {
        { "unknown field", "rules:\n  - id: x\n    when: { sources: [mail], subject_any: ['a'] }\n    score: 1\n    reason: r\n    extra: 1\n" },
        { "missing reason", "rules:\n  - id: x\n    when: { sources: [mail] }\n    score: 1\n" },
        { "missing score", "rules:\n  - id: x\n    when: { sources: [mail] }\n    reason: r\n" },
        { "empty when", "rules:\n  - id: x\n    when: {}\n    score: 1\n    reason: r\n" },
        { "bad regex", "rules:\n  - id: x\n    when: { subject_any: ['('] }\n    score: 1\n    reason: r\n" },
        { "lookaround unsupported", "rules:\n  - id: x\n    when: { subject_any: ['(?=a)a'] }\n    score: 1\n    reason: r\n" },
        { "unknown source", "rules:\n  - id: x\n    when: { sources: [fax] }\n    score: 1\n    reason: r\n" },
        { "duplicate id", "rules:\n  - id: x\n    when: { sources: [mail] }\n    score: 1\n    reason: r\n  - id: x\n    when: { sources: [mail] }\n    score: 1\n    reason: r\n" },
        { "bad thresholds", "thresholds: { red: 30, amber: 40, info: 10 }\n" },
        { "malformed yaml", "rules: [\n" },
    };

    [Theory]
    [MemberData(nameof(BadFiles))]
    public void Rejects_malformed_rule_files(string label, string yaml)
    {
        Assert.NotNull(label);
        Assert.Throws<RuleLoadException>(() => RuleSetLoader.Parse([("bad.yaml", yaml)]));
    }

    [Fact]
    public void Thresholds_may_only_be_defined_once()
    {
        var t = "thresholds: { red: 80, amber: 50, info: 10 }\n";
        Assert.Throws<RuleLoadException>(() => RuleSetLoader.Parse([("a.yaml", t), ("b.yaml", t)]));
    }

    [Fact]
    public void Hash_ignores_comments_whitespace_and_file_argument_order()
    {
        var reformatted = "# comment\nrules:\n  - id: a.one\n    reason:   Says hello\n    score: 10\n    when:\n      subject_any: ['hello']\n      sources: [mail]\n";
        var other = "rules:\n  - id: b.two\n    when: { sources: [datto] }\n    score: 5\n    reason: Datto\n";
        var h1 = RuleSetLoader.Parse([("10.yaml", Good), ("20.yaml", other)]).RuleHash;
        var h2 = RuleSetLoader.Parse([("20.yaml", other), ("10.yaml", reformatted)]).RuleHash;
        Assert.Equal(h1, h2);
    }

    [Theory]
    [InlineData("score: 10", "score: 11")]
    [InlineData("reason: Says hello", "reason: Says hi")]
    [InlineData("'hello'", "'hullo'")]
    public void Hash_changes_when_a_rule_changes(string from, string to)
    {
        var before = RuleSetLoader.Parse([("10.yaml", Good)]).RuleHash;
        var after = RuleSetLoader.Parse([("10.yaml", Good.Replace(from, to, StringComparison.Ordinal))]).RuleHash;
        Assert.NotEqual(before, after);
    }

    [Fact]
    public void Hash_changes_when_thresholds_change()
    {
        var a = RuleSetLoader.Parse([("10.yaml", Good)]).RuleHash;
        var b = RuleSetLoader.Parse([("00.yaml", "thresholds: { red: 80, amber: 50, info: 10 }\n"), ("10.yaml", Good)]).RuleHash;
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Default_rules_load_and_hash_is_stable_across_loads()
    {
        var a = RuleSetLoader.LoadDirectory(RepoPaths.DefaultRules);
        var b = RuleSetLoader.LoadDirectory(RepoPaths.DefaultRules);
        Assert.Equal(a.RuleHash, b.RuleHash);
        Assert.True(a.Rules.Count > 20);
        Assert.All(a.Rules, r => Assert.False(string.IsNullOrWhiteSpace(r.Reason)));
    }
}

using System.Globalization;
using Board.Rules.Loading;
using Board.Rules.Replay;

namespace Board.Cli;

/// <summary>Command dispatch kept separate from <c>Main</c> so tests can call it. Exit codes: 0 ok, 1 gate failed, 2 usage/error.</summary>
public static class CliRunner
{
    public const string Usage =
        "usage: board-cli rules replay --corpus <dir> [--rules <dir>]\n" +
        "  Replays the labeled corpus; exits 1 when accuracy is below the bar in CONSTRAINTS.md (never below 80%).\n";

    public static int Run(string[] args, TextWriter output, TextWriter error, string workingDirectory)
    {
        if (args.Length < 2 || args[0] != "rules" || args[1] != "replay")
        {
            error.Write(Usage);
            return 2;
        }

        string? corpus = null;
        string? rules = null;
        for (var i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--corpus" when i + 1 < args.Length:
                    corpus = args[++i];
                    break;
                case "--rules" when i + 1 < args.Length:
                    rules = args[++i];
                    break;
                default:
                    error.Write($"unknown or incomplete argument: {args[i]}\n{Usage}");
                    return 2;
            }
        }

        if (corpus is null)
        {
            error.Write($"--corpus is required\n{Usage}");
            return 2;
        }

        try
        {
            var rulesDir = rules ?? Path.Combine(workingDirectory, "rules", "default");
            var ruleSet = RuleSetLoader.LoadDirectory(Path.GetFullPath(rulesDir, workingDirectory));
            var data = CorpusIo.Read(Path.GetFullPath(corpus, workingDirectory));
            var report = ReplayRunner.Run(data, ruleSet);
            var bar = ConstraintsReader.ReadMinAccuracy(workingDirectory);
            output.Write(report.Format());
            output.Write(string.Create(CultureInfo.InvariantCulture, $"\nbar: >= {bar * 100:0.##}%  result: "));
            var pass = report.Accuracy >= bar && report.RedWithoutReason == 0;
            output.Write(pass ? "PASS\n" : "FAIL\n");
            return pass ? 0 : 1;
        }
        catch (Exception ex) when (ex is RuleLoadException or IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            error.Write($"error: {ex.Message}\n");
            return 2;
        }
    }
}

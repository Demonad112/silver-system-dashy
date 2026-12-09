using Board.Rules.Replay;

namespace CorpusGen;

public static class Program
{
    public static int Main(string[] args)
    {
        string? output = null;
        var seed = CorpusGenerator.DefaultSeed;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length)
            {
                output = args[++i];
            }
            else if (args[i] == "--seed" && i + 1 < args.Length && long.TryParse(args[i + 1], out var s))
            {
                seed = s;
                i++;
            }
            else
            {
                Console.Error.WriteLine("usage: CorpusGen --out <dir> [--seed <n>]");
                return 2;
            }
        }

        if (output is null)
        {
            Console.Error.WriteLine("usage: CorpusGen --out <dir> [--seed <n>]");
            return 2;
        }

        var corpus = CorpusGenerator.Generate(seed);
        CorpusIo.Write(output, corpus);
        Console.WriteLine($"wrote {corpus.Events.Count} synthetic events for {corpus.Manifest.Days} days to {output}");
        return 0;
    }
}

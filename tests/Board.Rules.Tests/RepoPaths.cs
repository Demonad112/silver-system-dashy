namespace Board.Rules.Tests;

internal static class RepoPaths
{
    public static string Root { get; } = FindRoot();

    public static string DefaultRules => Path.Combine(Root, "rules", "default");

    public static string Corpus => Path.Combine(Root, "testdata", "corpus");

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Board.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Board.sln not found above " + AppContext.BaseDirectory);
    }
}

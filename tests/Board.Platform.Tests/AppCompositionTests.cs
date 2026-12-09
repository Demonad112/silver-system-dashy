using Board.App;

namespace Board.Platform.Tests;

public sealed class AppCompositionTests
{
    [Fact]
    public async Task Check_flag_starts_the_whole_stack_on_loopback_and_exits_cleanly()
    {
        using var dir = new TempDir();
        var original = Console.Out;
        using var captured = new StringWriter();
        Console.SetOut(captured);
        try
        {
            var code = await Program.RunAsync(["--check", "--data-dir", dir.Path, "--config-dir", dir.File("config")], CancellationToken.None);
            Assert.Equal(0, code);
        }
        finally
        {
            Console.SetOut(original);
        }

        Assert.Contains("http://127.0.0.1:", captured.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(dir.File("audit.db")));
        Assert.True(File.Exists(dir.File("board.db")));
    }

    [Fact]
    public async Task Version_flag_still_works()
    {
        var code = await Program.RunAsync(["--version"], CancellationToken.None);
        Assert.Equal(0, code);
    }
}

using Board.Config;

namespace Board.Config.Tests;

public class ClientConfigLoaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "board-config-tests-" + Guid.NewGuid().ToString("N"));

    public ClientConfigLoaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Write(string name, string yaml) => File.WriteAllText(Path.Combine(_dir, name), yaml);

    [Fact]
    public async Task Loads_ValidFiles_SkipsTemplates()
    {
        Write("a.yaml", "id: aa\nname: A\n");
        Write("b.yaml", "id: bb\nname: B\n");
        Write("_example.yaml", "this: is not valid\n");
        Write("notes.txt", "ignored");

        var r = await ClientConfigLoader.LoadDirectoryAsync(_dir, CancellationToken.None);

        Assert.True(r.IsValid);
        Assert.Equal(["aa", "bb"], r.Configs.Select(c => c.Id));
        Assert.Equal(2, ClientConfigLoader.ToRecords(r.Configs).Count);
    }

    [Fact]
    public async Task InvalidFile_IsReportedWithFileName()
    {
        Write("good.yaml", "id: aa\nname: A\n");
        Write("bad.yaml", "id: BAD\nname: B\n");

        var r = await ClientConfigLoader.LoadDirectoryAsync(_dir, CancellationToken.None);

        Assert.False(r.IsValid);
        Assert.Contains(r.Issues, i => i.File == "bad.yaml" && i.Issue.Path == "id");
    }

    [Fact]
    public async Task DuplicateIds_AreReported()
    {
        Write("a.yaml", "id: same\nname: A\n");
        Write("b.yaml", "id: same\nname: B\n");

        var r = await ClientConfigLoader.LoadDirectoryAsync(_dir, CancellationToken.None);

        Assert.Contains(r.Issues, i => i.Issue.Message.Contains("Duplicate", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MissingDirectory_YieldsEmptyValidResult()
    {
        var r = await ClientConfigLoader.LoadDirectoryAsync(Path.Combine(_dir, "nope"), CancellationToken.None);

        Assert.True(r.IsValid);
        Assert.Empty(r.Configs);
    }

    [Fact]
    public void CommittedExample_IsValid()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Board.sln")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        var r = ClientConfigValidator.Validate(File.ReadAllText(Path.Combine(dir, "config", "clients", "_example.yaml")));

        Assert.True(r.IsValid, string.Join("; ", r.Issues.Select(i => $"{i.Path}: {i.Message}")));
    }
}

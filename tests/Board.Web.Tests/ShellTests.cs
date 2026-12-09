using System.Net;
using Board.DemoData;
using Board.Shell;

namespace Board.Web.Tests;

public class ShellTests
{
    [Fact]
    public void Parses_options()
    {
        var o = ShellOptions.Parse(["--demo-data", "--browser", "--port", "5077", "--rules", "r"]);

        Assert.Equal(new ShellOptions(true, true, false, 5077, "r"), o);
        Assert.Equal(new ShellOptions(false, false, true, 0, null), ShellOptions.Parse(["--no-open"]));
    }

    [Theory]
    [InlineData("--port")]
    [InlineData("--port", "abc")]
    [InlineData("--port", "70000")]
    [InlineData("--rules")]
    [InlineData("--listen-any")]
    public void Rejects_bad_options(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => ShellOptions.Parse(args));
    }

    [Fact]
    public async Task Without_demo_data_exits_2_and_explains()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var code = await ShellHost.RunAsync([], stdout, stderr, CancellationToken.None);

        Assert.Equal(2, code);
        Assert.Contains("--demo-data", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Kestrel_binds_loopback_only()
    {
        var audit = new RecordingAudit();
        await using var app = ShellHost.Build(
            new ShellOptions(true, true, true, 0, null),
            audit,
            new StaticSource(TestData.Build()),
            new DemoExposureBudget());
        await app.StartAsync();

        var addresses = ShellHost.Addresses(app);

        Assert.NotEmpty(addresses);
        Assert.All(addresses, a => Assert.True(IPAddress.IsLoopback(IPAddress.Parse(a.Host)), a.ToString()));

        using var http = new HttpClient { BaseAddress = addresses[0] };
        var res = await http.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await app.StopAsync();
    }
}

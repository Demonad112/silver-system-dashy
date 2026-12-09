using System.Diagnostics;
using Board.DemoData;
using Xunit.Abstractions;

namespace Board.Web.Tests;

/// <summary>Morning screen budget (SPEC s8): under 2 s with 75 clients and 30 days of pointers.</summary>
public class PerfTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Perf")]
    public async Task Morning_screen_renders_under_two_seconds_with_75_clients_and_30_days()
    {
        var audit = new RecordingAudit();
        var load = Stopwatch.StartNew();
        var data = await new DemoBoardDataSource(RulesLocator.Find(null), audit).LoadAsync(TestData.AsOf, CancellationToken.None);
        load.Stop();
        Assert.Equal(75, data.Clients.Count);
        Assert.True(data.Events.Count >= 12_000, $"only {data.Events.Count} events");

        await using var h = await WebHarness.StartAsync(new StaticSource(data));
        var first = Stopwatch.StartNew();
        var res = await h.Client.GetAsync("/");
        var html = await res.Content.ReadAsStringAsync();
        first.Stop();

        var warm = Stopwatch.StartNew();
        await h.Client.GetStringAsync("/");
        warm.Stop();

        output.WriteLine($"events={data.Events.Count} threads={data.Threads.Count} load+classify={load.ElapsedMilliseconds} ms first render={first.ElapsedMilliseconds} ms warm={warm.ElapsedMilliseconds} ms bytes={html.Length}");
        Assert.True(res.IsSuccessStatusCode);
        Assert.Contains("Needs me today", html, StringComparison.Ordinal);
        Assert.True(first.Elapsed < TimeSpan.FromSeconds(2), $"first render took {first.ElapsedMilliseconds} ms");
        Assert.True(warm.Elapsed < TimeSpan.FromSeconds(2), $"warm render took {warm.ElapsedMilliseconds} ms");
    }
}

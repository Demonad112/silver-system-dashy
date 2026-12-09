using Board.Platform.Collectors;
using Board.Platform.Egress;
using Board.Platform.Exposure;
using Board.Platform.Startup;

namespace Board.Platform.Tests;

public sealed class StartupAndExposureTests
{
    [Theory]
    [InlineData(BitLockerStatus.Protected, CheckSeverity.Ok)]
    [InlineData(BitLockerStatus.Unprotected, CheckSeverity.Warning)]
    [InlineData(BitLockerStatus.Unknown, CheckSeverity.Warning)]
    public async Task BitLocker_check_warns_and_audits_but_never_throws(BitLockerStatus status, CheckSeverity expected)
    {
        using var env = await Env.CreateAsync();
        var dir = Path.Combine(Path.GetTempPath(), "x");
        var checks = new StartupChecks([new BitLockerCheck(new FakeProbe(status), dir)], env.Audit);

        var results = await checks.RunAsync(CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal(expected, result.Severity);
        Assert.Equal(results, checks.Results);
        var entry = Assert.Single(await env.AuditEntriesAsync());
        Assert.Equal("startup.check", entry.Action);
        Assert.Equal("bitlocker", entry.Subject);
        Assert.Equal($"severity={expected}", entry.Detail);
    }

    [Fact]
    public async Task Wmi_probe_never_throws_on_this_machine()
    {
        var status = await new WmiBitLockerProbe().GetStatusAsync(Path.GetPathRoot(Path.GetTempPath())!, CancellationToken.None);
        Assert.True(Enum.IsDefined(status));
    }

    [Fact]
    public void Exposure_budget_with_default_policy_shows_no_egress()
    {
        var budget = new ExposureBudget(NetworkPolicy.Default(), () => ["127.0.0.1:5000"], () => []);
        var report = budget.Snapshot();
        Assert.Equal(0, report.EgressCount);
        var path = Assert.Single(report.Paths);
        Assert.Equal(ExposedPath.ListenerKind, path.Kind);
    }

    [Fact]
    public void Exposure_budget_lists_only_enabled_destinations_listeners_and_collectors()
    {
        var policy = NetworkPolicy.Parse("version: 1\ndestinations:\n  a:\n    purpose: Alpha\n    enabled: true\n    hosts: [a.example.com]\n  b:\n    purpose: Beta\n    hosts: [b.example.com]");
        var report = new ExposureBudget(policy, () => ["127.0.0.1:1"], () => ["mail"]).Snapshot();
        Assert.Equal(1, report.EgressCount);
        Assert.Equal(["egress:a", "listener:127.0.0.1:1", "collector:mail"], report.Paths.Select(p => $"{p.Kind}:{p.Name}"));
        Assert.Contains("a.example.com", report.Paths[0].Detail, StringComparison.Ordinal);
    }

    private sealed class FakeProbe(BitLockerStatus status) : IBitLockerProbe
    {
        public Task<BitLockerStatus> GetStatusAsync(string driveRoot, CancellationToken ct) => Task.FromResult(status);
    }
}

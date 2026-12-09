using Board.Collectors.Mail.Eml;
using Board.Collectors.Mail.Graph;
using Board.Platform.Collectors;
using Board.Platform.Egress;
using Board.Platform.Startup;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Collectors.Mail.Tests;

public sealed class CompositionTests
{
    private static ServiceProvider Build(MailSettingsLoad load)
    {
        var services = new ServiceCollection();
        services.AddSingleton<Board.Platform.Secrets.ISecretStore>(Fixtures.Secrets());
        services.AddBoardMail(load, Fixtures.Clients());
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Off_registers_no_collector_and_reports_ok()
    {
        using var sp = Build(new MailSettingsLoad(MailSettings.Off, "mail.yaml", [], FileFound: false));
        Assert.Empty(sp.GetServices<CollectorRegistration>());
        Assert.Null(sp.GetService<IBodyFetcher>());
        var check = await Assert.Single(sp.GetServices<IStartupCheck>()).RunAsync(CancellationToken.None);
        Assert.Equal(CheckSeverity.Ok, check.Severity);
    }

    [Fact]
    public async Task Invalid_config_registers_nothing_and_warns()
    {
        using var sp = Build(MailSettings.Parse("version: 1\nmode: graph\n", "/cfg"));
        Assert.Empty(sp.GetServices<CollectorRegistration>());
        var check = await Assert.Single(sp.GetServices<IStartupCheck>()).RunAsync(CancellationToken.None);
        Assert.Equal(CheckSeverity.Warning, check.Severity);
        Assert.Contains("doctor mail", check.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Eml_mode_registers_the_eml_collector_and_an_audited_body_fetcher()
    {
        var load = MailSettings.Load(Repo.Mail("config"));
        using var dir = new TempDir();
        var services = new ServiceCollection();
        services.AddSingleton(await Board.Store.BoardStore.OpenAsync(Path.Combine(dir.Path, "board.db"), new Board.Core.Security.StaticKeyProvider(new byte[32]), CancellationToken.None));
        services.AddSingleton<Board.Platform.Secrets.ISecretStore>(Fixtures.Secrets());
        services.AddSingleton<Board.Audit.IAuditLog>(new RecordingAudit());
        services.AddBoardMail(load, Fixtures.Clients());
        await using var sp = services.BuildServiceProvider();
        var reg = Assert.Single(sp.GetServices<CollectorRegistration>());
        Assert.IsType<EmlFolderCollector>(reg.Collector);
        Assert.Equal(TimeSpan.FromMinutes(5), reg.Interval);
        Assert.IsType<AuditedBodyFetcher>(sp.GetRequiredService<IBodyFetcher>());
    }

    [Fact]
    public async Task Graph_mode_goes_through_the_egress_guard_and_fails_closed_while_the_destination_is_disabled()
    {
        var load = MailSettings.Parse("version: 1\nmode: graph\ngraph:\n  tenant_id: contoso.onmicrosoft.com\n  client_id: 00000000-0000-0000-0000-000000000002\n  mailbox: c@msp.example\n", "/cfg");
        var audit = new RecordingAudit();
        using var dir = new TempDir();
        var services = new ServiceCollection();
        services.AddSingleton<Board.Platform.Secrets.ISecretStore>(Fixtures.Secrets());
        services.AddSingleton<Board.Audit.IAuditLog>(audit);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(NetworkPolicy.Default());
        services.AddSingleton<EgressGuard>();
        services.AddSingleton<EgressClientFactory>();
        services.AddSingleton(await Board.Store.BoardStore.OpenAsync(Path.Combine(dir.Path, "board.db"), new Board.Core.Security.StaticKeyProvider(new byte[32]), CancellationToken.None));
        services.AddBoardMail(load, Fixtures.Clients());
        await using var sp = services.BuildServiceProvider();

        var reg = Assert.Single(sp.GetServices<CollectorRegistration>());
        Assert.Equal(GraphMailCollector.CollectorName, reg.Collector.Name);
        await Assert.ThrowsAsync<EgressDeniedException>(() => reg.Collector.CollectAsync(new CollectorContext([], DateTimeOffset.UtcNow), CancellationToken.None));
        Assert.Contains(audit.Records, r => r.Action == "egress.denied" && r.Subject == "login.microsoftonline.com");
    }
}

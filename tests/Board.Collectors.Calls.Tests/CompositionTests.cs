using Board.Platform.Collectors;
using Board.Platform.Secrets;
using Board.Platform.Startup;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Collectors.Calls.Tests;

public class CompositionTests
{
    private static ServiceProvider Build(string yaml) => new ServiceCollection()
        .AddSingleton<ISecretStore>(new InMemorySecretStore())
        .AddBoardCalls(CallsSettings.Parse(yaml, "/cfg"), Fixtures.Clients)
        .BuildServiceProvider();

    [Fact]
    public async Task Folder_mode_registers_the_importer_and_off_does_not()
    {
        using var dir = new TempDir();
        var store = await Fixtures.StoreAsync(dir);
        using var on = new ServiceCollection()
            .AddSingleton<ISecretStore>(new InMemorySecretStore())
            .AddSingleton(store)
            .AddBoardCalls(CallsSettings.Parse("version: 1\nmode: folder\nfolder: /tmp/board-calls-x\n", "/cfg"), Fixtures.Clients)
            .BuildServiceProvider();
        using var off = Build("version: 1\n");

        var reg = Assert.Single(on.GetServices<CollectorRegistration>());
        Assert.Equal(CallFolderCollector.CollectorName, reg.Collector.Name);
        Assert.False(reg.Collector.RequiresApi);
        Assert.Empty(off.GetServices<CollectorRegistration>());
        Assert.NotNull(off.GetRequiredService<CallEventFactory>());
    }

    [Fact]
    public async Task Startup_check_warns_on_invalid_config_and_shared_numbers()
    {
        using var bad = Build("version: 9\n");
        var badResult = await bad.GetServices<IStartupCheck>().Single().RunAsync(CancellationToken.None);
        Assert.Equal(CheckSeverity.Warning, badResult.Severity);

        using var shared = new ServiceCollection()
            .AddSingleton<ISecretStore>(new InMemorySecretStore())
            .AddBoardCalls(CallsSettings.Parse("version: 1\n", "/cfg"), [Fixtures.Clients[0], Fixtures.Clients[1] with { Phones = ["4035550100"] }])
            .BuildServiceProvider();
        var sharedResult = await shared.GetServices<IStartupCheck>().Single().RunAsync(CancellationToken.None);
        Assert.Equal(CheckSeverity.Warning, sharedResult.Severity);
        Assert.Contains("more than one client", sharedResult.Message, StringComparison.Ordinal);
    }
}

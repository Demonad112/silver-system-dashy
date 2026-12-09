using Board.Audit;
using Board.Platform.Collectors;
using Board.Platform.Egress;
using Board.Platform.Exposure;
using Board.Platform.Secrets;
using Board.Platform.Startup;
using Board.Rules.Scoring;
using Board.Store;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Platform.Hosting;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the platform services. Collector modules (B05+) add <see cref="CollectorRegistration"/> singletons
    /// and <see cref="IClearableCache"/> implementations; this method needs no changes when they do.
    /// </summary>
    public static IServiceCollection AddBoardPlatform(this IServiceCollection services, BoardRuntime runtime, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        services.AddSingleton(runtime);
        services.AddSingleton(clock ?? TimeProvider.System);
        services.AddSingleton<IAuditLog>(runtime.Audit);
        services.AddSingleton(runtime.Store);
        services.AddSingleton(runtime.Policy);
        services.AddSingleton(runtime.Secrets);
        services.AddSingleton<ListenerRegistry>();
        services.AddSingleton<IClassificationObserver, AuditClassificationObserver>();
        services.AddSingleton<EgressGuard>();
        services.AddSingleton<EgressClientFactory>();
        services.AddSingleton<IEventSink>(sp => new StoreEventSink(sp.GetRequiredService<BoardStore>().Events));
        services.AddSingleton<IBitLockerProbe, WmiBitLockerProbe>();
        services.AddSingleton<IStartupCheck>(sp => new BitLockerCheck(sp.GetRequiredService<IBitLockerProbe>(), runtime.Paths.DataDirectory));
        services.AddSingleton<StartupChecks>();
        services.AddSingleton<SessionLock>();
        services.AddSingleton(sp => new ExposureBudget(
            sp.GetRequiredService<NetworkPolicy>(),
            sp.GetRequiredService<ListenerRegistry>().Snapshot,
            sp.GetRequiredService<CollectorHost>().EnabledNames));
        services.AddSingleton(sp => new CollectorHost(
            sp.GetServices<CollectorRegistration>(),
            sp.GetRequiredService<BoardStore>().Clients.ListAsync,
            sp.GetRequiredService<IEventSink>(),
            sp.GetRequiredService<IAuditLog>(),
            sp.GetRequiredService<TimeProvider>()));
        return services;
    }
}

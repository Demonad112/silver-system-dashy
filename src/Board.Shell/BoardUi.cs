using System.Diagnostics;
using Board.Audit;
using Board.Collectors.Mail;
using Board.DemoData;
using Board.Platform.Collectors;
using Board.Platform.Exposure;
using Board.Platform.Hosting;
using Board.Rules.Scoring;
using Board.Store;
using Board.Web;
using Board.Web.Model;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Shell;

/// <summary>Wires the board UI into B04's platform: data source, lock, exposure panel, routes on <see cref="LocalHost"/>.</summary>
public static class BoardUi
{
    public const string LiveLabel = "Live data: no collectors yet";

    /// <summary>Registers the UI. Resolves the rules directory now so a bad path fails at startup.</summary>
    public static IServiceCollection AddBoardUi(this IServiceCollection services, ShellOptions options, BoardRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(runtime);
        services.AddBoardWeb(o => o.UnlockPath = LocalHost.UnlockPath);
        services.AddSingleton<IBoardLock, SessionLockAdapter>();
        services.AddSingleton<IClearableCache, BoardCacheClearer>();
        services.AddSingleton<IExposureBudgetSource, PlatformExposureSource>();
        if (options.DemoData)
        {
            var rules = RulesLocator.Find(options.RulesDirectory);
            services.AddSingleton<IBoardDataSource>(sp => new DemoBoardDataSource(rules, sp.GetRequiredService<IAuditLog>()));
            services.AddSingleton<IUnmatchedMailSource>(sp => new DemoUnmatchedMailSource(sp.GetRequiredService<TimeProvider>()));
        }
        else
        {
            // B06d: snoozes and notes persist in the encrypted store (demo mode keeps them in memory, D121).
            services.AddPersistedBoardState(runtime.Store);
            services.AddSingleton<IUnmatchedMailSource>(new StoreUnmatchedMailSource(runtime.Store));

            // B07: quick-logged calls and their draft time entries go to the encrypted store (demo keeps them in memory).
            services.AddSingleton<ICallLog>(sp => new StoreCallLog(
                runtime.Store,
                sp.GetRequiredService<Board.Collectors.Calls.CallEventFactory>(),
                sp.GetRequiredService<Board.Collectors.Calls.CallsSettings>(),
                sp.GetRequiredService<TimeProvider>()));

            // B05 wire-up: real events from the store, and every ingest refreshes the board.
            var rules = RulesLocator.Find(options.RulesDirectory);
            services.AddSingleton<IBoardDataSource>(sp => new StoreBoardDataSource(
                runtime.Store,
                runtime.ClientConfig.Configs,
                rules,
                sp.GetRequiredService<IClassificationObserver>(),
                sp.GetService<SenderHasher>()));
            services.AddSingleton<IEventSink>(sp => new InvalidatingEventSink(
                new StoreEventSink(runtime.Store.Events),
                sp.GetRequiredService<BoardDataCache>()));
        }

        return services;
    }

    /// <summary>
    /// Starts B04's loopback host with the UI routes mapped and the lock page served while locked, and
    /// records its listener in the exposure budget.
    /// </summary>
    public static async Task<LocalHost> StartAsync(IServiceProvider provider, ShellOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(options);
        var host = await LocalHost.StartAsync(
            new LocalHostOptions
            {
                Port = options.Port,
                LockedHandler = ctx => BoardWebEndpoints.HandleLockedAsync(ctx, LocalHost.UnlockPath),
            },
            provider.GetRequiredService<SessionLock>(),
            provider.GetRequiredService<IAuditLog>(),
            app =>
            {
                app.UseBoardWebSecurity();
                app.MapBoardWeb(provider);
            },
            ct).ConfigureAwait(false);
        provider.GetRequiredService<ListenerRegistry>().Add(host.Listeners[0]);
        return host;
    }

    /// <summary>Opens the launch URL in the default browser; prints it when that fails.</summary>
    public static void OpenBrowser(Uri url, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(stderr);
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(url.ToString()) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            stderr.WriteLine($"Could not open a browser ({ex.Message}). Open the URL above yourself.");
        }
    }

    private sealed class SessionLockAdapter(SessionLock sessionLock) : IBoardLock
    {
        public bool IsLocked => sessionLock.IsLocked;

        public void Lock() => sessionLock.Lock();

        public void Unlock() => sessionLock.Unlock();
    }

    private sealed class BoardCacheClearer(BoardDataCache cache) : IClearableCache
    {
        public void Clear() => cache.Clear();
    }
}

/// <summary>Exposure panel from B04's <see cref="ExposureBudget"/>: every enabled path, plus an explicit "none" line.</summary>
public sealed class PlatformExposureSource(ExposureBudget budget) : IExposureBudgetSource
{
    public IReadOnlyList<ExposurePath> Current()
    {
        var report = budget.Snapshot();
        var paths = report.Paths
            .Select(p => new ExposurePath(
                p.Kind switch
                {
                    ExposedPath.EgressKind => $"Outbound: {p.Name}",
                    ExposedPath.ListenerKind => $"Listener {p.Name}",
                    _ => $"Collector: {p.Name}",
                },
                true,
                p.Detail))
            .ToList();
        if (report.EgressCount == 0)
        {
            paths.Insert(0, new ExposurePath("Outbound network", false, "No destination enabled in config/network.yaml"));
        }

        return paths;
    }
}

/// <summary>Until collectors are wired (B05): the configured clients with no events.</summary>
public sealed class ConfiguredClientsSource(BoardStore store) : IBoardDataSource
{
    public async Task<BoardData> LoadAsync(DateTimeOffset asOf, CancellationToken ct)
    {
        var clients = await store.Clients.ListAsync(ct).ConfigureAwait(false);
        return new BoardData(
            clients.Select(c => new BoardClient(c.Id, c.Name, c.Vip)).ToList(),
            [],
            [],
            string.Empty,
            asOf,
            BoardUi.LiveLabel);
    }
}

using Board.Platform.Hosting;
using Board.Platform.Secrets;
using Board.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Board.E2E.Tests;

/// <summary>
/// The real app composition (B04 runtime + LocalHost + B06 UI with demo data) on a throwaway data
/// folder, plus one headless Chromium. Set <c>BOARD_E2E_CHROMIUM</c> to use a preinstalled browser;
/// otherwise Playwright's own install is used (CI runs <c>playwright.ps1 install chromium</c>).
/// </summary>
public sealed class BoardFixture : IAsyncLifetime
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "board-e2e-" + Guid.NewGuid().ToString("N"));
    private BoardRuntime? runtime;
    private ServiceProvider? provider;
    private IPlaywright? playwright;

    public LocalHost Host { get; private set; } = null!;

    public IBrowser Browser { get; private set; } = null!;

    public SessionLock SessionLock => provider!.GetRequiredService<SessionLock>();

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(dir);
        runtime = await BoardRuntime.OpenAsync(new BoardPaths(dir, Path.Combine(dir, "config")), new InMemorySecretStore(), TimeProvider.System, CancellationToken.None);
        var services = new ServiceCollection();
        services.AddBoardPlatform(runtime);
        var options = new ShellOptions(true, false, true, 0, null);
        services.AddBoardUi(options, runtime);
        provider = services.BuildServiceProvider();
        Host = await BoardUi.StartAsync(provider, options, CancellationToken.None);

        playwright = await Playwright.CreateAsync();
        var exe = Environment.GetEnvironmentVariable("BOARD_E2E_CHROMIUM");
        Browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            ExecutablePath = string.IsNullOrWhiteSpace(exe) ? null : exe,
        });
    }

    /// <summary>A fresh context signed in through the launch URL, with every request recorded.</summary>
    public async Task<(IBrowserContext Context, IPage Page, List<string> Requests, List<string> CspErrors)> OpenAsync(bool reducedMotion = false)
    {
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
            ReducedMotion = reducedMotion ? ReducedMotion.Reduce : ReducedMotion.NoPreference,
        });
        var requests = new List<string>();
        var csp = new List<string>();
        context.Request += (_, r) =>
        {
            lock (requests)
            {
                requests.Add(r.Url);
            }
        };
        var page = await context.NewPageAsync();
        page.Console += (_, m) =>
        {
            if (m.Text.Contains("Content Security Policy", StringComparison.OrdinalIgnoreCase))
            {
                lock (csp)
                {
                    csp.Add(m.Text);
                }
            }
        };
        await page.GotoAsync(Host.IssueLaunchUri().ToString());
        return (context, page, requests, csp);
    }

    public async Task DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.CloseAsync();
        }

        playwright?.Dispose();
        if (Host is not null)
        {
            await Host.DisposeAsync();
        }

        if (provider is not null)
        {
            await provider.DisposeAsync();
        }

        runtime?.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // Temp folder; encrypted with throwaway in-memory keys.
        }
    }
}

[CollectionDefinition(Name)]
public sealed class BoardCollection : ICollectionFixture<BoardFixture>
{
    public const string Name = "board";
}

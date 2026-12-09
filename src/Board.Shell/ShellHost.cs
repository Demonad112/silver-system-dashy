using System.Diagnostics;
using System.Net;
using Board.Audit;
using Board.DemoData;
using Board.Web;
using Board.Web.Model;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Board.Shell;

/// <summary>
/// Hosts the board UI on 127.0.0.1 only. B04's composition root takes over host construction
/// (session token, collectors); this class keeps the UI runnable with demo data until then.
/// </summary>
public static class ShellHost
{
    /// <summary>Builds the web app. <paramref name="configure"/> lets tests swap the server (TestServer).</summary>
    public static WebApplication Build(
        ShellOptions options,
        IAuditLog audit,
        IBoardDataSource source,
        IExposureBudgetSource exposure,
        Action<WebApplicationBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ApplicationName = typeof(ShellHost).Assembly.GetName().Name });
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, options.Port));
        builder.Services.AddSingleton(audit);
        builder.Services.AddSingleton(source);
        builder.Services.AddSingleton(exposure);
        builder.Services.AddBoardWeb();
        configure?.Invoke(builder);

        var app = builder.Build();
        app.UseBoardWebSecurity();
        app.MapBoardWeb();
        return app;
    }

    /// <summary>The addresses the server is actually listening on (after start).</summary>
    public static IReadOnlyList<Uri> Addresses(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var feature = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        return feature?.Addresses.Select(a => new Uri(a)).ToList() ?? [];
    }

    public static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        ShellOptions options;
        try
        {
            options = ShellOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            await stderr.WriteLineAsync(ShellOptions.Usage).ConfigureAwait(false);
            return 2;
        }

        if (!options.DemoData)
        {
            await stderr.WriteLineAsync("No live data source yet: collectors arrive in B05. Run with --demo-data.").ConfigureAwait(false);
            await stderr.WriteLineAsync(ShellOptions.Usage).ConfigureAwait(false);
            return 2;
        }

        string rules;
        try
        {
            rules = RulesLocator.Find(options.RulesDirectory);
        }
        catch (DirectoryNotFoundException ex)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
        }

        await using var demoAudit = await DemoAudit.OpenAsync(ct).ConfigureAwait(false);
        var status = await demoAudit.Log.VerifyAsync(ct).ConfigureAwait(false);
        await using var app = Build(options, demoAudit.Log, new DemoBoardDataSource(rules, demoAudit.Log), new DemoExposureBudget());
        await app.StartAsync(ct).ConfigureAwait(false);

        var url = Addresses(app).First();
        await stdout.WriteLineAsync($"Board (demo data) at {url}  audit: {(status.IsOk ? "verified" : "FAILED")}").ConfigureAwait(false);
        if (!options.Browser && !options.NoOpen)
        {
            await stdout.WriteLineAsync("The WebView2 window arrives in B06b; opening the default browser instead.").ConfigureAwait(false);
        }

        if (!options.NoOpen)
        {
            OpenBrowser(url, stderr);
        }

        await stdout.WriteLineAsync("Press Ctrl+C to stop.").ConfigureAwait(false);
        await app.WaitForShutdownAsync(ct).ConfigureAwait(false);
        return 0;
    }

    private static void OpenBrowser(Uri url, TextWriter stderr)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(url.ToString()) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            stderr.WriteLine($"Could not open a browser ({ex.Message}). Open {url} yourself.");
        }
    }
}

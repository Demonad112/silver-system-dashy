using System.Reflection;
using Board.Audit;
using Board.Collectors.Calls;
using Board.Collectors.Mail;
using Board.Core;
using Board.Platform.Collectors;
using Board.Platform.Hosting;
using Board.Platform.Secrets;
using Board.Platform.Startup;
using Board.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace Board.App;

public static class Program
{
    public static int Main(string[] args) => RunAsync(args, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// Composition root. Flags: <c>--version</c>, <c>--check</c> (start, report, stop: smoke test), UI flags from
    /// <see cref="ShellOptions"/> (<c>--demo-data</c>, <c>--browser</c>, <c>--no-open</c>, <c>--port</c>, <c>--rules</c>),
    /// <c>--data-dir &lt;p&gt;</c>, <c>--config-dir &lt;p&gt;</c>. Later batches add their own flags and one DI line each.
    /// </summary>
    public static async Task<int> RunAsync(string[] args, CancellationToken external)
    {
        if (args.Contains("--version"))
        {
            Console.WriteLine($"board {GetVersion()}");
            return 0;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(external);
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            return await HostAsync(args, cts.Token).ConfigureAwait(false);
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    public static string GetVersion()
    {
        var attr = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        var version = attr?.InformationalVersion ?? "0.0.0";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 ? version[..plus] : version;
    }

    private static async Task<int> HostAsync(string[] args, CancellationToken ct)
    {
        ShellOptions ui;
        try
        {
            ui = ShellOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            await Console.Error.WriteLineAsync(ShellOptions.Usage).ConfigureAwait(false);
            return 2;
        }

        var dataDir = ArgValue(args, "--data-dir") ?? BoardPaths.DefaultDataDirectory();
        var paths = new BoardPaths(dataDir, ArgValue(args, "--config-dir") ?? BoardPaths.DefaultConfigDirectory(dataDir));
        ISecretStore secrets = OperatingSystem.IsWindows() ? new CredentialManagerSecretStore() : new InMemorySecretStore();
        if (!OperatingSystem.IsWindows())
        {
            await Console.Error.WriteLineAsync("dev mode: secrets are in memory only (data dir is throwaway). Windows uses Credential Manager.").ConfigureAwait(false);
        }

        using var runtime = await BoardRuntime.OpenAsync(paths, secrets, TimeProvider.System, ct).ConfigureAwait(false);
        var services = new ServiceCollection();
        services.AddBoardPlatform(runtime);
        services.AddBoardCalls(runtime);
        services.AddBoardMail(runtime);
        try
        {
            services.AddBoardUi(ui, runtime);
        }
        catch (DirectoryNotFoundException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
        }

        await using var provider = services.BuildServiceProvider();

        foreach (var issue in runtime.ClientConfig.Issues)
        {
            await Console.Error.WriteLineAsync($"config: {issue.File}: {issue.Issue.Message}").ConfigureAwait(false);
        }

        foreach (var result in await provider.GetRequiredService<StartupChecks>().RunAsync(ct).ConfigureAwait(false))
        {
            if (result.Severity != CheckSeverity.Ok)
            {
                await Console.Error.WriteLineAsync($"warning: {result.Message}").ConfigureAwait(false);
            }
        }

        await using var host = await BoardUi.StartAsync(provider, ui, ct).ConfigureAwait(false);
        Console.WriteLine($"{BoardInfo.ProductName} listening on {host.BaseUri}");

        if (args.Contains("--check"))
        {
            return 0;
        }

        if (!ui.NoOpen)
        {
            var opened = AppWindow.Open(host.IssueLaunchUri(), ui, paths.DataDirectory, Console.Error);
            Console.WriteLine($"Opened in the {opened}.");
        }

        // Single-use: lets the owner reopen the board once after closing the window, without the session token in any URL.
        Console.WriteLine($"Reopen link (works once): {host.IssueLaunchUri()}");

        // B07: the global hotkey opens the quick-log form in a new board window (fresh single-use launch code per press).
        using var hotkey = GlobalHotkey.Start(
            ui.NoOpen ? null : provider.GetRequiredService<CallsSettings>().Hotkey,
            () => AppWindow.Open(host.IssueLaunchUri("/calls/new"), ui, paths.DataDirectory, Console.Error),
            Console.Error);

        try
        {
            await provider.GetRequiredService<CollectorHost>().RunAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // normal shutdown
        }

        return 0;
    }

    private static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

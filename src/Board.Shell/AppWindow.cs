using System.Diagnostics;
using System.Net;

namespace Board.Shell;

/// <summary>
/// Opens the board in its own window: Microsoft Edge in app mode (chromeless, same engine as the
/// WebView2 runtime) with a dedicated profile under the data folder. Falls back to the default
/// browser when Edge is missing or <c>--browser</c> is given.
/// </summary>
public static class AppWindow
{
    /// <summary>
    /// Edge arguments for a single-purpose window: app mode, own profile, no first-run, sync,
    /// background networking, component updates or extensions.
    /// </summary>
    public static IReadOnlyList<string> EdgeArguments(Uri url, string profileDirectory)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileDirectory);
        if (url.Scheme != Uri.UriSchemeHttp || !IPAddress.TryParse(url.Host, out var ip) || !IPAddress.IsLoopback(ip))
        {
            throw new ArgumentException("The board window only opens http://127.0.0.1 URLs.", nameof(url));
        }

        return
        [
            $"--app={url.AbsoluteUri}",
            $"--user-data-dir={profileDirectory}",
            "--no-first-run",
            "--no-default-browser-check",
            "--disable-sync",
            "--disable-extensions",
            "--disable-background-networking",
            "--disable-component-update",
            "--disable-features=msEdgeSidebarV2,msShoppingTrigger,msUndersideButton,Translate",
        ];
    }

    /// <summary>Standard Edge install locations on Windows; null elsewhere or when not installed.</summary>
    public static string? FindEdge(Func<string, bool>? exists = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        exists ??= File.Exists;
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        };
        return roots
            .Where(r => !string.IsNullOrEmpty(r))
            .Select(r => Path.Combine(r, "Microsoft", "Edge", "Application", "msedge.exe"))
            .FirstOrDefault(exists);
    }

    /// <summary>Opens the window (or the default browser). Returns what was opened, for the console.</summary>
    public static string Open(Uri url, ShellOptions options, string dataDirectory, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(stderr);
        var edge = options.Browser ? null : FindEdge();
        if (edge is null)
        {
            BoardUi.OpenBrowser(url, stderr);
            return "default browser";
        }

        var profile = Path.Combine(dataDirectory, "window");
        Directory.CreateDirectory(profile);
        var start = new ProcessStartInfo(edge) { UseShellExecute = false };
        foreach (var arg in EdgeArguments(url, profile))
        {
            start.ArgumentList.Add(arg);
        }

        try
        {
            using var _ = Process.Start(start);
            return "board window";
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            stderr.WriteLine($"Could not open the board window ({ex.Message}); using the default browser.");
            BoardUi.OpenBrowser(url, stderr);
            return "default browser";
        }
    }
}

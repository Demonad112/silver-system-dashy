using System.Globalization;

namespace Board.Shell;

/// <summary>UI flags. Other flags (B04's <c>--data-dir</c>, <c>--check</c>, ...) are left to their owners.</summary>
public sealed record ShellOptions(bool DemoData, bool Browser, bool NoOpen, int Port, string? RulesDirectory)
{
    public const string Usage =
        "UI options: [--demo-data] [--browser] [--no-open] [--port N] [--rules DIR]\n" +
        "  --demo-data  serve synthetic data (75 clients, 30 days)\n" +
        "  --browser    open in the default browser (the WebView2 window arrives in B06b)\n" +
        "  --no-open    do not open anything; print the URL only\n" +
        "  --port N     loopback port (default: random free port)\n" +
        "  --rules DIR  rules directory (default: rules/default beside the exe or above the working directory)";

    /// <summary>Parses the UI flags; throws <see cref="ArgumentException"/> with a user-facing message on a bad value.</summary>
    public static ShellOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var port = 0;
        var portAt = IndexOf(args, "--port");
        if (portAt >= 0 && (portAt + 1 >= args.Count || !int.TryParse(args[portAt + 1], NumberStyles.None, CultureInfo.InvariantCulture, out port) || port > 65535))
        {
            throw new ArgumentException("--port needs a number from 0 to 65535.");
        }

        var rulesAt = IndexOf(args, "--rules");
        if (rulesAt >= 0 && (rulesAt + 1 >= args.Count || args[rulesAt + 1].StartsWith("--", StringComparison.Ordinal)))
        {
            throw new ArgumentException("--rules needs a directory.");
        }

        return new ShellOptions(
            IndexOf(args, "--demo-data") >= 0,
            IndexOf(args, "--browser") >= 0,
            IndexOf(args, "--no-open") >= 0,
            port,
            rulesAt >= 0 ? args[rulesAt + 1] : null);
    }

    private static int IndexOf(IReadOnlyList<string> args, string flag)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }
}

using System.Globalization;

namespace Board.Shell;

/// <summary>Command-line options for the UI host.</summary>
public sealed record ShellOptions(bool DemoData, bool Browser, bool NoOpen, int Port, string? RulesDirectory)
{
    public const string Usage =
        "Usage: board [--demo-data] [--browser] [--no-open] [--port N] [--rules DIR]\n" +
        "  --demo-data  serve synthetic data (75 clients, 30 days)\n" +
        "  --browser    open in the default browser (the WebView2 window arrives in B06b)\n" +
        "  --no-open    do not open anything; print the URL only\n" +
        "  --port N     loopback port (default: random free port)\n" +
        "  --rules DIR  rules directory (default: rules/default beside the exe or above the working directory)";

    /// <summary>Parses arguments; throws <see cref="ArgumentException"/> with a user-facing message.</summary>
    public static ShellOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var demo = false;
        var browser = false;
        var noOpen = false;
        var port = 0;
        string? rules = null;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--demo-data":
                    demo = true;
                    break;
                case "--browser":
                    browser = true;
                    break;
                case "--no-open":
                    noOpen = true;
                    break;
                case "--port":
                    if (i + 1 >= args.Count || !int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out port) || port > 65535)
                    {
                        throw new ArgumentException("--port needs a number from 0 to 65535.");
                    }

                    break;
                case "--rules":
                    if (i + 1 >= args.Count)
                    {
                        throw new ArgumentException("--rules needs a directory.");
                    }

                    rules = args[++i];
                    break;
                default:
                    throw new ArgumentException($"Unknown option: {args[i]}");
            }
        }

        return new ShellOptions(demo, browser, noOpen, port, rules);
    }
}

using System.Reflection;
using Board.Core;

namespace Board.App;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Contains("--version"))
        {
            Console.WriteLine($"board {GetVersion()}");
            return 0;
        }

        Console.Error.WriteLine($"{BoardInfo.ProductName}: no host yet (B00 skeleton). Use --version.");
        return 2;
    }

    public static string GetVersion()
    {
        var attr = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        var version = attr?.InformationalVersion ?? "0.0.0";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 ? version[..plus] : version;
    }
}

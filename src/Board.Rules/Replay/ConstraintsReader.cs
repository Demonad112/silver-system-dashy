using System.Globalization;
using System.Text.RegularExpressions;

namespace Board.Rules.Replay;

/// <summary>Reads the replay accuracy bar from CONSTRAINTS.md so code never carries a second, lowerable copy.</summary>
public static partial class ConstraintsReader
{
    public const double FallbackMinAccuracy = 0.80;

    [GeneratedRegex(@"Rules replay accuracy[^|]*\|\s*>=\s*(\d+(?:\.\d+)?)\s*%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AccuracyRow();

    /// <summary>Walks up from <paramref name="startDirectory"/> to find CONSTRAINTS.md. Null when not found.</summary>
    public static string? FindConstraintsFile(string startDirectory)
    {
        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "CONSTRAINTS.md");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>The minimum accuracy as a fraction; never below the 0.80 floor even if the file is edited down.</summary>
    public static double ReadMinAccuracy(string startDirectory)
    {
        var file = FindConstraintsFile(startDirectory);
        if (file is null)
        {
            return FallbackMinAccuracy;
        }

        var m = AccuracyRow().Match(File.ReadAllText(file));
        if (!m.Success)
        {
            return FallbackMinAccuracy;
        }

        var parsed = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100.0;
        return Math.Max(parsed, FallbackMinAccuracy);
    }
}

namespace Board.Platform.Hosting;

/// <summary>Where the board keeps its files. Everything is under one data directory except the config directory.</summary>
public sealed record BoardPaths(string DataDirectory, string ConfigDirectory)
{
    public string StorePath => Path.Combine(DataDirectory, "board.db");

    public string AuditPath => Path.Combine(DataDirectory, "audit.db");

    public string NetworkConfigPath => Path.Combine(ConfigDirectory, "network.yaml");

    public string ClientsDirectory => Path.Combine(ConfigDirectory, "clients");

    /// <summary>Windows: <c>%LOCALAPPDATA%\Board</c>. Elsewhere (dev only): a fresh temp directory, since secrets are not persisted there.</summary>
    public static string DefaultDataDirectory() =>
        OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Board")
            : Path.Combine(Path.GetTempPath(), "board-dev-" + Guid.NewGuid().ToString("N"));

    /// <summary>First existing of: <c>./config</c> (repo checkout), next to the exe, else the data directory's <c>config</c>.</summary>
    public static string DefaultConfigDirectory(string dataDirectory)
    {
        foreach (var candidate in new[] { Path.Combine(Directory.GetCurrentDirectory(), "config"), Path.Combine(AppContext.BaseDirectory, "config") })
        {
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(dataDirectory, "config");
    }
}

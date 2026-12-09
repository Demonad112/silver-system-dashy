using Board.Config;
using Board.Core.Clients;
using Board.Core.Security;
using Board.Platform.Secrets;
using Board.Store;

namespace Board.Collectors.Calls.Tests;

internal static class Repo
{
    public static string Root { get; } = Find();

    public static string Calls(params string[] parts) => Path.Combine([Root, "testdata", "calls", .. parts]);

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Board.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Board.sln not found above the test output directory.");
    }
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "board-calls-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // best effort on Windows where sqlite handles may linger
        }
    }
}

internal static class Fixtures
{
    /// <summary>Fixed "now" for every calls test (fixture calls are on 2026-12-01/02).</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Fixed UTC-7 zone for the carrier CSV fixture. Not America/Edmonton: current tzdata moves Alberta to permanent
    /// UTC-6 from November 2026, so a named zone would make the tests depend on the machine's tzdata.
    /// </summary>
    public static readonly TimeZoneInfo Utc7 = TimeZoneInfo.CreateCustomTimeZone("Test/UTC-7", TimeSpan.FromHours(-7), "UTC-7", "UTC-7");

    public static IReadOnlyList<ClientConfig> Clients { get; } =
    [
        new("acme", "Acme Plumbing", PrivacyTier.Standard, CollectionMode.Api, false, [], [], [], null, null, [], ["+1 403 555 0100", "403-555-0101"]),
        new("bir", "Birch Electric", PrivacyTier.Standard, CollectionMode.Api, false, [], [], [], null, null, [], ["(587) 555-0150"]),
    ];

    public static CallEventFactory Factory(ISecretStore? secrets = null) =>
        new(new NumberHasher(secrets ?? new InMemorySecretStore()), new NumberMatcher(Clients, "1"), "1");

    public static Task<BoardStore> StoreAsync(TempDir dir) =>
        BoardStore.OpenAsync(System.IO.Path.Combine(dir.Path, "board.db"), new StaticKeyProvider(Enumerable.Repeat((byte)7, IKeyProvider.KeyLength).ToArray()), CancellationToken.None);
}

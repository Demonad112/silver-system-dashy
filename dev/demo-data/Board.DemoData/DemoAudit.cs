using System.Security.Cryptography;
using Board.Audit;
using Board.Core.Security;

namespace Board.DemoData;

/// <summary>
/// A real, encrypted, hash-chained audit log for a demo session, in a throwaway folder with random
/// in-memory keys. Nothing from a demo run can be reopened later; the folder is deleted on dispose.
/// </summary>
public sealed class DemoAudit : IAsyncDisposable
{
    private DemoAudit(string directory, AuditLog log)
    {
        Directory = directory;
        Log = log;
    }

    public string Directory { get; }

    public AuditLog Log { get; }

    public static async Task<DemoAudit> OpenAsync(CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "board-demo-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant());
        System.IO.Directory.CreateDirectory(dir);
        var log = await AuditLog.OpenAsync(
            Path.Combine(dir, "audit.db"),
            new StaticKeyProvider(RandomNumberGenerator.GetBytes(IKeyProvider.KeyLength)),
            new StaticKeyProvider(RandomNumberGenerator.GetBytes(IKeyProvider.KeyLength)),
            TimeProvider.System,
            ct).ConfigureAwait(false);
        return new DemoAudit(dir, log);
    }

    public ValueTask DisposeAsync()
    {
        Log.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: temp folder content is encrypted with keys that no longer exist.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above.
        }

        return ValueTask.CompletedTask;
    }
}

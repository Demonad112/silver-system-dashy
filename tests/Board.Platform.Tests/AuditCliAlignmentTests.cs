using Board.Audit;
using Board.Platform.Hosting;
using Board.Platform.Secrets;
using Board.Store;

namespace Board.Platform.Tests;

/// <summary>B06d: <c>board-cli audit verify|anchor</c> reads the same Credential Manager keys as <see cref="BoardRuntime"/>.</summary>
public sealed class AuditCliAlignmentTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "board-b06d-cli-" + Guid.NewGuid().ToString("N"));

    private BoardPaths Paths => new(Path.Combine(dir, "data"), Path.Combine(dir, "config"));

    [Fact]
    public async Task Cli_verifies_and_anchors_a_log_written_by_the_runtime_composition()
    {
        var secrets = new InMemorySecretStore();
        using (var runtime = await BoardRuntime.OpenAsync(Paths, secrets, TimeProvider.System, CancellationToken.None))
        {
            await runtime.Audit.AppendAsync(new AuditRecord("view", "board:ranked"), CancellationToken.None);
            await runtime.Audit.AppendAsync(new AuditRecord("snooze", "client:ald", "hours=4"), CancellationToken.None);
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var env = RuntimeAuditCli.Environment(secrets, Paths.DataDirectory);
        Assert.Equal(Paths.AuditPath, env.DefaultDbPath);

        var (code, output, _) = await RunAsync(env, "verify");
        Assert.Equal(0, code);
        Assert.Contains("OK: 3 entries verified.", output, StringComparison.Ordinal); // app.start + 2

        var anchor = Path.Combine(dir, "anchor.json");
        (code, output, _) = await RunAsync(env, "anchor", "--out", anchor);
        Assert.Equal(0, code);
        Assert.Contains("count=3", output, StringComparison.Ordinal);
        (code, _, _) = await RunAsync(env, "verify", "--anchor", anchor);
        Assert.Equal(0, code);
    }

    [Fact]
    public async Task Cli_detects_tamper_in_a_runtime_log()
    {
        var secrets = new InMemorySecretStore();
        using (var runtime = await BoardRuntime.OpenAsync(Paths, secrets, TimeProvider.System, CancellationToken.None))
        {
            await runtime.Audit.AppendAsync(new AuditRecord("view", "board:ranked"), CancellationToken.None);
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var dbKey = new SecretKeyProvider(secrets, BoardRuntime.AuditKeyName);
        await using (var conn = await new StoreConnectionFactory(Paths.AuditPath, dbKey).OpenAsync(CancellationToken.None))
        {
            foreach (var sql in new[] { "DROP TRIGGER IF EXISTS audit_entry_no_update;", "UPDATE audit_entry SET action = 'forged' WHERE idx = 1;" })
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                await cmd.ExecuteNonQueryAsync();
            }
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var (code, output, _) = await RunAsync(RuntimeAuditCli.Environment(secrets, Paths.DataDirectory), "verify");
        Assert.Equal(1, code);
        Assert.Contains("FAILED at entry 1", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cli_never_creates_keys_when_they_are_missing()
    {
        var writer = new InMemorySecretStore();
        using (await BoardRuntime.OpenAsync(Paths, writer, TimeProvider.System, CancellationToken.None))
        {
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var empty = new InMemorySecretStore();
        var (code, _, error) = await RunAsync(RuntimeAuditCli.Environment(empty, Paths.DataDirectory), "verify");

        Assert.Equal(2, code);
        Assert.Contains($"Key '{BoardRuntime.AuditHmacKeyName}' is not in the secret store", error, StringComparison.Ordinal); // the HMAC key is read first
        Assert.Null(empty.Get(BoardRuntime.AuditKeyName));
        Assert.Null(empty.Get(BoardRuntime.AuditHmacKeyName));
    }

    [Fact]
    public async Task Cli_never_creates_an_audit_database()
    {
        var secrets = new InMemorySecretStore();
        var env = RuntimeAuditCli.Environment(secrets, Path.Combine(dir, "nothing-here"));

        var (code, _, error) = await RunAsync(env, "verify");

        Assert.Equal(2, code);
        Assert.Contains("no audit database", error, StringComparison.Ordinal);
        Assert.False(File.Exists(env.DefaultDbPath));
        Assert.Null(secrets.Get(BoardRuntime.AuditKeyName));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // best-effort temp cleanup (Windows may hold WAL handles briefly; DirectoryNotFound when nothing was created)
        }
    }

    private static async Task<(int Code, string Out, string Err)> RunAsync(AuditCliEnvironment env, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await AuditCommands.RunAsync(args, env, o, e, CancellationToken.None);
        return (code, o.ToString(), e.ToString());
    }
}

using Board.Core.Security;
using Board.Store;
using Microsoft.Data.Sqlite;

namespace Board.Audit.Tests;

internal sealed class FixedClock : TimeProvider
{
    private long _ticks = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero).UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Add(ref _ticks, TimeSpan.TicksPerSecond), TimeSpan.Zero);
}

internal sealed class TempAudit : IDisposable
{
    public TempAudit()
    {
        Dir = Path.Combine(Path.GetTempPath(), "board-audit-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
        DbPath = Path.Combine(Dir, "audit.db");
    }

    public string Dir { get; }

    public string DbPath { get; }

    public static IKeyProvider DbKey { get; } = Key(1);

    public static IKeyProvider HmacKey { get; } = Key(2);

    public static IKeyProvider Key(byte seed) => new StaticKeyProvider(Enumerable.Repeat(seed, IKeyProvider.KeyLength).ToArray());

    public Task<AuditLog> OpenAsync(IKeyProvider? hmac = null) =>
        AuditLog.OpenAsync(DbPath, DbKey, hmac ?? HmacKey, new FixedClock(), CancellationToken.None);

    public async Task<AuditLog> OpenWithEntriesAsync(int count)
    {
        var log = await OpenAsync();
        for (var i = 0; i < count; i++)
        {
            await log.AppendAsync(new AuditRecord($"action.{i}", $"subject-{i}", $"d{i}"), CancellationToken.None);
        }

        return log;
    }

    /// <summary>Opens the file as an attacker who holds the database key (triggers dropped) and runs SQL.</summary>
    public async Task TamperAsync(params string[] statements)
    {
        await using var conn = await new StoreConnectionFactory(DbPath, DbKey).OpenAsync(CancellationToken.None);
        foreach (var sql in new[] { "DROP TRIGGER IF EXISTS audit_entry_no_update;", "DROP TRIGGER IF EXISTS audit_entry_no_delete;" }.Concat(statements))
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task<IReadOnlyList<(long Idx, string[] Cols)>> RawRowsAsync()
    {
        await using var conn = await new StoreConnectionFactory(DbPath, DbKey).OpenAsync(CancellationToken.None);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT idx, at_utc, user_id, action, subject, detail, prev_hash, hash FROM audit_entry ORDER BY idx;";
        var rows = new List<(long, string[])>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            rows.Add((r.GetInt64(0), Enumerable.Range(1, 7).Select(i => r.IsDBNull(i) ? "" : r.GetString(i)).ToArray()));
        }

        return rows;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Dir, recursive: true);
        }
        catch (IOException)
        {
            // best-effort temp cleanup
        }
    }
}

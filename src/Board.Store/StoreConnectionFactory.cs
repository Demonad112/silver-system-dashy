using System.Globalization;
using Board.Core.Security;
using Microsoft.Data.Sqlite;

namespace Board.Store;

/// <summary>Opens SQLCipher connections keyed from an <see cref="IKeyProvider"/>. Fails closed on a wrong key.</summary>
public sealed class StoreConnectionFactory
{
    private readonly string _path;
    private readonly IKeyProvider _keys;

    public StoreConnectionFactory(string path, IKeyProvider keys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(keys);
        _path = path;
        _keys = keys;
        SQLitePCL.Batteries_V2.Init();
    }

    public string Path => _path;

    /// <summary>The master key. Used by <see cref="SubjectProtector"/> to derive its sub-key; never persisted here.</summary>
    internal byte[] MasterKey() => _keys.GetOrCreateKey();

    public async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();

        var conn = new SqliteConnection(cs);
        try
        {
            await conn.OpenAsync(ct).ConfigureAwait(false);
            var key = _keys.GetOrCreateKey();
            try
            {
                await ExecAsync(conn, $"PRAGMA key = \"x'{Convert.ToHexString(key)}'\";", ct).ConfigureAwait(false);
            }
            finally
            {
                Array.Clear(key);
            }

            await RequireCipherAsync(conn, ct).ConfigureAwait(false);
            try
            {
                // First real read; a wrong key or a plaintext file surfaces here as SQLITE_NOTADB (26).
                await ExecAsync(conn, "SELECT count(*) FROM sqlite_master;", ct).ConfigureAwait(false);
            }
            catch (SqliteException ex)
            {
                throw new StoreAccessException("Cannot open store: wrong key or not an encrypted store.", ex);
            }

            await ExecAsync(conn, "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;", ct)
                .ConfigureAwait(false);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task RequireCipherAsync(SqliteConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA cipher_version;";
        var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        if (v is null || v is DBNull || string.IsNullOrEmpty(Convert.ToString(v, CultureInfo.InvariantCulture)))
        {
            throw new StoreAccessException("SQLCipher is not available in this process; refusing to use an unencrypted store (see D4).");
        }
    }

    private static async Task ExecAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

}

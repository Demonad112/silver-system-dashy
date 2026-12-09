using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Board.Store;

/// <summary>Forward-only, idempotent, checksummed SQL migrations embedded from /migrations.</summary>
public sealed partial class Migrator
{
    private readonly IReadOnlyList<Migration> _migrations;

    public Migrator(IReadOnlyList<Migration> migrations)
    {
        ArgumentNullException.ThrowIfNull(migrations);
        _migrations = migrations.OrderBy(m => m.Version).ToList();
        var dup = _migrations.GroupBy(m => m.Version).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null)
        {
            throw new MigrationException($"Duplicate migration version {dup.Key}.");
        }
    }

    /// <summary>Migrator over the SQL files embedded in Board.Store.</summary>
    public static Migrator FromEmbedded() => new(LoadEmbedded(typeof(Migrator).Assembly));

    public static IReadOnlyList<Migration> LoadEmbedded(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var list = new List<Migration>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("migrations/", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            list.Add(Migration.Parse(name["migrations/".Length..], reader.ReadToEnd()));
        }

        return list;
    }

    /// <summary>Applies every pending migration in order. Returns the versions applied by this call.</summary>
    public async Task<IReadOnlyList<int>> MigrateAsync(SqliteConnection conn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(conn);
        await using (var create = conn.CreateCommand())
        {
            create.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version    INTEGER PRIMARY KEY,
                    name       TEXT NOT NULL,
                    checksum   TEXT NOT NULL,
                    applied_at INTEGER NOT NULL
                );
                """;
            await create.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        var applied = new Dictionary<int, string>();
        await using (var read = conn.CreateCommand())
        {
            read.CommandText = "SELECT version, checksum FROM schema_migrations;";
            await using var r = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                applied[r.GetInt32(0)] = r.GetString(1);
            }
        }

        var known = _migrations.ToDictionary(m => m.Version);
        foreach (var (version, checksum) in applied)
        {
            if (!known.TryGetValue(version, out var m))
            {
                throw new MigrationException($"Database has migration {version} that this build does not know (downgrade is not supported).");
            }

            if (!string.Equals(m.Checksum, checksum, StringComparison.Ordinal))
            {
                throw new MigrationException($"Checksum mismatch for applied migration {version} ({m.Name}); applied migrations must never be edited.");
            }
        }

        var done = new List<int>();
        foreach (var m in _migrations.Where(m => !applied.ContainsKey(m.Version)))
        {
            ct.ThrowIfCancellationRequested();
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (var run = conn.CreateCommand())
            {
                run.Transaction = tx;
                run.CommandText = m.Sql;
                await run.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await using (var rec = conn.CreateCommand())
            {
                rec.Transaction = tx;
                rec.CommandText = "INSERT INTO schema_migrations(version, name, checksum, applied_at) VALUES ($v, $n, $c, $t);";
                rec.Parameters.AddWithValue("$v", m.Version);
                rec.Parameters.AddWithValue("$n", m.Name);
                rec.Parameters.AddWithValue("$c", m.Checksum);
                rec.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                await rec.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            done.Add(m.Version);
        }

        return done;
    }

    [GeneratedRegex(@"^(?<v>\d{4})_(?<slug>[a-z0-9_]+)\.sql$")]
    internal static partial Regex FileNamePattern();
}

/// <summary>One SQL migration with a content checksum (SHA-256 over LF-normalised text).</summary>
public sealed record Migration(int Version, string Name, string Sql, string Checksum)
{
    public static Migration Parse(string fileName, string sql)
    {
        var match = Migrator.FileNamePattern().Match(fileName);
        if (!match.Success)
        {
            throw new MigrationException($"Migration file '{fileName}' must be named NNNN_slug.sql.");
        }

        var normalised = sql.Replace("\r\n", "\n", StringComparison.Ordinal);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalised))).ToLowerInvariant();
        return new Migration(int.Parse(match.Groups["v"].Value, System.Globalization.CultureInfo.InvariantCulture), fileName, normalised, hash);
    }
}

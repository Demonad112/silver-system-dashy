using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Board.Core.Security;
using Board.Store;
using Microsoft.Data.Sqlite;

namespace Board.Audit;

/// <summary>SQLCipher-backed (audit.db), HMAC hash-chained, append-only log.</summary>
public sealed class AuditLog : IAuditLog, IDisposable
{
    internal int QueueLimit { get; set; } = 1000;

    private readonly StoreConnectionFactory _factory;
    private readonly AuditHasher _hasher;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentQueue<AuditRecord> _queue = new();
    private AuditStatus? _lastStatus;

    private AuditLog(StoreConnectionFactory factory, AuditHasher hasher, TimeProvider clock)
    {
        _factory = factory;
        _hasher = hasher;
        _clock = clock;
    }

    public AuditStatus? LastStatus => Volatile.Read(ref _lastStatus);

    public int QueuedCount => _queue.Count;

    /// <summary>Opens (creating and migrating if needed) the audit database. The two keys must differ.</summary>
    public static async Task<AuditLog> OpenAsync(string path, IKeyProvider dbKey, IKeyProvider hmacKey, TimeProvider? clock, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(dbKey);
        ArgumentNullException.ThrowIfNull(hmacKey);

        var hmac = hmacKey.GetOrCreateKey();
        var db = dbKey.GetOrCreateKey();
        try
        {
            if (CryptographicOperations.FixedTimeEquals(hmac, db))
            {
                throw new ArgumentException("The audit HMAC key must be different from the audit database key.", nameof(hmacKey));
            }
        }
        finally
        {
            Array.Clear(db);
        }

        var log = new AuditLog(new StoreConnectionFactory(path, dbKey), new AuditHasher(hmac), clock ?? TimeProvider.System);
        Array.Clear(hmac);
        try
        {
            await using var conn = await log._factory.OpenAsync(ct).ConfigureAwait(false);
            await new Migrator(Migrator.LoadEmbedded(typeof(AuditLog).Assembly)).MigrateAsync(conn, ct).ConfigureAwait(false);
            await log.EnsureHeadAsync(conn, ct).ConfigureAwait(false);
        }
        catch
        {
            log.Dispose();
            throw;
        }

        return log;
    }

    public async Task<AuditEntry> AppendAsync(AuditRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var r = record.Normalised();
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
                return await AppendCoreAsync(conn, r, ct).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuditWriteException)
        {
            throw new AuditWriteException("Audit write failed; the audited operation must not proceed.", ex);
        }
    }

    public async Task<bool> AppendViewAsync(AuditRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var r = record.Normalised();
        if (!_queue.IsEmpty)
        {
            // Keep order: drain what is waiting first; if that still fails, queue behind it.
            await FlushQueuedAsync(ct).ConfigureAwait(false);
        }

        if (_queue.IsEmpty)
        {
            try
            {
                await AppendAsync(r, ct).ConfigureAwait(false);
                return true;
            }
            catch (AuditWriteException)
            {
                // fall through to queue
            }
        }

        if (_queue.Count >= QueueLimit)
        {
            throw new AuditWriteException("Audit queue is full; refusing the read (fail closed).");
        }

        _queue.Enqueue(r);
        return false;
    }

    public async Task<int> FlushQueuedAsync(CancellationToken ct)
    {
        var written = 0;
        while (_queue.TryPeek(out var next))
        {
            try
            {
                await AppendAsync(next, ct).ConfigureAwait(false);
            }
            catch (AuditWriteException)
            {
                break;
            }

            _queue.TryDequeue(out _);
            written++;
        }

        return written;
    }

    public async Task<AuditStatus> VerifyAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
            var status = await VerifyCoreAsync(conn, ct).ConfigureAwait(false);
            Volatile.Write(ref _lastStatus, status);
            return status;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<long> CountAsync(CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        return await ScalarLongAsync(conn, "SELECT count(*) FROM audit_entry;", ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AuditEntry>> ReadAsync(long fromIndex, int limit, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT idx, at_utc, user_id, action, subject, detail, prev_hash, hash FROM audit_entry WHERE idx >= $from ORDER BY idx LIMIT $limit;";
        cmd.Parameters.AddWithValue("$from", fromIndex);
        cmd.Parameters.AddWithValue("$limit", limit);
        var list = new List<AuditEntry>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(ReadEntry(r));
        }

        return list;
    }

    public async Task<AuditAnchor> ExportAnchorAsync(string path, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var status = await VerifyAsync(ct).ConfigureAwait(false);
        if (!status.IsOk)
        {
            throw new AuditWriteException($"Refusing to anchor a chain that does not verify (first bad entry {status.FirstBadIndex}: {status.Reason}).");
        }

        AuditAnchor anchor;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
            var (count, last) = await ReadHeadAsync(conn, ct).ConfigureAwait(false) ?? (0, AuditHasher.GenesisHash);
            anchor = new AuditAnchor(1, count, last, _clock.GetUtcNow());
        }
        finally
        {
            _gate.Release();
        }

        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = full + ".tmp";
        await File.WriteAllTextAsync(tmp, anchor.ToJson(), ct).ConfigureAwait(false);
        File.Move(tmp, full, overwrite: true);
        await AppendAsync(new AuditRecord("audit.anchor.export", Path.GetFileName(full), $"count={anchor.Count}"), ct).ConfigureAwait(false);
        return anchor;
    }

    public async Task<AuditStatus> VerifyAgainstAnchorAsync(string path, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var anchor = AuditAnchor.Parse(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false));
        var status = await VerifyAsync(ct).ConfigureAwait(false);
        if (!status.IsOk)
        {
            return status;
        }

        var now = _clock.GetUtcNow();
        if (anchor.Count == 0)
        {
            return status;
        }

        if (status.EntryCount < anchor.Count)
        {
            return Store(new AuditStatus(AuditState.Failed, status.EntryCount, status.EntryCount, $"Log has {status.EntryCount} entries but the anchor recorded {anchor.Count}: truncated or rolled back.", now));
        }

        var at = await ReadAsync(anchor.Count - 1, 1, ct).ConfigureAwait(false);
        if (at.Count != 1 || !string.Equals(at[0].Hash, anchor.Hash, StringComparison.Ordinal))
        {
            return Store(new AuditStatus(AuditState.Failed, status.EntryCount, anchor.Count - 1, "Entry hash does not match the anchor: history was rewritten.", now));
        }

        return status;
    }

    public void Dispose() => _gate.Dispose();

    private AuditStatus Store(AuditStatus status)
    {
        Volatile.Write(ref _lastStatus, status);
        return status;
    }

    private async Task EnsureHeadAsync(SqliteConnection conn, CancellationToken ct)
    {
        var entries = await ScalarLongAsync(conn, "SELECT count(*) FROM audit_entry;", ct).ConfigureAwait(false);
        var head = await ReadHeadAsync(conn, ct).ConfigureAwait(false);
        if (entries == 0 && head is null)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO audit_head(id, entry_count, last_hash, head_mac) VALUES (1, 0, $h, $m);";
            cmd.Parameters.AddWithValue("$h", AuditHasher.GenesisHash);
            cmd.Parameters.AddWithValue("$m", _hasher.HeadMac(0, AuditHasher.GenesisHash));
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        // A missing head over existing entries is left as is: VerifyAsync reports it.
    }

    private async Task<AuditEntry> AppendCoreAsync(SqliteConnection conn, AuditRecord r, CancellationToken ct)
    {
        await ExecAsync(conn, "BEGIN IMMEDIATE;", ct).ConfigureAwait(false);
        try
        {
            var head = await ReadHeadRowAsync(conn, ct).ConfigureAwait(false)
                ?? throw new AuditWriteException("Audit head is missing; run 'audit verify'.");
            if (!string.Equals(head.Mac, _hasher.HeadMac(head.Count, head.LastHash), StringComparison.Ordinal))
            {
                throw new AuditWriteException("Audit head failed its MAC check; run 'audit verify'.");
            }

            var at = _clock.GetUtcNow();
            var atText = AuditHasher.FormatTime(at);
            var hash = _hasher.EntryHash(head.Count, atText, r.UserId, r.Action, r.Subject, r.Detail, head.LastHash);

            await using (var ins = conn.CreateCommand())
            {
                ins.CommandText = "INSERT INTO audit_entry(idx, at_utc, user_id, action, subject, detail, prev_hash, hash) VALUES ($i, $t, $u, $a, $s, $d, $p, $h);";
                ins.Parameters.AddWithValue("$i", head.Count);
                ins.Parameters.AddWithValue("$t", atText);
                ins.Parameters.AddWithValue("$u", r.UserId);
                ins.Parameters.AddWithValue("$a", r.Action);
                ins.Parameters.AddWithValue("$s", (object?)r.Subject ?? DBNull.Value);
                ins.Parameters.AddWithValue("$d", (object?)r.Detail ?? DBNull.Value);
                ins.Parameters.AddWithValue("$p", head.LastHash);
                ins.Parameters.AddWithValue("$h", hash);
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await using (var upd = conn.CreateCommand())
            {
                upd.CommandText = "UPDATE audit_head SET entry_count = $c, last_hash = $h, head_mac = $m WHERE id = 1;";
                upd.Parameters.AddWithValue("$c", head.Count + 1);
                upd.Parameters.AddWithValue("$h", hash);
                upd.Parameters.AddWithValue("$m", _hasher.HeadMac(head.Count + 1, hash));
                await upd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await ExecAsync(conn, "COMMIT;", ct).ConfigureAwait(false);
            return new AuditEntry(head.Count, DateTimeOffset.Parse(atText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), r.UserId, r.Action, r.Subject, r.Detail, head.LastHash, hash);
        }
        catch
        {
            try
            {
                await ExecAsync(conn, "ROLLBACK;", CancellationToken.None).ConfigureAwait(false);
            }
            catch (SqliteException)
            {
                // connection is disposed by the caller; nothing more to do
            }

            throw;
        }
    }

    private async Task<AuditStatus> VerifyCoreAsync(SqliteConnection conn, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var expectedIndex = 0L;
        var prev = AuditHasher.GenesisHash;

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT idx, at_utc, user_id, action, subject, detail, prev_hash, hash FROM audit_entry ORDER BY idx;";
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                var idx = r.GetInt64(0);
                var at = r.GetString(1);
                var user = r.GetString(2);
                var action = r.GetString(3);
                var subject = r.IsDBNull(4) ? null : r.GetString(4);
                var detail = r.IsDBNull(5) ? null : r.GetString(5);
                var storedPrev = r.GetString(6);
                var storedHash = r.GetString(7);

                if (idx != expectedIndex)
                {
                    return Fail(expectedIndex, $"Expected entry {expectedIndex} but found {idx}: entry deleted or reordered.");
                }

                if (!string.Equals(storedPrev, prev, StringComparison.Ordinal))
                {
                    return Fail(expectedIndex, "prev_hash does not match the previous entry's hash.");
                }

                var recomputed = _hasher.EntryHash(idx, at, user, action, subject, detail, storedPrev);
                if (!string.Equals(recomputed, storedHash, StringComparison.Ordinal))
                {
                    return Fail(expectedIndex, "Entry hash mismatch: entry was modified.");
                }

                prev = storedHash;
                expectedIndex++;
            }
        }

        var head = await ReadHeadRowAsync(conn, ct).ConfigureAwait(false);
        if (head is null)
        {
            return Fail(expectedIndex, "Audit head is missing.");
        }

        if (!string.Equals(head.Mac, _hasher.HeadMac(head.Count, head.LastHash), StringComparison.Ordinal))
        {
            return Fail(Math.Min(head.Count, expectedIndex), "Audit head failed its MAC check.");
        }

        if (head.Count != expectedIndex)
        {
            return Fail(Math.Min(head.Count, expectedIndex), $"Head records {head.Count} entries but {expectedIndex} are present: log truncated or extended outside the writer.");
        }

        if (!string.Equals(head.LastHash, prev, StringComparison.Ordinal))
        {
            return Fail(Math.Max(0, expectedIndex - 1), "Head hash does not match the last entry.");
        }

        return new AuditStatus(AuditState.Ok, expectedIndex, null, string.Empty, now);

        AuditStatus Fail(long index, string reason) => new(AuditState.Failed, expectedIndex, index, reason, now);
    }

    private static AuditEntry ReadEntry(SqliteDataReader r) => new(
        r.GetInt64(0),
        DateTimeOffset.Parse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        r.GetString(2),
        r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4),
        r.IsDBNull(5) ? null : r.GetString(5),
        r.GetString(6),
        r.GetString(7));

    private static async Task<(long Count, string LastHash)?> ReadHeadAsync(SqliteConnection conn, CancellationToken ct)
    {
        var row = await ReadHeadRowAsync(conn, ct).ConfigureAwait(false);
        return row is null ? null : (row.Count, row.LastHash);
    }

    private static async Task<HeadRow?> ReadHeadRowAsync(SqliteConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT entry_count, last_hash, head_mac FROM audit_head WHERE id = 1;";
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? new HeadRow(r.GetInt64(0), r.GetString(1), r.GetString(2)) : null;
    }

    private static async Task<long> ScalarLongAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    private static async Task ExecAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private sealed record HeadRow(long Count, string LastHash, string Mac);
}

using Board.Core.Events;
using Microsoft.Data.Sqlite;

namespace Board.Store;

public sealed class EventRepository
{
    private readonly StoreConnectionFactory _factory;
    private readonly SubjectProtector _protector;

    internal EventRepository(StoreConnectionFactory factory, SubjectProtector protector)
    {
        _factory = factory;
        _protector = protector;
    }

    /// <summary>Inserts or replaces events by id in one transaction. Returns the number written.</summary>
    public async Task<int> UpsertAsync(IReadOnlyList<Event> events, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            return 0;
        }

        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await UpsertInAsync(conn, tx, events, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return events.Count;
    }

    /// <summary>Upserts inside a caller's transaction (B07: a quick-logged call and its draft commit together).</summary>
    internal async Task UpsertInAsync(SqliteConnection conn, SqliteTransaction tx, IReadOnlyList<Event> events, CancellationToken ct)
    {
        await using var cmd = BoardStore.Cmd(conn, tx, """
            INSERT INTO events (id, occurred_at, source, kind, client_id, device_key, subject_ct, pointer_scheme, pointer_id, sender_hash, urgency_hint, ingested_at)
            VALUES ($id, $at, $source, $kind, $client, $device, $subject, $scheme, $pid, $sender, $urgency, $ingested)
            ON CONFLICT(id) DO UPDATE SET
                occurred_at = excluded.occurred_at, source = excluded.source, kind = excluded.kind,
                client_id = excluded.client_id, device_key = excluded.device_key, subject_ct = excluded.subject_ct,
                pointer_scheme = excluded.pointer_scheme, pointer_id = excluded.pointer_id,
                sender_hash = excluded.sender_hash, urgency_hint = excluded.urgency_hint;
            """);
        var p = cmd.Parameters;
        var id = p.Add("$id", SqliteType.Text);
        var at = p.Add("$at", SqliteType.Integer);
        var source = p.Add("$source", SqliteType.Text);
        var kind = p.Add("$kind", SqliteType.Text);
        var client = p.Add("$client", SqliteType.Text);
        var device = p.Add("$device", SqliteType.Text);
        var subject = p.Add("$subject", SqliteType.Blob);
        var scheme = p.Add("$scheme", SqliteType.Text);
        var pid = p.Add("$pid", SqliteType.Text);
        var sender = p.Add("$sender", SqliteType.Text);
        var urgency = p.Add("$urgency", SqliteType.Integer);
        var ingested = p.Add("$ingested", SqliteType.Integer);
        var now = BoardStore.ToMs(DateTimeOffset.UtcNow);
        var dirty = new HashSet<(string Client, long Bucket)>();

        foreach (var e in events)
        {
            ct.ThrowIfCancellationRequested();
            await MarkOldBucketAsync(conn, tx, e.Id, dirty, ct).ConfigureAwait(false);
            if (e.ClientId is not null)
            {
                dirty.Add((e.ClientId, Bucket(BoardStore.ToMs(e.At))));
            }

            id.Value = e.Id;
            at.Value = BoardStore.ToMs(e.At);
            source.Value = e.Source.ToString();
            kind.Value = e.Kind.ToString();
            client.Value = (object?)e.ClientId ?? DBNull.Value;
            device.Value = (object?)e.DeviceKey ?? DBNull.Value;
            subject.Value = _protector.Protect(e.Id, e.Subject);
            scheme.Value = e.Pointer.Scheme;
            pid.Value = e.Pointer.Id;
            sender.Value = (object?)e.SenderHash ?? DBNull.Value;
            urgency.Value = e.UrgencyHint;
            ingested.Value = now;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        foreach (var (clientId, bucket) in dirty)
        {
            await RecomputeBucketAsync(conn, tx, clientId, bucket, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Rebuilds the whole rollup from events (bulk loads, repair).</summary>
    public async Task RebuildRollupAsync(CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using (var del = BoardStore.Cmd(conn, tx, "DELETE FROM event_rollup;"))
        {
            await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using (var ins = BoardStore.Cmd(conn, tx, $"""
            INSERT INTO event_rollup (client_id, bucket, event_count, alert_count, max_urgency, latest_at)
            SELECT client_id, (occurred_at / {BucketMs}) * {BucketMs}, COUNT(*), SUM(kind = 'Alert'), MAX(urgency_hint), MAX(occurred_at)
            FROM events WHERE client_id IS NOT NULL GROUP BY client_id, (occurred_at / {BucketMs});
            """))
        {
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private const long BucketMs = 3_600_000;

    private static long Bucket(long ms) => Math.DivRem(ms, BucketMs, out var rem) * BucketMs - (rem < 0 ? BucketMs : 0);

    private static async Task MarkOldBucketAsync(SqliteConnection conn, SqliteTransaction tx, string id, HashSet<(string, long)> dirty, CancellationToken ct)
    {
        await using var cmd = BoardStore.Cmd(conn, tx, "SELECT client_id, occurred_at FROM events WHERE id = $id;");
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (await r.ReadAsync(ct).ConfigureAwait(false) && !r.IsDBNull(0))
        {
            dirty.Add((r.GetString(0), Bucket(r.GetInt64(1))));
        }
    }

    private static async Task RecomputeBucketAsync(SqliteConnection conn, SqliteTransaction tx, string clientId, long bucket, CancellationToken ct)
    {
        await using (var del = BoardStore.Cmd(conn, tx, "DELETE FROM event_rollup WHERE client_id = $c AND bucket = $b;"))
        {
            del.Parameters.AddWithValue("$c", clientId);
            del.Parameters.AddWithValue("$b", bucket);
            await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using var ins = BoardStore.Cmd(conn, tx, """
            INSERT INTO event_rollup (client_id, bucket, event_count, alert_count, max_urgency, latest_at)
            SELECT client_id, $b, COUNT(*), SUM(kind = 'Alert'), MAX(urgency_hint), MAX(occurred_at)
            FROM events WHERE client_id = $c AND occurred_at >= $b AND occurred_at < $b + $w GROUP BY client_id;
            """);
        ins.Parameters.AddWithValue("$c", clientId);
        ins.Parameters.AddWithValue("$b", bucket);
        ins.Parameters.AddWithValue("$w", BucketMs);
        await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<Event?> GetAsync(string id, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, Select + " WHERE id = $id;");
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<IReadOnlyList<Event>> ListByClientAsync(string clientId, DateTimeOffset since, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, Select + " WHERE client_id = $c AND occurred_at >= $since ORDER BY occurred_at DESC;");
        cmd.Parameters.AddWithValue("$c", clientId);
        cmd.Parameters.AddWithValue("$since", BoardStore.ToMs(since));
        var list = new List<Event>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(Map(r));
        }

        return list;
    }

    /// <summary>
    /// Every event assigned to a client since <paramref name="since"/>, newest first, in one query (board refresh).
    /// Unassigned events (null client) are left out, as with <see cref="ListByClientAsync"/>.
    /// </summary>
    public async Task<IReadOnlyList<Event>> ListAssignedSinceAsync(DateTimeOffset since, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, Select + " WHERE occurred_at >= $since AND client_id IS NOT NULL ORDER BY occurred_at DESC;");
        cmd.Parameters.AddWithValue("$since", BoardStore.ToMs(since));
        var list = new List<Event>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(Map(r));
        }

        return list;
    }

    /// <summary>Events of <paramref name="source"/> with no matched client since <paramref name="since"/> (B06d "Unmatched mail"). Never decrypts.</summary>
    public async Task<int> CountUnassignedAsync(Source source, DateTimeOffset since, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, "SELECT COUNT(*) FROM events WHERE occurred_at >= $since AND client_id IS NULL AND source = $source;");
        cmd.Parameters.AddWithValue("$since", BoardStore.ToMs(since));
        cmd.Parameters.AddWithValue("$source", source.ToString());
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Pointers and times (no subjects) of unassigned <paramref name="source"/> events, newest first, at most <paramref name="limit"/>.</summary>
    public async Task<IReadOnlyList<UnassignedPointer>> ListUnassignedAsync(Source source, DateTimeOffset since, int limit, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, """
            SELECT id, occurred_at, pointer_scheme, pointer_id FROM events
            WHERE occurred_at >= $since AND client_id IS NULL AND source = $source
            ORDER BY occurred_at DESC, id LIMIT $limit;
            """);
        cmd.Parameters.AddWithValue("$since", BoardStore.ToMs(since));
        cmd.Parameters.AddWithValue("$source", source.ToString());
        cmd.Parameters.AddWithValue("$limit", limit);
        var list = new List<UnassignedPointer>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new UnassignedPointer(r.GetString(0), BoardStore.FromMs(r.GetInt64(1)), new Pointer(r.GetString(2), r.GetString(3))));
        }

        return list;
    }

    /// <summary>The unassigned <paramref name="source"/> event with this id, as a pointer (no subject), or null.</summary>
    public async Task<UnassignedPointer?> GetUnassignedAsync(Source source, string id, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, "SELECT id, occurred_at, pointer_scheme, pointer_id FROM events WHERE id = $id AND client_id IS NULL AND source = $source;");
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$source", source.ToString());
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false)
            ? new UnassignedPointer(r.GetString(0), BoardStore.FromMs(r.GetInt64(1)), new Pointer(r.GetString(2), r.GetString(3)))
            : null;
    }

    /// <summary>Per-client aggregates since <paramref name="since"/>; metadata only, never decrypts subjects.</summary>
    public async Task<IReadOnlyList<RankedInput>> RankedInputsAsync(DateTimeOffset since, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        var sinceMs = BoardStore.ToMs(since);
        var fullFrom = Bucket(sinceMs + BucketMs - 1);
        await using var cmd = BoardStore.Cmd(conn, null, """
            SELECT client_id, SUM(c), SUM(a), MAX(u), MAX(l) FROM (
                SELECT client_id, event_count AS c, alert_count AS a, max_urgency AS u, latest_at AS l
                FROM event_rollup WHERE bucket >= $full
                UNION ALL
                SELECT client_id, 1, kind = 'Alert', urgency_hint, occurred_at
                FROM events WHERE occurred_at >= $since AND occurred_at < $full AND client_id IS NOT NULL
            )
            GROUP BY client_id
            ORDER BY MAX(u) DESC, SUM(c) DESC, client_id;
            """);
        cmd.Parameters.AddWithValue("$full", fullFrom);
        cmd.Parameters.AddWithValue("$since", BoardStore.ToMs(since));
        var list = new List<RankedInput>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new RankedInput(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), BoardStore.FromMs(r.GetInt64(4))));
        }

        return list;
    }

    public async Task<long> CountAsync(CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, "SELECT COUNT(*) FROM events;");
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private const string Select = "SELECT id, occurred_at, source, kind, client_id, device_key, subject_ct, pointer_scheme, pointer_id, sender_hash, urgency_hint FROM events";

    private Event Map(SqliteDataReader r)
    {
        var id = r.GetString(0);
        return new Event(
            id,
            BoardStore.FromMs(r.GetInt64(1)),
            Enum.Parse<Source>(r.GetString(2)),
            Enum.Parse<Kind>(r.GetString(3)),
            r.IsDBNull(4) ? null : r.GetString(4),
            r.IsDBNull(5) ? null : r.GetString(5),
            _protector.Unprotect(id, (byte[])r.GetValue(6)),
            new Pointer(r.GetString(7), r.GetString(8)),
            r.IsDBNull(9) ? null : r.GetString(9),
            r.GetInt32(10));
    }
}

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

        foreach (var e in events)
        {
            ct.ThrowIfCancellationRequested();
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

        await tx.CommitAsync(ct).ConfigureAwait(false);
        return events.Count;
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

    /// <summary>Per-client aggregates since <paramref name="since"/>; metadata only, never decrypts subjects.</summary>
    public async Task<IReadOnlyList<RankedInput>> RankedInputsAsync(DateTimeOffset since, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, """
            SELECT client_id, COUNT(*), SUM(kind = 'Alert'), MAX(urgency_hint), MAX(occurred_at)
            FROM events
            WHERE occurred_at >= $since AND client_id IS NOT NULL
            GROUP BY client_id
            ORDER BY MAX(urgency_hint) DESC, COUNT(*) DESC, client_id;
            """);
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

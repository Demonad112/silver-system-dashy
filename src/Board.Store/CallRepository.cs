using Board.Core.Calls;
using Board.Core.Events;
using Microsoft.Data.Sqlite;

namespace Board.Store;

/// <summary>
/// Call metadata beside its event (B07). <see cref="NumberHash"/> is a pseudonym and <see cref="Last4"/> the only
/// digits kept (D9); there is no raw-number column.
/// </summary>
public sealed record StoredCall(
    string EventId,
    string? ClientId,
    string? NumberHash,
    string? Last4,
    CallDirection Direction,
    DateTimeOffset StartedAt,
    int DurationSeconds,
    CallOrigin Origin);

/// <summary>A draft time entry (D8: draft only). <see cref="Summary"/> is owner text and is stored encrypted.</summary>
public sealed record TimeDraft(
    string Id,
    string EventId,
    string? ClientId,
    string? NumberHash,
    DateTimeOffset StartedAt,
    int Minutes,
    string Summary,
    DateTimeOffset CreatedAt);

/// <summary>A draft without its summary: what reconciliation and lists need, with nothing decrypted.</summary>
public sealed record TimeDraftHeader(string Id, string EventId, string? ClientId, string? NumberHash, DateTimeOffset StartedAt, int Minutes);

public sealed class CallRepository
{
    private readonly StoreConnectionFactory _factory;
    private readonly EventRepository _events;
    private readonly DraftProtector _protector;

    internal CallRepository(StoreConnectionFactory factory, EventRepository events, DraftProtector protector)
    {
        _factory = factory;
        _events = events;
        _protector = protector;
    }

    /// <summary>Stores call rows; a row whose event id is already stored is left alone (re-import is a no-op). Returns rows added.</summary>
    public async Task<int> RecordAsync(IReadOnlyList<StoredCall> calls, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(calls);
        if (calls.Count == 0)
        {
            return 0;
        }

        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var added = 0;
        foreach (var c in calls)
        {
            added += await InsertCallAsync(conn, tx, c, ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        return added;
    }

    /// <summary>A quick-logged call: its event, call row and draft time entry commit in one transaction or not at all.</summary>
    public async Task SaveQuickLogAsync(Event ev, StoredCall call, TimeDraft draft, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ev);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(draft);
        if (call.EventId != ev.Id || draft.EventId != ev.Id)
        {
            throw new ArgumentException("Call and draft must reference the event they are saved with.");
        }

        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await _events.UpsertInAsync(conn, tx, [ev], ct).ConfigureAwait(false);
        await InsertCallAsync(conn, tx, call, ct).ConfigureAwait(false);
        await using (var cmd = BoardStore.Cmd(conn, tx, """
            INSERT INTO time_drafts (id, event_id, client_id, number_hash, started_at, minutes, summary_ct, status, created_at)
            VALUES ($id, $e, $c, $n, $s, $m, $t, 'draft', $at);
            """))
        {
            cmd.Parameters.AddWithValue("$id", draft.Id);
            cmd.Parameters.AddWithValue("$e", draft.EventId);
            cmd.Parameters.AddWithValue("$c", (object?)draft.ClientId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$n", (object?)draft.NumberHash ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$s", BoardStore.ToMs(draft.StartedAt));
            cmd.Parameters.AddWithValue("$m", draft.Minutes);
            cmd.Parameters.AddWithValue("$t", _protector.Protect(Binding(draft.Id, draft.ClientId), draft.Summary));
            cmd.Parameters.AddWithValue("$at", BoardStore.ToMs(draft.CreatedAt));
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Calls started at or after <paramref name="since"/>, newest first.</summary>
    public async Task<IReadOnlyList<StoredCall>> ListAsync(DateTimeOffset since, int limit, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, """
            SELECT event_id, client_id, number_hash, last4, direction, started_at, duration_s, origin
            FROM calls WHERE started_at >= $s ORDER BY started_at DESC, event_id LIMIT $l;
            """);
        cmd.Parameters.AddWithValue("$s", BoardStore.ToMs(since));
        cmd.Parameters.AddWithValue("$l", limit);
        var list = new List<StoredCall>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new StoredCall(
                r.GetString(0),
                r.IsDBNull(1) ? null : r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                Enum.Parse<CallDirection>(r.GetString(4), ignoreCase: true),
                BoardStore.FromMs(r.GetInt64(5)),
                r.GetInt32(6),
                Enum.Parse<CallOrigin>(r.GetString(7), ignoreCase: true)));
        }

        return list;
    }

    public async Task<long> CountAsync(CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, "SELECT COUNT(*) FROM calls;");
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    /// <summary>Draft headers whose start is in [<paramref name="from"/>, <paramref name="to"/>). Nothing is decrypted.</summary>
    public async Task<IReadOnlyList<TimeDraftHeader>> ListDraftsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, """
            SELECT id, event_id, client_id, number_hash, started_at, minutes FROM time_drafts
            WHERE started_at >= $f AND started_at < $t ORDER BY started_at, id;
            """);
        cmd.Parameters.AddWithValue("$f", BoardStore.ToMs(from));
        cmd.Parameters.AddWithValue("$t", BoardStore.ToMs(to));
        var list = new List<TimeDraftHeader>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new TimeDraftHeader(
                r.GetString(0),
                r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                BoardStore.FromMs(r.GetInt64(4)),
                r.GetInt32(5)));
        }

        return list;
    }

    /// <summary>One draft with its decrypted summary, or null. Throws on a tampered or moved row.</summary>
    public async Task<TimeDraft?> GetDraftAsync(string id, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, """
            SELECT event_id, client_id, number_hash, started_at, minutes, summary_ct, created_at FROM time_drafts WHERE id = $id;
            """);
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        var client = r.IsDBNull(1) ? null : r.GetString(1);
        return new TimeDraft(
            id,
            r.GetString(0),
            client,
            r.IsDBNull(2) ? null : r.GetString(2),
            BoardStore.FromMs(r.GetInt64(3)),
            r.GetInt32(4),
            _protector.Unprotect(Binding(id, client), (byte[])r.GetValue(5)),
            BoardStore.FromMs(r.GetInt64(6)));
    }

    private static async Task<int> InsertCallAsync(SqliteConnection conn, SqliteTransaction tx, StoredCall c, CancellationToken ct)
    {
        if (c.Last4 is { } l && (l.Length is < 1 or > 4 || !l.All(char.IsAsciiDigit)))
        {
            throw new ArgumentException("last4 must be 1-4 digits.");
        }

        await using var cmd = BoardStore.Cmd(conn, tx, """
            INSERT INTO calls (event_id, client_id, number_hash, last4, direction, started_at, duration_s, origin, ingested_at)
            VALUES ($e, $c, $n, $l, $d, $s, $u, $o, $at) ON CONFLICT(event_id) DO NOTHING;
            """);
        cmd.Parameters.AddWithValue("$e", c.EventId);
        cmd.Parameters.AddWithValue("$c", (object?)c.ClientId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$n", (object?)c.NumberHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$l", (object?)c.Last4 ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$d", c.Direction.ToString().ToLowerInvariant());
        cmd.Parameters.AddWithValue("$s", BoardStore.ToMs(c.StartedAt));
        cmd.Parameters.AddWithValue("$u", Math.Max(0, c.DurationSeconds));
        cmd.Parameters.AddWithValue("$o", c.Origin.ToString().ToLowerInvariant());
        cmd.Parameters.AddWithValue("$at", BoardStore.ToMs(DateTimeOffset.UtcNow));
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static string Binding(string id, string? clientId) => "timedraft|" + id + "|" + (clientId ?? string.Empty);
}

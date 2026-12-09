namespace Board.Store;

/// <summary>A persisted client snooze. <see cref="Reason"/> is owner text and is stored encrypted.</summary>
public sealed record StoredSnooze(string ClientId, DateTimeOffset Until, string Reason, DateTimeOffset CreatedAt);

/// <summary>One snooze per client (B06d). Reasons are AES-GCM ciphertext bound to the client id.</summary>
public sealed class SnoozeRepository
{
    private readonly StoreConnectionFactory _factory;
    private readonly NoteProtector _protector;

    internal SnoozeRepository(StoreConnectionFactory factory, NoteProtector protector)
    {
        _factory = factory;
        _protector = protector;
    }

    /// <summary>Creates or replaces the client's snooze.</summary>
    public async Task SetAsync(StoredSnooze snooze, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snooze);
        ArgumentException.ThrowIfNullOrWhiteSpace(snooze.ClientId);
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, """
            INSERT INTO snoozes (client_id, until_at, reason_ct, created_at) VALUES ($c, $u, $r, $t)
            ON CONFLICT(client_id) DO UPDATE SET until_at = excluded.until_at, reason_ct = excluded.reason_ct, created_at = excluded.created_at;
            """);
        cmd.Parameters.AddWithValue("$c", snooze.ClientId);
        cmd.Parameters.AddWithValue("$u", BoardStore.ToMs(snooze.Until));
        cmd.Parameters.AddWithValue("$r", _protector.Protect(Binding(snooze.ClientId), snooze.Reason));
        cmd.Parameters.AddWithValue("$t", BoardStore.ToMs(snooze.CreatedAt));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Removes the client's snooze. Returns false when there was none.</summary>
    public async Task<bool> ClearAsync(string clientId, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, "DELETE FROM snoozes WHERE client_id = $c;");
        cmd.Parameters.AddWithValue("$c", clientId);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
    }

    /// <summary>Snoozes still running at <paramref name="asOf"/>. Expired rows stay until replaced or cleared.</summary>
    public async Task<IReadOnlyList<StoredSnooze>> ActiveAsync(DateTimeOffset asOf, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, "SELECT client_id, until_at, reason_ct, created_at FROM snoozes WHERE until_at > $a ORDER BY client_id;");
        cmd.Parameters.AddWithValue("$a", BoardStore.ToMs(asOf));
        var list = new List<StoredSnooze>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var client = r.GetString(0);
            list.Add(new StoredSnooze(client, BoardStore.FromMs(r.GetInt64(1)), _protector.Unprotect(Binding(client), (byte[])r.GetValue(2)), BoardStore.FromMs(r.GetInt64(3))));
        }

        return list;
    }

    private static string Binding(string clientId) => "snooze|" + clientId;
}

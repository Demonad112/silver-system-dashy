namespace Board.Store;

/// <summary>Small key/value state (cursors, last-run markers). Values must not contain message content.</summary>
public sealed class StateRepository
{
    private readonly StoreConnectionFactory _factory;

    internal StateRepository(StoreConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task SetAsync(string key, string value, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, """
            INSERT INTO state (key, value, updated_at) VALUES ($k, $v, $t)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at;
            """);
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.Parameters.AddWithValue("$t", BoardStore.ToMs(DateTimeOffset.UtcNow));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<string?> GetAsync(string key, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, "SELECT value FROM state WHERE key = $k;");
        cmd.Parameters.AddWithValue("$k", key);
        var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return v is string s ? s : null;
    }
}

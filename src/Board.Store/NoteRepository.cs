namespace Board.Store;

/// <summary>A persisted client note. <see cref="Text"/> is owner text and is stored encrypted.</summary>
public sealed record StoredNote(string Id, string ClientId, DateTimeOffset At, string Text);

/// <summary>Append-only client notes (B06d). Text is AES-GCM ciphertext bound to the note id and client id.</summary>
public sealed class NoteRepository
{
    private readonly StoreConnectionFactory _factory;
    private readonly NoteProtector _protector;

    internal NoteRepository(StoreConnectionFactory factory, NoteProtector protector)
    {
        _factory = factory;
        _protector = protector;
    }

    public async Task<StoredNote> AddAsync(string clientId, DateTimeOffset at, string text, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(text);
        var note = new StoredNote(Guid.NewGuid().ToString("N"), clientId, at, text);
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, "INSERT INTO notes (id, client_id, at, text_ct) VALUES ($id, $c, $at, $t);");
        cmd.Parameters.AddWithValue("$id", note.Id);
        cmd.Parameters.AddWithValue("$c", clientId);
        cmd.Parameters.AddWithValue("$at", BoardStore.ToMs(at));
        cmd.Parameters.AddWithValue("$t", _protector.Protect(Binding(note.Id, clientId), text));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return note;
    }

    /// <summary>The client's notes, newest first. Throws <see cref="System.Security.Cryptography.CryptographicException"/> on a tampered or moved row.</summary>
    public async Task<IReadOnlyList<StoredNote>> ListAsync(string clientId, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, "SELECT id, at, text_ct FROM notes WHERE client_id = $c ORDER BY at DESC, id;");
        cmd.Parameters.AddWithValue("$c", clientId);
        var list = new List<StoredNote>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var id = r.GetString(0);
            list.Add(new StoredNote(id, clientId, BoardStore.FromMs(r.GetInt64(1)), _protector.Unprotect(Binding(id, clientId), (byte[])r.GetValue(2))));
        }

        return list;
    }

    private static string Binding(string id, string clientId) => "note|" + id + "|" + clientId;
}

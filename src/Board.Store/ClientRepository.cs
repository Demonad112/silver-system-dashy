using Board.Core.Clients;
using Microsoft.Data.Sqlite;

namespace Board.Store;

public sealed class ClientRepository
{
    private readonly StoreConnectionFactory _factory;

    internal ClientRepository(StoreConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task UpsertAsync(IReadOnlyList<ClientRecord> clients, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(clients);
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var now = BoardStore.ToMs(DateTimeOffset.UtcNow);
        foreach (var c in clients)
        {
            await using var cmd = BoardStore.Cmd(conn, tx, """
                INSERT INTO clients (id, name, tier, mode, vip, updated_at) VALUES ($id, $name, $tier, $mode, $vip, $t)
                ON CONFLICT(id) DO UPDATE SET name = excluded.name, tier = excluded.tier, mode = excluded.mode, vip = excluded.vip, updated_at = excluded.updated_at;
                """);
            cmd.Parameters.AddWithValue("$id", c.Id);
            cmd.Parameters.AddWithValue("$name", c.Name);
            cmd.Parameters.AddWithValue("$tier", c.Tier.ToString());
            cmd.Parameters.AddWithValue("$mode", c.Mode.ToString());
            cmd.Parameters.AddWithValue("$vip", c.Vip ? 1 : 0);
            cmd.Parameters.AddWithValue("$t", now);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ClientRecord>> ListAsync(CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = BoardStore.Cmd(conn, null, "SELECT id, name, tier, mode, vip FROM clients ORDER BY id;");
        var list = new List<ClientRecord>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new ClientRecord(
                r.GetString(0),
                r.GetString(1),
                Enum.Parse<PrivacyTier>(r.GetString(2)),
                Enum.Parse<CollectionMode>(r.GetString(3)),
                r.GetInt32(4) != 0));
        }

        return list;
    }
}

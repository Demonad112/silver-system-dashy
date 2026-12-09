using Board.Core.Security;
using Microsoft.Data.Sqlite;

namespace Board.Store;

/// <summary>Entry point: owns the connection factory, applies migrations, hands out repositories.</summary>
public sealed class BoardStore
{
    private BoardStore(StoreConnectionFactory factory, SubjectProtector subjects, NoteProtector notes, DraftProtector drafts)
    {
        Factory = factory;
        Events = new EventRepository(factory, subjects);
        Clients = new ClientRepository(factory);
        State = new StateRepository(factory);
        Snoozes = new SnoozeRepository(factory, notes);
        Notes = new NoteRepository(factory, notes);
        Calls = new CallRepository(factory, Events, drafts);
    }

    public StoreConnectionFactory Factory { get; }

    public EventRepository Events { get; }

    public ClientRepository Clients { get; }

    public StateRepository State { get; }

    public SnoozeRepository Snoozes { get; }

    public NoteRepository Notes { get; }

    /// <summary>Call metadata and draft time entries (B07).</summary>
    public CallRepository Calls { get; }

    /// <summary>Opens (creating if needed) the encrypted store at <paramref name="path"/> and migrates it. Throws <see cref="StoreAccessException"/> on a wrong key.</summary>
    public static async Task<BoardStore> OpenAsync(string path, IKeyProvider keys, CancellationToken ct)
    {
        var factory = new StoreConnectionFactory(path, keys);
        await using (var conn = await factory.OpenAsync(ct).ConfigureAwait(false))
        {
            await Migrator.FromEmbedded().MigrateAsync(conn, ct).ConfigureAwait(false);
        }

        var master = factory.MasterKey();
        try
        {
            return new BoardStore(factory, new SubjectProtector(master), new NoteProtector(master), new DraftProtector(master));
        }
        finally
        {
            Array.Clear(master);
        }
    }

    internal static long ToMs(DateTimeOffset t) => t.ToUnixTimeMilliseconds();

    internal static DateTimeOffset FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms);

    internal static SqliteCommand Cmd(SqliteConnection c, SqliteTransaction? tx, string sql)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd;
    }
}

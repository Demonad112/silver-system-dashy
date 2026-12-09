using Microsoft.Data.Sqlite;

namespace Board.Store.Tests;

public class MigratorTests
{
    private static async Task<SqliteConnection> OpenAsync(TempStore t)
    {
        var factory = new StoreConnectionFactory(t.DbPath, TempStore.Key(1));
        return await factory.OpenAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Embedded_AppliesInitOnce_ThenIsIdempotent()
    {
        using var t = new TempStore();
        await using var conn = await OpenAsync(t);
        var migrator = Migrator.FromEmbedded();

        var first = await migrator.MigrateAsync(conn, CancellationToken.None);
        var second = await migrator.MigrateAsync(conn, CancellationToken.None);

        Assert.Contains(1, first);
        Assert.Empty(second);
    }

    [Fact]
    public async Task EditedAppliedMigration_IsRejectedByChecksum()
    {
        using var t = new TempStore();
        await using var conn = await OpenAsync(t);
        await new Migrator([Migration.Parse("0001_t_a.sql", "CREATE TABLE a (x INTEGER);")]).MigrateAsync(conn, CancellationToken.None);

        var edited = new Migrator([Migration.Parse("0001_t_a.sql", "CREATE TABLE a (x INTEGER, y INTEGER);")]);

        var ex = await Assert.ThrowsAsync<MigrationException>(() => edited.MigrateAsync(conn, CancellationToken.None));
        Assert.Contains("Checksum", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Checksum_IgnoresLineEndingDifferences()
    {
        var lf = Migration.Parse("0001_t_a.sql", "CREATE TABLE a (x INTEGER);\nSELECT 1;\n");
        var crlf = Migration.Parse("0001_t_a.sql", "CREATE TABLE a (x INTEGER);\r\nSELECT 1;\r\n");
        await Task.CompletedTask;

        Assert.Equal(lf.Checksum, crlf.Checksum);
    }

    [Fact]
    public async Task DatabaseAheadOfBuild_IsRejected()
    {
        using var t = new TempStore();
        await using var conn = await OpenAsync(t);
        await new Migrator([Migration.Parse("0001_t_a.sql", "CREATE TABLE a (x INTEGER);"), Migration.Parse("0002_t_b.sql", "CREATE TABLE b (x INTEGER);")])
            .MigrateAsync(conn, CancellationToken.None);

        var older = new Migrator([Migration.Parse("0001_t_a.sql", "CREATE TABLE a (x INTEGER);")]);

        await Assert.ThrowsAsync<MigrationException>(() => older.MigrateAsync(conn, CancellationToken.None));
    }

    [Fact]
    public async Task FailedMigration_RollsBackAndIsNotRecorded()
    {
        using var t = new TempStore();
        await using var conn = await OpenAsync(t);
        var bad = new Migrator([Migration.Parse("0001_t_bad.sql", "CREATE TABLE ok (x INTEGER); CREATE TABLE ok (x INTEGER);")]);

        await Assert.ThrowsAsync<SqliteException>(() => bad.MigrateAsync(conn, CancellationToken.None));

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT (SELECT COUNT(*) FROM schema_migrations), (SELECT COUNT(*) FROM sqlite_master WHERE name = 'ok');";
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        Assert.Equal(0, r.GetInt32(0));
        Assert.Equal(0, r.GetInt32(1));
    }

    [Theory]
    [InlineData("1_init.sql")]
    [InlineData("0001-init.sql")]
    [InlineData("0001_Init.sql")]
    [InlineData("0001_init.txt")]
    public void BadFileNames_AreRejected(string name)
    {
        Assert.Throws<MigrationException>(() => Migration.Parse(name, "SELECT 1;"));
    }

    [Fact]
    public void DuplicateVersions_AreRejected()
    {
        Assert.Throws<MigrationException>(() => new Migrator([Migration.Parse("0001_a_x.sql", "SELECT 1;"), Migration.Parse("0001_b_y.sql", "SELECT 2;")]));
    }

    [Fact]
    public async Task Schema_HasNoBodyOrAttachmentColumns()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await using var conn = await store.Factory.OpenAsync(CancellationToken.None);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT m.name || '.' || p.name FROM sqlite_master m JOIN pragma_table_info(m.name) p WHERE m.type = 'table';";
        var cols = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            cols.Add(r.GetString(0));
        }

        Assert.DoesNotContain(cols, c => new[] { "body", "attachment", "html", "content", "raw" }.Any(f => c.Contains(f, StringComparison.OrdinalIgnoreCase)));
        Assert.Contains("events.subject_ct", cols);
    }
}

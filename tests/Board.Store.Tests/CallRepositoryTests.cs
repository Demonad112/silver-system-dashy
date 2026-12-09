using System.Text;
using Board.Core.Calls;
using Board.Core.Events;
using Microsoft.Data.Sqlite;

namespace Board.Store.Tests;

public class CallRepositoryTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    private static Event CallEvent(string id, string? client = "acme") =>
        new(new Pointer("call-manual", id).EventId(Source.Call), At, Source.Call, Kind.Call, client, null, "Outgoing call, 12 min", new Pointer("call-manual", id), "numhash", 0);

    private static StoredCall Call(Event e, CallOrigin origin = CallOrigin.Manual) =>
        new(e.Id, e.ClientId, "numhash", "0123", CallDirection.Outgoing, At, 720, origin);

    [Fact]
    public async Task Migration_0300_creates_calls_and_time_drafts_without_a_raw_number_column()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await using var conn = await store.Factory.OpenAsync(CancellationToken.None);
        var columns = new List<string>();
        foreach (var table in new[] { "calls", "time_drafts" })
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT name FROM pragma_table_info('{table}');";
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                columns.Add(r.GetString(0));
            }
        }

        Assert.Contains("number_hash", columns);
        Assert.Contains("last4", columns);
        Assert.DoesNotContain(columns, c => c is "number" or "phone" or "contact_name" or "summary");

        await using var v = conn.CreateCommand();
        v.CommandText = "SELECT COUNT(*) FROM schema_migrations WHERE version = 300;";
        Assert.Equal(1L, (long)(await v.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Record_is_idempotent_by_event_id()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        var e = CallEvent("a");

        Assert.Equal(1, await store.Calls.RecordAsync([Call(e, CallOrigin.Xml)], CancellationToken.None));
        Assert.Equal(0, await store.Calls.RecordAsync([Call(e, CallOrigin.Xml)], CancellationToken.None));
        Assert.Equal(1L, await store.Calls.CountAsync(CancellationToken.None));
        var stored = Assert.Single(await store.Calls.ListAsync(At.AddDays(-1), 10, CancellationToken.None));
        Assert.Equal(Call(e, CallOrigin.Xml), stored);
    }

    [Fact]
    public async Task Last4_must_be_digits_only()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        var e = CallEvent("a");

        await Assert.ThrowsAsync<ArgumentException>(() => store.Calls.RecordAsync([Call(e) with { Last4 = "55501234" }], CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => store.Calls.RecordAsync([Call(e) with { Last4 = "12a4" }], CancellationToken.None));
    }

    [Fact]
    public async Task Quick_log_saves_event_call_and_draft_together_and_the_summary_is_ciphertext()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        var e = CallEvent("q1");
        var draft = new TimeDraft("d1", e.Id, "acme", "numhash", At, 12, "ZZ-DRAFT-SUMMARY-MARKER reset VPN", At.AddMinutes(12));

        await store.Calls.SaveQuickLogAsync(e, Call(e), draft, CancellationToken.None);

        Assert.NotNull(await store.Events.GetAsync(e.Id, CancellationToken.None));
        Assert.Equal(draft, await store.Calls.GetDraftAsync("d1", CancellationToken.None));
        var header = Assert.Single(await store.Calls.ListDraftsAsync(At.AddHours(-1), At.AddHours(1), CancellationToken.None));
        Assert.Equal(new TimeDraftHeader("d1", e.Id, "acme", "numhash", At, 12), header);

        await using var conn = await store.Factory.OpenAsync(CancellationToken.None);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT summary_ct FROM time_drafts;";
        var blob = (byte[])(await cmd.ExecuteScalarAsync())!;
        Assert.DoesNotContain("ZZ-DRAFT-SUMMARY-MARKER", Encoding.UTF8.GetString(blob), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Quick_log_rolls_back_when_the_draft_insert_fails()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        var e = CallEvent("q2");
        var bad = new TimeDraft("d2", e.Id, "acme", null, At, 0, "minutes out of range", At); // CHECK minutes BETWEEN 1 AND 1440

        await Assert.ThrowsAsync<SqliteException>(() => store.Calls.SaveQuickLogAsync(e, Call(e), bad, CancellationToken.None));

        Assert.Null(await store.Events.GetAsync(e.Id, CancellationToken.None));
        Assert.Equal(0L, await store.Calls.CountAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_draft_moved_to_another_row_fails_to_decrypt()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        var a = CallEvent("m1");
        var b = CallEvent("m2", "bir");
        await store.Calls.SaveQuickLogAsync(a, Call(a), new TimeDraft("da", a.Id, "acme", null, At, 5, "first", At), CancellationToken.None);
        await store.Calls.SaveQuickLogAsync(b, Call(b), new TimeDraft("db", b.Id, "bir", null, At, 5, "second", At), CancellationToken.None);

        await using (var conn = await store.Factory.OpenAsync(CancellationToken.None))
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE time_drafts SET summary_ct = (SELECT summary_ct FROM time_drafts WHERE id = 'da') WHERE id = 'db';";
            await cmd.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => store.Calls.GetDraftAsync("db", CancellationToken.None));
    }
}

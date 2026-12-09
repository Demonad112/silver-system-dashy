using System.Security.Cryptography;
using System.Text;

namespace Board.Store.Tests;

public class SnoozeNoteTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Snooze_RoundTrips_AndSetReplacesPerClient()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);

        await store.Snoozes.SetAsync(new StoredSnooze("acme", At.AddHours(4), "Waiting on ISP", At), CancellationToken.None);
        await store.Snoozes.SetAsync(new StoredSnooze("acme", At.AddHours(24), "Owner away", At.AddMinutes(1)), CancellationToken.None);
        await store.Snoozes.SetAsync(new StoredSnooze("bir", At.AddHours(1), "Short one", At), CancellationToken.None);

        var active = await store.Snoozes.ActiveAsync(At, CancellationToken.None);
        Assert.Equal(2, active.Count);
        var acme = Assert.Single(active, s => s.ClientId == "acme");
        Assert.Equal(new StoredSnooze("acme", At.AddHours(24), "Owner away", At.AddMinutes(1)), acme);
    }

    [Fact]
    public async Task Snooze_ActiveExcludesExpired_AndClearRemoves()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await store.Snoozes.SetAsync(new StoredSnooze("acme", At.AddHours(1), "Short one", At), CancellationToken.None);
        await store.Snoozes.SetAsync(new StoredSnooze("bir", At.AddHours(24), "Long one", At), CancellationToken.None);

        Assert.Equal(["bir"], (await store.Snoozes.ActiveAsync(At.AddHours(2), CancellationToken.None)).Select(s => s.ClientId));
        Assert.True(await store.Snoozes.ClearAsync("bir", CancellationToken.None));
        Assert.False(await store.Snoozes.ClearAsync("bir", CancellationToken.None));
        Assert.Equal(["acme"], (await store.Snoozes.ActiveAsync(At, CancellationToken.None)).Select(s => s.ClientId));
    }

    [Fact]
    public async Task Note_RoundTrips_NewestFirst_PerClient()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await store.Notes.AddAsync("acme", At, "first", CancellationToken.None);
        await store.Notes.AddAsync("acme", At.AddMinutes(5), "second", CancellationToken.None);
        await store.Notes.AddAsync("bir", At, "other", CancellationToken.None);

        var notes = await store.Notes.ListAsync("acme", CancellationToken.None);
        Assert.Equal(["second", "first"], notes.Select(n => n.Text));
        Assert.All(notes, n => Assert.Equal("acme", n.ClientId));
        Assert.Equal(At.AddMinutes(5), notes[0].At);
        Assert.Equal(["other"], (await store.Notes.ListAsync("bir", CancellationToken.None)).Select(n => n.Text));
        Assert.Empty(await store.Notes.ListAsync("nobody", CancellationToken.None));
    }

    [Fact]
    public async Task SnoozesAndNotes_SurviveRestart()
    {
        using var t = new TempStore();
        var first = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await first.Snoozes.SetAsync(new StoredSnooze("acme", At.AddHours(72), "Holiday shutdown", At), CancellationToken.None);
        await first.Notes.AddAsync("acme", At, "Router replaced 2026-11", CancellationToken.None);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var reopened = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);

        Assert.Equal("Holiday shutdown", Assert.Single(await reopened.Snoozes.ActiveAsync(At, CancellationToken.None)).Reason);
        Assert.Equal("Router replaced 2026-11", Assert.Single(await reopened.Notes.ListAsync("acme", CancellationToken.None)).Text);
    }

    [Fact]
    public async Task WrongKey_FailsClosed_WithNotesStored()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await store.Notes.AddAsync("acme", At, "secret note", CancellationToken.None);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        await Assert.ThrowsAsync<StoreAccessException>(() => BoardStore.OpenAsync(t.DbPath, TempStore.Key(2), CancellationToken.None));
    }

    [Fact]
    public async Task NoteAndSnoozeReason_NeverAppearAsPlaintextOnDisk()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await store.Notes.AddAsync("acme", At, "ZZ-UNIQUE-NOTE-MARKER", CancellationToken.None);
        await store.Snoozes.SetAsync(new StoredSnooze("acme", At.AddHours(4), "ZZ-UNIQUE-REASON-MARKER", At), CancellationToken.None);

        foreach (var file in Directory.EnumerateFiles(t.Dir))
        {
            await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var ms = new MemoryStream();
            await fs.CopyToAsync(ms);
            var bytes = ms.ToArray();
            foreach (var marker in new[] { "ZZ-UNIQUE-NOTE-MARKER", "ZZ-UNIQUE-REASON-MARKER" })
            {
                Assert.DoesNotContain(marker, Encoding.Latin1.GetString(bytes), StringComparison.Ordinal);
                Assert.DoesNotContain(marker, Encoding.Unicode.GetString(bytes), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task NoteColumn_IsCiphertextEvenWithCorrectKey()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await store.Notes.AddAsync("acme", At, "plain note", CancellationToken.None);

        await using var conn = await store.Factory.OpenAsync(CancellationToken.None);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT text_ct FROM notes;";
        var blob = (byte[])(await cmd.ExecuteScalarAsync())!;

        Assert.DoesNotContain("plain note", Encoding.UTF8.GetString(blob), StringComparison.Ordinal);
        Assert.Equal(12 + 16 + Encoding.UTF8.GetByteCount("plain note"), blob.Length);
    }

    [Fact]
    public async Task NoteMovedToAnotherClient_FailsToDecrypt()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await store.Notes.AddAsync("acme", At, "belongs to acme", CancellationToken.None);

        await using (var conn = await store.Factory.OpenAsync(CancellationToken.None))
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE notes SET client_id = 'bir';";
            await cmd.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAnyAsync<CryptographicException>(() => store.Notes.ListAsync("bir", CancellationToken.None));
    }

    [Fact]
    public void FieldProtector_KeysAreDomainSeparated()
    {
        var key = new byte[Board.Core.Security.IKeyProvider.KeyLength];
        var subject = new SubjectProtector(key);
        var note = new NoteProtector(key);
        var blob = subject.Protect("same-id", "hello");

        Assert.Equal("hello", subject.Unprotect("same-id", blob));
        Assert.ThrowsAny<CryptographicException>(() => note.Unprotect("same-id", blob));
    }
}

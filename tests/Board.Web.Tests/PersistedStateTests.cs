using System.Net;
using Board.Core.Security;
using Board.Shell;
using Board.Store;
using Board.Web.Model;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Web.Tests;

/// <summary>B06d: live-mode snoozes and notes go through the encrypted store and survive a restart.</summary>
public sealed class PersistedStateTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "board-b06d-state-" + Guid.NewGuid().ToString("N"));
    private readonly IKeyProvider key = new StaticKeyProvider(Enumerable.Repeat((byte)7, IKeyProvider.KeyLength).ToArray());

    public PersistedStateTests() => Directory.CreateDirectory(dir);

    private string DbPath => Path.Combine(dir, "board.db");

    [Fact]
    public async Task Snooze_and_note_survive_a_restart()
    {
        await using (var h = await StartAsync())
        {
            Assert.Equal(HttpStatusCode.Redirect, (await h.PostFormAsync("/clients/ald/snooze", new Dictionary<string, string> { ["hours"] = "24", ["reason"] = "Waiting on ISP" })).StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, (await h.PostFormAsync("/clients/ald/notes", new Dictionary<string, string> { ["text"] = "Router swapped last week" })).StatusCode);
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        await using var after = await StartAsync();
        var ranked = await after.Client.GetStringAsync("/");
        Assert.Contains("Snoozed (", ranked, StringComparison.Ordinal);
        Assert.Contains("Waiting on ISP", ranked, StringComparison.Ordinal);
        Assert.Contains("Router swapped last week", await after.Client.GetStringAsync("/clients/ald"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_is_persisted_when_audit_fails()
    {
        await using (var h = await StartAsync())
        {
            h.Audit.FailAppends = true;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await h.PostFormAsync("/clients/ald/snooze", new Dictionary<string, string> { ["hours"] = "4", ["reason"] = "Waiting on ISP" })).StatusCode);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await h.PostFormAsync("/clients/ald/notes", new Dictionary<string, string> { ["text"] = "should not stick" })).StatusCode);
        }

        var store = await BoardStore.OpenAsync(DbPath, key, CancellationToken.None);
        Assert.Empty(await store.Snoozes.ActiveAsync(TestData.AsOf, CancellationToken.None));
        Assert.Empty(await store.Notes.ListAsync("ald", CancellationToken.None));
    }

    [Fact]
    public async Task Unsnooze_clears_the_stored_snooze()
    {
        await using var h = await StartAsync();
        await h.PostFormAsync("/clients/ald/snooze", new Dictionary<string, string> { ["hours"] = "4", ["reason"] = "Waiting on ISP" });
        await h.PostFormAsync("/clients/ald/unsnooze");

        var store = await BoardStore.OpenAsync(DbPath, key, CancellationToken.None);
        Assert.Empty(await store.Snoozes.ActiveAsync(TestData.AsOf, CancellationToken.None));
        Assert.Equal(["snooze", "unsnooze"], h.Audit.Records.Where(r => r.Action.Contains("snooze", StringComparison.Ordinal)).Select(r => r.Action));
    }

    [Fact]
    public async Task Live_ui_registration_uses_the_store_and_demo_keeps_memory()
    {
        var store = await BoardStore.OpenAsync(DbPath, key, CancellationToken.None);
        var live = new ServiceCollection();
        live.AddPersistedBoardState(store);
        live.AddBoardWeb();
        await using var liveProvider = live.BuildServiceProvider();
        Assert.IsType<StoreSnoozeStore>(liveProvider.GetRequiredService<ISnoozeStore>());
        Assert.IsType<StoreNoteStore>(liveProvider.GetRequiredService<INoteStore>());

        var demo = new ServiceCollection();
        demo.AddBoardWeb();
        await using var demoProvider = demo.BuildServiceProvider();
        Assert.IsType<SnoozeStore>(demoProvider.GetRequiredService<ISnoozeStore>());
        Assert.IsType<NoteStore>(demoProvider.GetRequiredService<INoteStore>());
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // best-effort temp cleanup (Windows may hold WAL handles briefly)
        }
    }

    private async Task<WebHarness> StartAsync()
    {
        var store = await BoardStore.OpenAsync(DbPath, key, CancellationToken.None);
        return await WebHarness.StartAsync(configure: s => s.AddPersistedBoardState(store));
    }
}

/// <summary>B06d: the live unmatched-mail source reads the store and decrypts a subject only when asked.</summary>
public sealed class StoreUnmatchedMailTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "board-b06d-unmatched-" + Guid.NewGuid().ToString("N"));

    public StoreUnmatchedMailTests() => Directory.CreateDirectory(dir);

    [Fact]
    public async Task Store_backed_source_lists_unmatched_mail_and_reveals_the_subject_audited()
    {
        var store = await BoardStore.OpenAsync(Path.Combine(dir, "board.db"), new StaticKeyProvider(Enumerable.Repeat((byte)9, IKeyProvider.KeyLength).ToArray()), CancellationToken.None);
        var pointer = new Board.Core.Events.Pointer("mail-msgid", "<u1.synthetic@stranger.example>");
        var id = pointer.EventId(Board.Core.Events.Source.Mail);
        await store.Events.UpsertAsync(
            [
                new Board.Core.Events.Event(id, TestData.AsOf.AddHours(-1), Board.Core.Events.Source.Mail, Board.Core.Events.Kind.Message, null, null, "Quote request from a new prospect", pointer, "h", 0),
                Matched(TestData.AsOf.AddHours(-1)),
            ],
            CancellationToken.None);
        await using var h = await WebHarness.StartAsync(configure: s => s.AddSingleton<IUnmatchedMailSource>(new StoreUnmatchedMailSource(store)));

        Assert.Contains("Unmatched mail (last 30 days): 1</a>", await h.Client.GetStringAsync("/"), StringComparison.Ordinal);
        var list = await h.Client.GetStringAsync("/unmatched");
        Assert.Contains("&lt;u1.synthetic@stranger.example&gt;", list, StringComparison.Ordinal);
        Assert.DoesNotContain("Quote request", list, StringComparison.Ordinal);

        Assert.Contains("Quote request from a new prospect", await h.Client.GetStringAsync($"/unmatched/{id}"), StringComparison.Ordinal);
        Assert.Contains(h.Audit.Records, r => r.Action == "view" && r.Subject == "mail.subject" && r.Detail == $"event={id}");

        var matchedId = Matched(TestData.AsOf).Id;
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.GetAsync($"/unmatched/{matchedId}")).StatusCode);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // best-effort temp cleanup (Windows may hold WAL handles briefly)
        }
    }

    private static Board.Core.Events.Event Matched(DateTimeOffset at)
    {
        var p = new Board.Core.Events.Pointer("mail-msgid", "<m1.synthetic@alder.example>");
        return new(p.EventId(Board.Core.Events.Source.Mail), at, Board.Core.Events.Source.Mail, Board.Core.Events.Kind.Message, "ald", null, "Matched subject", p, "h", 0);
    }
}

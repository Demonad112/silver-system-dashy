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

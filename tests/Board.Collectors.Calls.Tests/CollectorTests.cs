using System.Text;
using Board.Core.Events;
using Board.Platform.Collectors;
using Board.Platform.Secrets;

namespace Board.Collectors.Calls.Tests;

public class CollectorTests
{
    private static CollectorContext Ctx => new([], Fixtures.Now);

    private static async Task<(Board.Store.BoardStore Store, CallFolderCollector Collector)> SetupAsync(TempDir dir, string folder)
    {
        var store = await Fixtures.StoreAsync(dir);
        var collector = new CallFolderCollector(
            folder,
            Fixtures.Factory(new InMemorySecretStore()),
            TimeSpan.FromDays(30),
            async (calls, ct) => await store.Calls.RecordAsync(calls, ct),
            async (id, ct) => await store.Events.GetAsync(id, ct) is not null);
        return (store, collector);
    }

    private static string Folder(TempDir dir, params string[] fixtures)
    {
        var folder = Path.Combine(dir.Path, "phone");
        Directory.CreateDirectory(folder);
        foreach (var f in fixtures)
        {
            File.Copy(Repo.Calls(f), Path.Combine(folder, f), overwrite: true);
        }

        return folder;
    }

    [Fact]
    public async Task Imports_the_window_matches_clients_and_reimport_adds_nothing()
    {
        using var dir = new TempDir();
        var folder = Folder(dir, "sms-backup-calls.xml");
        var (store, collector) = await SetupAsync(dir, folder);

        var events = await collector.CollectAsync(Ctx, CancellationToken.None);
        await store.Events.UpsertAsync(events, CancellationToken.None);

        Assert.Equal(10, events.Count); // the 45-day-old call is outside window_days
        Assert.All(events, e => Assert.Equal((Source.Call, Kind.Call), (e.Source, e.Kind)));
        Assert.Equal(7, events.Count(e => e.ClientId is not null));
        Assert.Equal(10L, await store.Calls.CountAsync(CancellationToken.None));
        Assert.Equal(new CallRunStats(1, 10, 7, 0, 0), collector.LastRun);

        // Same file again (unchanged: skipped as seen) and a copy under another name (re-read): no new rows either way.
        Assert.Empty(await collector.CollectAsync(Ctx, CancellationToken.None));
        File.Copy(Repo.Calls("sms-backup-calls.xml"), Path.Combine(folder, "calls-copy.xml"));
        var again = await collector.CollectAsync(Ctx, CancellationToken.None);
        await store.Events.UpsertAsync(again, CancellationToken.None);
        Assert.Equal(events.Select(e => e.Id).Order(), again.Select(e => e.Id).Order());
        Assert.Equal(10L, await store.Events.CountAsync(CancellationToken.None));
        Assert.Equal(10L, await store.Calls.CountAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_newer_app_export_with_unknown_fields_adds_only_the_new_call()
    {
        using var dir = new TempDir();
        var folder = Folder(dir, "sms-backup-calls.xml");
        var (store, collector) = await SetupAsync(dir, folder);
        await store.Events.UpsertAsync(await collector.CollectAsync(Ctx, CancellationToken.None), CancellationToken.None);

        File.Copy(Repo.Calls("sms-backup-calls-newer-app.xml"), Path.Combine(folder, "sms-backup-calls-newer-app.xml"));
        await store.Events.UpsertAsync(await collector.CollectAsync(Ctx, CancellationToken.None), CancellationToken.None);

        Assert.Equal(11L, await store.Events.CountAsync(CancellationToken.None));
        Assert.Equal(11L, await store.Calls.CountAsync(CancellationToken.None));
        Assert.Equal(1, collector.LastRun.SkippedElements);
    }

    [Fact]
    public async Task Bad_files_are_skipped_and_counted()
    {
        using var dir = new TempDir();
        var folder = Folder(dir, "truncated.xml", "sms-backup-messages.xml", "sms-backup-calls.xml");
        var (_, collector) = await SetupAsync(dir, folder);

        var events = await collector.CollectAsync(Ctx, CancellationToken.None);

        Assert.Equal(10, events.Count);
        Assert.Equal(2, collector.LastRun.SkippedFiles);
    }

    [Fact]
    public async Task A_file_is_read_again_when_its_events_were_not_persisted()
    {
        using var dir = new TempDir();
        var folder = Folder(dir, "sms-backup-calls.xml");
        var (_, collector) = await SetupAsync(dir, folder);

        Assert.Equal(10, (await collector.CollectAsync(Ctx, CancellationToken.None)).Count); // host failed to persist
        Assert.Equal(10, (await collector.CollectAsync(Ctx, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task Missing_folder_is_an_error_the_host_can_report()
    {
        using var dir = new TempDir();
        var (_, collector) = await SetupAsync(dir, Path.Combine(dir.Path, "nope"));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => collector.CollectAsync(Ctx, CancellationToken.None));
    }

    [Fact]
    public async Task No_raw_number_or_contact_name_reaches_any_file_in_the_data_directory()
    {
        using var dir = new TempDir();
        var folder = Folder(dir, "sms-backup-calls.xml", "sms-backup-calls-newer-app.xml");
        var (store, collector) = await SetupAsync(dir, folder);
        await store.Events.UpsertAsync(await collector.CollectAsync(Ctx, CancellationToken.None), CancellationToken.None);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        string[] markers = ["4035550100", "5550100", "555-0150", "5875550150", "Synthetic Owner", "Synthetic Office"];
        foreach (var file in Directory.EnumerateFiles(dir.Path).Where(f => !f.StartsWith(folder, StringComparison.Ordinal)))
        {
            var bytes = await File.ReadAllBytesAsync(file);
            foreach (var m in markers)
            {
                Assert.DoesNotContain(m, Encoding.Latin1.GetString(bytes), StringComparison.Ordinal);
                Assert.DoesNotContain(m, Encoding.Unicode.GetString(bytes), StringComparison.Ordinal);
            }
        }

        // With the key, the store holds hashes and last-4 only.
        var stored = await store.Calls.ListAsync(Fixtures.Now.AddDays(-30), 100, CancellationToken.None);
        Assert.All(stored, c => Assert.True(c.Last4 is null || c.Last4.Length == 4));
        Assert.All(stored, c => Assert.True(c.NumberHash is null || c.NumberHash.Length == 32));
    }
}

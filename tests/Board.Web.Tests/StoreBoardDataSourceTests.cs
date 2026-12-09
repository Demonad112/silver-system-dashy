using Board.Core.Clients;
using Board.Core.Events;
using Board.Core.Security;
using Board.Rules.Model;
using Board.Rules.Scoring;
using Board.Shell;
using Board.Store;

namespace Board.Web.Tests;

/// <summary>Live data source: one store query per refresh, and the audit de-dup set stays bounded.</summary>
public sealed class StoreBoardDataSourceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Loads_every_known_client_in_one_pass_and_skips_unassigned_or_unknown_events()
    {
        await using var fx = await Fixture.CreateAsync();
        await fx.Store.Events.UpsertAsync(
            [
                Make("a1", "acme", Now.AddHours(-1)),
                Make("b1", "birch", Now.AddHours(-2)),
                Make("loose", null, Now.AddHours(-3)),
                Make("ghost", "not-configured", Now.AddHours(-4)),
            ],
            CancellationToken.None);

        var data = await fx.Source.LoadAsync(Now, CancellationToken.None);

        Assert.Equal(["a1", "b1"], data.Events.Select(e => e.Event.Pointer.Id).Order(StringComparer.Ordinal));
        Assert.Equal(2, fx.Observer.Count);
    }

    [Fact]
    public async Task Reloads_do_not_re_audit_and_aged_out_keys_are_dropped()
    {
        await using var fx = await Fixture.CreateAsync();
        await fx.Store.Events.UpsertAsync([Make("a1", "acme", Now.AddDays(-1)), Make("b1", "birch", Now.AddDays(-20))], CancellationToken.None);

        await fx.Source.LoadAsync(Now, CancellationToken.None);
        await fx.Source.LoadAsync(Now, CancellationToken.None);
        Assert.Equal(2, fx.Observer.Count);
        Assert.Equal(2, fx.Source.AuditedKeyCount);

        // b1 leaves the 30-day window: its key goes, a1 stays audited and is not classified under audit again.
        await fx.Source.LoadAsync(Now.AddDays(15), CancellationToken.None);
        Assert.Equal(2, fx.Observer.Count);
        Assert.Equal(1, fx.Source.AuditedKeyCount);

        // Everything aged out: nothing is held.
        await fx.Source.LoadAsync(Now.AddDays(60), CancellationToken.None);
        Assert.Equal(0, fx.Source.AuditedKeyCount);
    }

    private static Event Make(string pointerId, string? client, DateTimeOffset at)
    {
        var pointer = new Pointer("test", pointerId);
        return new Event(pointer.EventId(Source.Datto), at, Source.Datto, Kind.Alert, client, "SRV-01", "Server down at the shop", pointer, null, 50);
    }

    private sealed class CountingObserver : IClassificationObserver
    {
        public int Count { get; private set; }

        public void OnClassified(Event ev, Classification classification) => Count++;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _dir;

        private Fixture(string dir, BoardStore store, CountingObserver observer, StoreBoardDataSource source)
        {
            _dir = dir;
            Store = store;
            Observer = observer;
            Source = source;
        }

        public BoardStore Store { get; }

        public CountingObserver Observer { get; }

        public StoreBoardDataSource Source { get; }

        public static async Task<Fixture> CreateAsync()
        {
            var dir = Path.Combine(Path.GetTempPath(), "board-live-src-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var key = new StaticKeyProvider(Enumerable.Repeat((byte)7, IKeyProvider.KeyLength).ToArray());
            var store = await BoardStore.OpenAsync(Path.Combine(dir, "board.db"), key, CancellationToken.None);
            await store.Clients.UpsertAsync(
                [
                    new ClientRecord("acme", "Acme Plumbing", PrivacyTier.Standard, CollectionMode.Api, false),
                    new ClientRecord("birch", "Birch Electric", PrivacyTier.Standard, CollectionMode.Api, false),
                ],
                CancellationToken.None);
            var observer = new CountingObserver();
            var source = new StoreBoardDataSource(store, [], Path.Combine(FindRepo(), "rules", "default"), observer, null);
            return new Fixture(dir, store, observer, source);
        }

        public ValueTask DisposeAsync()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(_dir, recursive: true);
            }
            catch (IOException)
            {
                // best-effort temp cleanup (Windows may hold WAL handles briefly)
            }

            return ValueTask.CompletedTask;
        }

        private static string FindRepo()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d is not null && !File.Exists(Path.Combine(d.FullName, "Board.sln")))
            {
                d = d.Parent;
            }

            return d?.FullName ?? throw new InvalidOperationException("repo root not found");
        }
    }
}

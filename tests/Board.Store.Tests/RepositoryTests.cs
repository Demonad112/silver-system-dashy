using Board.Core.Clients;
using Board.Core.Events;

namespace Board.Store.Tests;

public class RepositoryTests
{
    private static async Task<(TempStore Temp, BoardStore Store)> NewAsync()
    {
        var t = new TempStore();
        return (t, await BoardStore.OpenAsync(t.DbPath, TempStore.Key(7), CancellationToken.None));
    }

    [Fact]
    public async Task Event_RoundTrips()
    {
        var (t, store) = await NewAsync();
        using var _ = t;
        var e = Samples.Make("e1", subject: "Printer offline – café");

        await store.Events.UpsertAsync([e], CancellationToken.None);
        var got = await store.Events.GetAsync(e.Id, CancellationToken.None);

        Assert.Equal(e, got);
    }

    [Fact]
    public async Task Upsert_IsIdempotentAndUpdates()
    {
        var (t, store) = await NewAsync();
        using var _ = t;
        var e = Samples.Make("e1", urgency: 10);

        await store.Events.UpsertAsync([e], CancellationToken.None);
        await store.Events.UpsertAsync([e with { UrgencyHint = 90 }], CancellationToken.None);

        Assert.Equal(1, await store.Events.CountAsync(CancellationToken.None));
        Assert.Equal(90, (await store.Events.GetAsync(e.Id, CancellationToken.None))!.UrgencyHint);
    }

    [Fact]
    public async Task NullableFields_RoundTripAsNull()
    {
        var (t, store) = await NewAsync();
        using var _ = t;
        var e = Samples.Make("e1", client: null) with { DeviceKey = null, SenderHash = null };

        await store.Events.UpsertAsync([e], CancellationToken.None);

        Assert.Equal(e, await store.Events.GetAsync(e.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Get_Missing_ReturnsNull()
    {
        var (t, store) = await NewAsync();
        using var _ = t;

        Assert.Null(await store.Events.GetAsync("nope", CancellationToken.None));
    }

    [Fact]
    public async Task ListByClient_FiltersAndOrdersNewestFirst()
    {
        var (t, store) = await NewAsync();
        using var _ = t;
        var day = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        await store.Events.UpsertAsync(
            [
                Samples.Make("old", at: day.AddDays(-10)),
                Samples.Make("a", at: day),
                Samples.Make("b", at: day.AddHours(1)),
                Samples.Make("other", client: "zed", at: day),
            ],
            CancellationToken.None);

        var list = await store.Events.ListByClientAsync("acme", day.AddDays(-1), CancellationToken.None);

        Assert.Equal(["b", "a"], list.Select(e => e.Pointer.Id));
    }

    [Fact]
    public async Task ListAssignedSince_ReturnsEveryClientInOneQuery_NewestFirst_SkipsUnassigned()
    {
        var (t, store) = await NewAsync();
        using var _ = t;
        var day = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        await store.Events.UpsertAsync(
            [
                Samples.Make("old", at: day.AddDays(-10)),
                Samples.Make("a", at: day),
                Samples.Make("z", client: "zed", at: day.AddHours(2)),
                Samples.Make("b", at: day.AddHours(1)),
                Samples.Make("loose", client: null, at: day.AddHours(3)),
            ],
            CancellationToken.None);

        var list = await store.Events.ListAssignedSinceAsync(day.AddDays(-1), CancellationToken.None);

        Assert.Equal(["z", "b", "a"], list.Select(e => e.Pointer.Id));
    }

    [Fact]
    public async Task RankedInputs_AggregatesPerClient()
    {
        var (t, store) = await NewAsync();
        using var _ = t;
        var day = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        await store.Events.UpsertAsync(
            [
                Samples.Make("a1", client: "acme", kind: Kind.Alert, urgency: 80, at: day),
                Samples.Make("a2", client: "acme", kind: Kind.Message, urgency: 10, at: day.AddHours(2)),
                Samples.Make("z1", client: "zed", kind: Kind.Message, urgency: 20, at: day),
                Samples.Make("n1", client: null, at: day),
                Samples.Make("old", client: "zed", at: day.AddDays(-40)),
            ],
            CancellationToken.None);

        var ranked = await store.Events.RankedInputsAsync(day.AddDays(-1), CancellationToken.None);

        Assert.Equal(["acme", "zed"], ranked.Select(r => r.ClientId));
        var acme = ranked[0];
        Assert.Equal(2, acme.EventCount);
        Assert.Equal(1, acme.AlertCount);
        Assert.Equal(80, acme.MaxUrgencyHint);
        Assert.Equal(day.AddHours(2), acme.LatestAt);
    }

    [Fact]
    public async Task Clients_RoundTripAndUpdate()
    {
        var (t, store) = await NewAsync();
        using var _ = t;
        var a = new ClientRecord("acme", "Acme", PrivacyTier.Standard, CollectionMode.Api, false);

        await store.Clients.UpsertAsync([a, new ClientRecord("zed", "Zed", PrivacyTier.Strict, CollectionMode.MailOnly, true)], CancellationToken.None);
        await store.Clients.UpsertAsync([a with { Name = "Acme Renamed" }], CancellationToken.None);
        var list = await store.Clients.ListAsync(CancellationToken.None);

        Assert.Equal(2, list.Count);
        Assert.Equal("Acme Renamed", list[0].Name);
        Assert.Equal(new ClientRecord("zed", "Zed", PrivacyTier.Strict, CollectionMode.MailOnly, true), list[1]);
    }

    [Fact]
    public async Task State_SetGetOverwrite()
    {
        var (t, store) = await NewAsync();
        using var _ = t;

        Assert.Null(await store.State.GetAsync("cursor", CancellationToken.None));
        await store.State.SetAsync("cursor", "1", CancellationToken.None);
        await store.State.SetAsync("cursor", "2", CancellationToken.None);

        Assert.Equal("2", await store.State.GetAsync("cursor", CancellationToken.None));
    }

    [Fact]
    public async Task Reopen_PersistsData()
    {
        var (t, store) = await NewAsync();
        using var _ = t;
        await store.Events.UpsertAsync([Samples.Make("e1")], CancellationToken.None);

        var reopened = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(7), CancellationToken.None);

        Assert.Equal(1, await reopened.Events.CountAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Rollup_FollowsEventMovedToAnotherClientAndHour()
    {
        var (t, store) = await NewAsync();
        using var _ = t;
        var at = new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.Zero);
        var e = Samples.Make("e1", client: "acme", urgency: 90, at: at);
        await store.Events.UpsertAsync([e], CancellationToken.None);

        await store.Events.UpsertAsync([e with { ClientId = "zed", At = at.AddHours(5), UrgencyHint = 5 }], CancellationToken.None);
        var ranked = await store.Events.RankedInputsAsync(at.AddDays(-1), CancellationToken.None);

        Assert.Equal(["zed"], ranked.Select(r => r.ClientId));
        Assert.Equal(5, ranked[0].MaxUrgencyHint);
    }

    [Fact]
    public async Task Rollup_IncrementalMatchesRebuild_AndHandlesUnalignedWindow()
    {
        var (t, store) = await NewAsync();
        using var _ = t;
        var t0 = new DateTimeOffset(2026, 12, 1, 10, 15, 0, TimeSpan.Zero);
        await store.Events.UpsertAsync(
            Enumerable.Range(0, 40).Select(i => Samples.Make("p" + i, client: i % 3 == 0 ? "acme" : "zed", kind: i % 5 == 0 ? Kind.Alert : Kind.Message, urgency: i, at: t0.AddMinutes(i * 17))).ToList(),
            CancellationToken.None);
        var since = t0.AddMinutes(100);

        var incremental = await store.Events.RankedInputsAsync(since, CancellationToken.None);
        await store.Events.RebuildRollupAsync(CancellationToken.None);
        var rebuilt = await store.Events.RankedInputsAsync(since, CancellationToken.None);

        Assert.Equal(rebuilt, incremental);
        var expected = Enumerable.Range(0, 40).Where(i => t0.AddMinutes(i * 17) >= since).ToList();
        Assert.Equal(expected.Count, incremental.Sum(r => r.EventCount));
    }
}

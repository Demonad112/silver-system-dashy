using Board.Core.Events;

namespace Board.Store.Tests;

/// <summary>B06d: unmatched mail (mail events with no client) is counted and listed without decrypting subjects.</summary>
public class UnassignedTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static Event Mail(string id, string? client, DateTimeOffset at) =>
        new(new Pointer("mail-msgid", id).EventId(Source.Mail), at, Source.Mail, Kind.Message, client, null, "Subject " + id, new Pointer("mail-msgid", id), "h", 0);

    [Fact]
    public async Task Counts_and_lists_only_unassigned_mail_in_the_window_newest_first()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(3), CancellationToken.None);
        await store.Events.UpsertAsync(
            [
                Mail("<u1@x.example>", null, Now.AddDays(-1)),
                Mail("<u2@x.example>", null, Now.AddHours(-2)),
                Mail("<old@x.example>", null, Now.AddDays(-31)),
                Mail("<m1@x.example>", "acme", Now.AddHours(-1)),
                Samples.Make("alert-no-client", client: null, at: Now.AddHours(-3)),
            ],
            CancellationToken.None);
        var since = Now.AddDays(-30);

        Assert.Equal(2, await store.Events.CountUnassignedAsync(Source.Mail, since, CancellationToken.None));
        var list = await store.Events.ListUnassignedAsync(Source.Mail, since, 10, CancellationToken.None);
        Assert.Equal(["<u2@x.example>", "<u1@x.example>"], list.Select(p => p.Pointer.Id));
        Assert.Equal(Now.AddHours(-2), list[0].At);
        Assert.Equal(new Pointer("mail-msgid", "<u2@x.example>").EventId(Source.Mail), list[0].EventId);

        Assert.Single(await store.Events.ListUnassignedAsync(Source.Mail, since, 1, CancellationToken.None));
        Assert.Equal(list[0], await store.Events.GetUnassignedAsync(Source.Mail, list[0].EventId, CancellationToken.None));
        Assert.Null(await store.Events.GetUnassignedAsync(Source.Mail, new Pointer("mail-msgid", "<m1@x.example>").EventId(Source.Mail), CancellationToken.None)); // matched
        Assert.Null(await store.Events.GetUnassignedAsync(Source.Mail, Samples.Make("alert-no-client").Id, CancellationToken.None)); // not mail
    }

    [Fact]
    public async Task Listing_never_decrypts_subjects()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(3), CancellationToken.None);
        var e = Mail("<u1@x.example>", null, Now.AddHours(-1));
        await store.Events.UpsertAsync([e], CancellationToken.None);

        await using (var conn = await store.Factory.OpenAsync(CancellationToken.None))
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE events SET subject_ct = x'00';"; // undecryptable: any decrypt would throw
            await cmd.ExecuteNonQueryAsync();
        }

        Assert.Equal(1, await store.Events.CountUnassignedAsync(Source.Mail, Now.AddDays(-30), CancellationToken.None));
        Assert.Single(await store.Events.ListUnassignedAsync(Source.Mail, Now.AddDays(-30), 10, CancellationToken.None));
    }
}

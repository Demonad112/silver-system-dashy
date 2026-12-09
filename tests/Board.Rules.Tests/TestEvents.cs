using Board.Core.Events;
using Board.Rules.Model;

namespace Board.Rules.Tests;

internal static class TestEvents
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);

    public static Event Make(
        Source source,
        Kind kind,
        string subject,
        int hint = 0,
        string? client = "c1",
        string? device = null,
        string? sender = null,
        DateTimeOffset? at = null,
        string? id = null)
    {
        var pointer = new Pointer("test", id ?? Guid.NewGuid().ToString("N"));
        return new Event(pointer.EventId(source), at ?? T0, source, kind, client, device, subject, pointer, sender, hint);
    }

    public static ClientContext Context(
        bool vip = false,
        string[]? keywords = null,
        string[]? vipSenders = null,
        string[]? devices = null) => new(
            "c1",
            vip,
            keywords ?? [],
            new HashSet<string>(vipSenders ?? [], StringComparer.Ordinal),
            devices ?? []);
}

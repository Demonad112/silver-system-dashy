using Board.Core.Events;
using Board.Core.Security;

namespace Board.Store.Tests;

internal sealed class TempStore : IDisposable
{
    public TempStore()
    {
        Dir = Path.Combine(Path.GetTempPath(), "board-store-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
        DbPath = Path.Combine(Dir, "board.db");
    }

    public string Dir { get; }

    public string DbPath { get; }

    public static IKeyProvider Key(byte seed) => new StaticKeyProvider(Enumerable.Repeat(seed, IKeyProvider.KeyLength).ToArray());

    public void Dispose()
    {
        try
        {
            Directory.Delete(Dir, recursive: true);
        }
        catch (IOException)
        {
            // best-effort temp cleanup (Windows may hold WAL handles briefly)
        }
    }
}

internal static class Samples
{
    public static Event Make(string pointerId, string subject = "Server down at the shop", string? client = "acme", Kind kind = Kind.Alert, int urgency = 50, DateTimeOffset? at = null)
    {
        var pointer = new Pointer("test", pointerId);
        return new Event(
            pointer.EventId(Source.Datto),
            at ?? new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
            Source.Datto,
            kind,
            client,
            "SRV-01",
            subject,
            pointer,
            "hash-abc",
            urgency);
    }
}

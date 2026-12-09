using Board.Audit;
using Board.Core.Security;
using Board.Platform.Egress;
using Board.Store;

namespace Board.Platform.Tests;

/// <summary>Deterministic clock: only moves when the test says so.</summary>
internal sealed class FakeClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "board-platform-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // sqlite handles may linger on Windows; temp dir cleanup is best effort
        }
    }
}

internal static class Keys
{
    public static IKeyProvider Make(byte seed) => new StaticKeyProvider(Enumerable.Repeat(seed, IKeyProvider.KeyLength).ToArray());
}

/// <summary>Real audit log + real encrypted store in a temp dir.</summary>
internal sealed class Env : IDisposable
{
    private readonly TempDir _dir;

    private Env(TempDir dir, AuditLog audit, BoardStore store, FakeClock clock)
    {
        _dir = dir;
        Audit = audit;
        Store = store;
        Clock = clock;
    }

    public AuditLog Audit { get; }

    public BoardStore Store { get; }

    public FakeClock Clock { get; }

    public static async Task<Env> CreateAsync()
    {
        var clock = new FakeClock();
        var dir = new TempDir();
        var audit = await AuditLog.OpenAsync(dir.File("audit.db"), Keys.Make(1), Keys.Make(2), clock, CancellationToken.None);
        var store = await BoardStore.OpenAsync(dir.File("board.db"), Keys.Make(3), CancellationToken.None);
        return new Env(dir, audit, store, clock);
    }

    public async Task<IReadOnlyList<AuditEntry>> AuditEntriesAsync() =>
        await Audit.ReadAsync(0, 1000, CancellationToken.None);

    public EgressGuard Guard(string yaml) => new(NetworkPolicy.Parse(yaml), Audit);

    public void Dispose()
    {
        Audit.Dispose();
        _dir.Dispose();
    }
}

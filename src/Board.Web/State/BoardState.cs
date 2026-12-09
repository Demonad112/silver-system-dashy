using System.Collections.Concurrent;

namespace Board.Web.Model;

/// <summary>A client snooze. Reason is required so the ranked list can say why a client is hidden.</summary>
public sealed record Snooze(string ClientId, DateTimeOffset Until, string Reason, DateTimeOffset CreatedAt);

/// <summary>A note Addy wrote on a client vault page. Free text from Addy, never message content.</summary>
public sealed record ClientNote(string ClientId, DateTimeOffset At, string Text);

/// <summary>Validation failure for user input; the message is safe to show.</summary>
public sealed class BoardInputException(string message) : Exception(message);

/// <summary>Where snoozes live. Live mode persists them in the encrypted store (B06d); demo mode keeps them in memory.</summary>
public interface ISnoozeStore
{
    public Task SetAsync(Snooze snooze, CancellationToken ct);

    public Task<bool> ClearAsync(string clientId, CancellationToken ct);

    public Task<IReadOnlyDictionary<string, Snooze>> ActiveAsync(DateTimeOffset asOf, CancellationToken ct);
}

/// <summary>Where client notes live. Live mode persists them encrypted in the store (B06d); demo mode keeps them in memory.</summary>
public interface INoteStore
{
    public Task AddAsync(ClientNote note, CancellationToken ct);

    public Task<IReadOnlyList<ClientNote>> ForAsync(string clientId, CancellationToken ct);
}

/// <summary>Snoozes held in memory (demo data and tests) plus the input rules every store shares. Thread-safe, instance state only.</summary>
public sealed class SnoozeStore : ISnoozeStore
{
    public const int MinReasonLength = 3;
    public const int MaxReasonLength = 200;
    public static readonly IReadOnlyList<int> AllowedHours = [1, 4, 24, 72];

    private readonly ConcurrentDictionary<string, Snooze> snoozes = new(StringComparer.Ordinal);

    /// <summary>Validates input; throws <see cref="BoardInputException"/> with a user-facing message.</summary>
    public static Snooze Create(string clientId, int hours, string? reason, DateTimeOffset now)
    {
        var trimmed = (reason ?? string.Empty).Trim();
        if (!AllowedHours.Contains(hours))
        {
            throw new BoardInputException($"Snooze length must be one of {string.Join(", ", AllowedHours)} hours.");
        }

        if (trimmed.Length < MinReasonLength || trimmed.Length > MaxReasonLength)
        {
            throw new BoardInputException($"A snooze needs a reason of {MinReasonLength} to {MaxReasonLength} characters.");
        }

        return new Snooze(clientId, now.AddHours(hours), trimmed, now);
    }

    public void Set(Snooze snooze)
    {
        ArgumentNullException.ThrowIfNull(snooze);
        snoozes[snooze.ClientId] = snooze;
    }

    public bool Clear(string clientId) => snoozes.TryRemove(clientId, out _);

    public IReadOnlyDictionary<string, Snooze> Active(DateTimeOffset asOf) =>
        snoozes.Values.Where(s => s.Until > asOf).ToDictionary(s => s.ClientId, StringComparer.Ordinal);

    Task ISnoozeStore.SetAsync(Snooze snooze, CancellationToken ct)
    {
        Set(snooze);
        return Task.CompletedTask;
    }

    Task<bool> ISnoozeStore.ClearAsync(string clientId, CancellationToken ct) => Task.FromResult(Clear(clientId));

    Task<IReadOnlyDictionary<string, Snooze>> ISnoozeStore.ActiveAsync(DateTimeOffset asOf, CancellationToken ct) => Task.FromResult(Active(asOf));
}

/// <summary>Client notes held in memory (demo data and tests) plus the input rules every store shares.</summary>
public sealed class NoteStore : INoteStore
{
    public const int MaxLength = 1000;

    private readonly ConcurrentDictionary<string, ConcurrentQueue<ClientNote>> notes = new(StringComparer.Ordinal);

    public static ClientNote Create(string clientId, string? text, DateTimeOffset now)
    {
        var trimmed = (text ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxLength)
        {
            throw new BoardInputException($"A note must be 1 to {MaxLength} characters.");
        }

        return new ClientNote(clientId, now, trimmed);
    }

    public void Add(ClientNote note)
    {
        ArgumentNullException.ThrowIfNull(note);
        notes.GetOrAdd(note.ClientId, _ => new ConcurrentQueue<ClientNote>()).Enqueue(note);
    }

    public IReadOnlyList<ClientNote> For(string clientId) =>
        notes.TryGetValue(clientId, out var q) ? q.OrderByDescending(n => n.At).ToList() : [];

    Task INoteStore.AddAsync(ClientNote note, CancellationToken ct)
    {
        Add(note);
        return Task.CompletedTask;
    }

    Task<IReadOnlyList<ClientNote>> INoteStore.ForAsync(string clientId, CancellationToken ct) => Task.FromResult(For(clientId));
}

/// <summary>Privacy lock seen by the UI. The app host adapts B04's <c>SessionLock</c> to this.</summary>
public interface IBoardLock
{
    public bool IsLocked { get; }

    public void Lock();

    public void Unlock();
}

/// <summary>In-process lock for hosts without B04's session lock (tests, standalone).</summary>
public sealed class LockState : IBoardLock
{
    private int locked;

    public bool IsLocked => Volatile.Read(ref locked) == 1;

    public void Lock() => Volatile.Write(ref locked, 1);

    public void Unlock() => Volatile.Write(ref locked, 0);
}

/// <summary>Loads board data once and serves it until <see cref="InvalidateAsync"/> is called.</summary>
public sealed class BoardDataCache(IBoardDataSource source, TimeProvider clock) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private BoardData? data;

    public async Task<BoardData> GetAsync(CancellationToken ct)
    {
        var current = Volatile.Read(ref data);
        if (current is not null)
        {
            return current;
        }

        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            data ??= await source.LoadAsync(clock.GetUtcNow(), ct).ConfigureAwait(false);
            return data;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Drops the loaded data without waiting (used by the lock to clear decrypted data from memory).</summary>
    public void Clear() => Volatile.Write(ref data, null);

    public async Task InvalidateAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            data = null;
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => gate.Dispose();
}

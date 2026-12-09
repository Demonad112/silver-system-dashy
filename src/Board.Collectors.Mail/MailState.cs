using Board.Store;

namespace Board.Collectors.Mail;

/// <summary>Where the mail collector keeps its cursor. Values are Graph links (no message content).</summary>
public interface IMailStateStore
{
    public Task<string?> GetAsync(string key, CancellationToken ct);

    public Task SetAsync(string key, string value, CancellationToken ct);
}

public sealed class StoreMailState : IMailStateStore
{
    private readonly StateRepository _state;

    public StoreMailState(StateRepository state) => _state = state;

    public async Task<string?> GetAsync(string key, CancellationToken ct)
    {
        var v = await _state.GetAsync(key, ct).ConfigureAwait(false);
        return string.IsNullOrEmpty(v) ? null : v;
    }

    public Task SetAsync(string key, string value, CancellationToken ct) => _state.SetAsync(key, value, ct);
}

/// <summary>
/// Commits a new delta cursor only once the events it covers are known to be stored. A run stages the cursor with the
/// id of its last event; the next run commits it if that event is in the store (the host persists a batch in one
/// transaction), otherwise it re-reads from the old cursor. Re-reads are harmless because event ids are deterministic.
/// </summary>
public sealed class DeltaCursor
{
    public const string Key = "mail.graph.delta";

    private readonly IMailStateStore _state;
    private readonly Func<string, CancellationToken, Task<bool>> _isPersisted;
    private (string Cursor, string LastEventId)? _pending;

    public DeltaCursor(IMailStateStore state, Func<string, CancellationToken, Task<bool>> isPersisted)
    {
        _state = state;
        _isPersisted = isPersisted;
    }

    /// <summary>Commits a confirmed pending cursor, then returns the committed one (null = initial sync).</summary>
    public async Task<string?> CurrentAsync(CancellationToken ct)
    {
        if (_pending is { } p)
        {
            _pending = null;
            if (await _isPersisted(p.LastEventId, ct).ConfigureAwait(false))
            {
                await _state.SetAsync(Key, p.Cursor, ct).ConfigureAwait(false);
            }
        }

        var committed = await _state.GetAsync(Key, ct).ConfigureAwait(false);
        return string.IsNullOrEmpty(committed) ? null : committed;
    }

    /// <summary>Records the cursor after a round. With no events it is committed at once.</summary>
    public async Task StageAsync(string cursor, string? lastEventId, CancellationToken ct)
    {
        if (lastEventId is null)
        {
            _pending = null;
            await _state.SetAsync(Key, cursor, ct).ConfigureAwait(false);
            return;
        }

        _pending = (cursor, lastEventId);
    }

    /// <summary>Forgets every cursor (after a 410): the next round is an initial sync.</summary>
    public async Task ResetAsync(CancellationToken ct)
    {
        _pending = null;
        await _state.SetAsync(Key, string.Empty, ct).ConfigureAwait(false);
    }
}

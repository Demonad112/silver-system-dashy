using Board.Store;
using Board.Web.Model;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Shell;

/// <summary>Live-mode registration of the store-backed snooze and note stores (B06d).</summary>
public static class PersistedBoardState
{
    /// <summary>Registers the store-backed stores. Call before <c>AddBoardWeb</c> (its in-memory defaults are TryAdd) or after it (last wins).</summary>
    public static IServiceCollection AddPersistedBoardState(this IServiceCollection services, BoardStore store)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(store);
        services.AddSingleton<ISnoozeStore>(new StoreSnoozeStore(store.Snoozes));
        services.AddSingleton<INoteStore>(new StoreNoteStore(store.Notes));
        return services;
    }
}

/// <summary>Snoozes in the encrypted store; the reason is field-encrypted (B06d).</summary>
public sealed class StoreSnoozeStore(SnoozeRepository repository) : ISnoozeStore
{
    public Task SetAsync(Snooze snooze, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snooze);
        return repository.SetAsync(new StoredSnooze(snooze.ClientId, snooze.Until, snooze.Reason, snooze.CreatedAt), ct);
    }

    public Task<bool> ClearAsync(string clientId, CancellationToken ct) => repository.ClearAsync(clientId, ct);

    public async Task<IReadOnlyDictionary<string, Snooze>> ActiveAsync(DateTimeOffset asOf, CancellationToken ct) =>
        (await repository.ActiveAsync(asOf, ct).ConfigureAwait(false))
            .ToDictionary(s => s.ClientId, s => new Snooze(s.ClientId, s.Until, s.Reason, s.CreatedAt), StringComparer.Ordinal);
}

/// <summary>Client notes in the encrypted store; the text is field-encrypted (B06d).</summary>
public sealed class StoreNoteStore(NoteRepository repository) : INoteStore
{
    public Task AddAsync(ClientNote note, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        return repository.AddAsync(note.ClientId, note.At, note.Text, ct);
    }

    public async Task<IReadOnlyList<ClientNote>> ForAsync(string clientId, CancellationToken ct) =>
        (await repository.ListAsync(clientId, ct).ConfigureAwait(false))
            .Select(n => new ClientNote(n.ClientId, n.At, n.Text))
            .ToList();
}

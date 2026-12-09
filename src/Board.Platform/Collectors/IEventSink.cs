using Board.Core.Events;
using Board.Store;

namespace Board.Platform.Collectors;

/// <summary>Where collected events go. Production = the encrypted store.</summary>
public interface IEventSink
{
    public Task<int> PersistAsync(IReadOnlyList<Event> events, CancellationToken ct);
}

public sealed class StoreEventSink : IEventSink
{
    private readonly EventRepository _events;

    public StoreEventSink(EventRepository events) => _events = events;

    public Task<int> PersistAsync(IReadOnlyList<Event> events, CancellationToken ct) => _events.UpsertAsync(events, ct);
}

using Board.Collectors.Mail;
using Board.Config;
using Board.Core.Events;
using Board.Platform.Collectors;
using Board.Rules.Correlation;
using Board.Rules.Loading;
using Board.Rules.Model;
using Board.Rules.Scoring;
using Board.Store;
using Board.Web.Model;

namespace Board.Shell;

/// <summary>
/// Live board data (B05 wire-up): configured clients plus their stored pointer events from the last
/// <see cref="Window"/>, classified with the rule set and correlated into threads. Each event is audited
/// through <see cref="IClassificationObserver"/> the first time it is classified under a given rule hash in
/// this process; reloads of already-audited events use an unobserved engine so the chain is not flooded. The
/// audited set is trimmed to the events of the latest load, so it stays bounded by the window and a rule change drops
/// every key of the old rule hash.
/// </summary>
public sealed class StoreBoardDataSource : IBoardDataSource
{
    public const string Label = "Live data";

    public static readonly TimeSpan Window = TimeSpan.FromDays(30);

    private readonly BoardStore _store;
    private readonly IReadOnlyList<ClientConfig> _configs;
    private readonly string _rulesDirectory;
    private readonly IClassificationObserver _observer;
    private readonly SenderHasher? _hasher;
    private readonly HashSet<string> _audited = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public StoreBoardDataSource(BoardStore store, IReadOnlyList<ClientConfig> configs, string rulesDirectory, IClassificationObserver observer, SenderHasher? hasher)
    {
        _store = store;
        _configs = configs;
        _rulesDirectory = rulesDirectory;
        _observer = observer;
        _hasher = hasher;
    }

    public async Task<BoardData> LoadAsync(DateTimeOffset asOf, CancellationToken ct)
    {
        var ruleSet = RuleSetLoader.LoadDirectory(_rulesDirectory);
        var observed = new RuleEngine(ruleSet, _observer);
        var quiet = new RuleEngine(ruleSet);
        var contexts = _configs.ToDictionary(c => c.Id, ToContext, StringComparer.Ordinal);
        var clients = await _store.Clients.ListAsync(ct).ConfigureAwait(false);

        var known = clients.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var events = (await _store.Events.ListAssignedSinceAsync(asOf - Window, ct).ConfigureAwait(false))
            .Where(e => e.ClientId is not null && known.Contains(e.ClientId))
            .ToList();

        var classified = new List<ClassifiedEvent>(events.Count);
        var current = new HashSet<string>(StringComparer.Ordinal);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var e in events.OrderBy(e => e.At).ThenBy(e => e.Id, StringComparer.Ordinal))
            {
                var ctx = e.ClientId is not null && contexts.TryGetValue(e.ClientId, out var cx) ? cx : null;
                var key = ruleSet.RuleHash + "|" + e.Id;
                var engine = _audited.Contains(key) ? quiet : observed;
                classified.Add(new ClassifiedEvent(e, engine.Classify(e, ctx, asOf)));
                current.Add(key);
            }

            // Keys outside this load (aged out of the window, or an old rule hash) can never match again: drop them.
            _audited.Clear();
            _audited.UnionWith(current);
        }
        finally
        {
            _gate.Release();
        }

        var threads = new Correlator().Correlate(classified, id => id is not null && contexts.TryGetValue(id, out var cx) ? cx : null);
        return new BoardData(
            clients.Select(c => new BoardClient(c.Id, c.Name, c.Vip)).ToList(),
            classified,
            threads,
            ruleSet.RuleHash,
            asOf,
            Label);
    }

    /// <summary>Audit keys held for de-duplication (tests check the set stays bounded).</summary>
    public int AuditedKeyCount => _audited.Count;

    private ClientContext ToContext(ClientConfig c) => new(
        c.Id,
        c.Vip,
        c.Keywords,
        _hasher?.HashAll(c.VipSenders) ?? new HashSet<string>(StringComparer.Ordinal),
        c.DeviceAliases);
}

/// <summary>Persists through the store, then drops the board cache so the next view shows the new events.</summary>
public sealed class InvalidatingEventSink : IEventSink
{
    private readonly IEventSink _inner;
    private readonly BoardDataCache _cache;

    public InvalidatingEventSink(IEventSink inner, BoardDataCache cache)
    {
        _inner = inner;
        _cache = cache;
    }

    public async Task<int> PersistAsync(IReadOnlyList<Event> events, CancellationToken ct)
    {
        var n = await _inner.PersistAsync(events, ct).ConfigureAwait(false);
        if (events.Count > 0)
        {
            await _cache.InvalidateAsync(ct).ConfigureAwait(false);
        }

        return n;
    }
}

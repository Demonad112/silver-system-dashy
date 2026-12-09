using Board.Collectors.Calls;
using Board.Core.Calls;
using Board.Store;
using Board.Web.Model;

namespace Board.Shell;

/// <summary>
/// Live-mode quick-log (B07): the number is hashed and cut to last-4 by <see cref="CallEventFactory"/>, then the event,
/// call row and draft time entry commit in one transaction. <see cref="RecentAsync"/> reconciles imported calls
/// against drafts (D134) so the calls page shows which ones have no time logged.
/// </summary>
public sealed class StoreCallLog(BoardStore store, CallEventFactory factory, CallsSettings settings, TimeProvider clock) : ICallLog
{
    public async Task<LoggedCall> LogAsync(QuickLogEntry entry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var (ev, call) = factory.FromQuickLog(Guid.NewGuid().ToString("N"), entry.ClientId, entry.Number, entry.Direction, entry.StartedAt, entry.DurationSeconds);
        var draft = new TimeDraft(Guid.NewGuid().ToString("N"), ev.Id, ev.ClientId, call.NumberHash, entry.StartedAt, entry.Minutes, entry.Summary, clock.GetUtcNow());
        await store.Calls.SaveQuickLogAsync(ev, call, draft, ct).ConfigureAwait(false);
        return new LoggedCall(ev.Id, call.StartedAt, call.ClientId, call.Direction, call.DurationSeconds, call.Last4, CallOrigin.Manual, CallTimeStatus.Logged, entry.Minutes);
    }

    public async Task<IReadOnlyList<LoggedCall>> RecentAsync(DateTimeOffset since, int limit, CancellationToken ct)
    {
        var calls = await store.Calls.ListAsync(since, limit, ct).ConfigureAwait(false);
        if (calls.Count == 0)
        {
            return [];
        }

        var drafts = await store.Calls.ListDraftsAsync(
            calls.Min(c => c.StartedAt) - settings.ReconcileWindow,
            calls.Max(c => c.StartedAt) + settings.ReconcileWindow + TimeSpan.FromTicks(1),
            ct).ConfigureAwait(false);
        var draftsByEvent = drafts.GroupBy(d => d.EventId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var draftMinutes = drafts.ToDictionary(d => d.Id, d => d.Minutes, StringComparer.Ordinal);
        var imported = calls.Where(c => c.Origin == CallOrigin.Xml)
            .Select(c => new ReconcileCall(c.EventId, c.StartedAt, c.DurationSeconds, c.Direction, c.NumberHash, c.Last4, c.ClientId))
            .ToList();
        var rows = Reconciler.Reconcile(imported, drafts, settings.ReconcileWindow, settings.MinBillableSeconds)
            .ToDictionary(r => r.Call.Key, StringComparer.Ordinal);

        return calls.Select(c =>
        {
            if (c.Origin == CallOrigin.Manual)
            {
                var own = draftsByEvent.GetValueOrDefault(c.EventId);
                return ToLogged(c, own is null ? CallTimeStatus.NoTimeLogged : CallTimeStatus.Logged, own?.Minutes);
            }

            var row = rows[c.EventId];
            return ToLogged(c, Map(row.Status), row.DraftId is { } id ? draftMinutes[id] : null);
        }).ToList();
    }

    private static LoggedCall ToLogged(StoredCall c, CallTimeStatus status, int? minutes) =>
        new(c.EventId, c.StartedAt, c.ClientId, c.Direction, c.DurationSeconds, c.Last4, c.Origin, status, minutes);

    private static CallTimeStatus Map(ReconcileStatus s) => s switch
    {
        ReconcileStatus.Logged => CallTimeStatus.Logged,
        ReconcileStatus.NoTimeLogged => CallTimeStatus.NoTimeLogged,
        ReconcileStatus.Short => CallTimeStatus.Short,
        _ => CallTimeStatus.NotConnected,
    };
}

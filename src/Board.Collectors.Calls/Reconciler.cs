using Board.Core.Calls;
using Board.Store;

namespace Board.Collectors.Calls;

public enum ReconcileStatus
{
    /// <summary>A draft time entry covers the call.</summary>
    Logged,

    /// <summary>Connected for at least the billable minimum and no draft covers it: the flag.</summary>
    NoTimeLogged,

    /// <summary>Connected but shorter than the billable minimum.</summary>
    Short,

    /// <summary>Missed, rejected, blocked, voicemail or 0 s: nothing to log.</summary>
    NotConnected,
}

/// <summary>A call to reconcile (carrier row or stored import), already hashed. <see cref="Key"/> identifies it in output.</summary>
public sealed record ReconcileCall(string Key, DateTimeOffset At, int DurationSeconds, CallDirection Direction, string? NumberHash, string? Last4, string? ClientId);

public sealed record ReconcileRow(ReconcileCall Call, ReconcileStatus Status, string? DraftId);

/// <summary>
/// Flags calls with no logged time (D134). A draft covers a call when it starts within <c>window</c> of the call and
/// either has the same number hash or, when the draft has no number, the same client. Each draft covers at most one
/// call and each call at most one draft, assigned nearest-in-time first across all pairs, so one five-minute entry
/// cannot hide a day of calls. Call keys must be unique.
/// </summary>
public static class Reconciler
{
    public static IReadOnlyList<ReconcileRow> Reconcile(IReadOnlyList<ReconcileCall> calls, IReadOnlyList<TimeDraftHeader> drafts, TimeSpan window, int minBillableSeconds)
    {
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(drafts);
        var connected = calls.Where(Connected).ToList();

        // Global nearest-first assignment: every (call, draft) pair that could match, closest in time first, each draft
        // and each call used once. Ties break on call time, then ids, so the result does not depend on input order.
        var pairs = connected
            .SelectMany(c => drafts.Where(d => Covers(d, c, window)).Select(d => (Call: c, Draft: d, Gap: (d.StartedAt - c.At).Duration())))
            .OrderBy(p => p.Gap)
            .ThenBy(p => p.Call.At)
            .ThenBy(p => p.Call.Key, StringComparer.Ordinal)
            .ThenBy(p => p.Draft.Id, StringComparer.Ordinal);
        var byCall = new Dictionary<string, string>(StringComparer.Ordinal);
        var usedDrafts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (call, draft, _) in pairs)
        {
            if (!byCall.ContainsKey(call.Key) && usedDrafts.Add(draft.Id))
            {
                byCall[call.Key] = draft.Id;
            }
        }

        var result = new List<ReconcileRow>(calls.Count);
        foreach (var call in calls.OrderBy(c => c.At).ThenBy(c => c.Key, StringComparer.Ordinal))
        {
            if (!Connected(call))
            {
                result.Add(new ReconcileRow(call, ReconcileStatus.NotConnected, null));
            }
            else if (byCall.TryGetValue(call.Key, out var draftId))
            {
                result.Add(new ReconcileRow(call, ReconcileStatus.Logged, draftId));
            }
            else
            {
                result.Add(new ReconcileRow(call, call.DurationSeconds >= minBillableSeconds ? ReconcileStatus.NoTimeLogged : ReconcileStatus.Short, null));
            }
        }

        return result;
    }

    private static bool Connected(ReconcileCall c) =>
        c.DurationSeconds > 0 && c.Direction is not (CallDirection.Missed or CallDirection.Rejected or CallDirection.Blocked or CallDirection.Voicemail);

    private static bool Covers(TimeDraftHeader d, ReconcileCall c, TimeSpan window)
    {
        if ((d.StartedAt - c.At).Duration() > window)
        {
            return false;
        }

        if (d.NumberHash is not null)
        {
            return string.Equals(d.NumberHash, c.NumberHash, StringComparison.Ordinal);
        }

        return d.ClientId is not null && string.Equals(d.ClientId, c.ClientId, StringComparison.Ordinal);
    }
}

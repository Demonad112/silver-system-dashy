using Board.Audit;
using Board.Core.Events;
using Board.Rules.Model;
using Board.Rules.Scoring;

namespace Board.Platform.Hosting;

/// <summary>
/// Wires B03's classification hook to B02's audit log. Logs ids, level, score, rule ids and the rule hash:
/// never subject text. The hook is synchronous, so the append blocks; a failed write throws (fail closed).
/// </summary>
public sealed class AuditClassificationObserver : IClassificationObserver
{
    private readonly IAuditLog _audit;

    public AuditClassificationObserver(IAuditLog audit) => _audit = audit;

    public void OnClassified(Event ev, Classification classification)
    {
        ArgumentNullException.ThrowIfNull(ev);
        ArgumentNullException.ThrowIfNull(classification);
        var rules = string.Join(',', classification.Explanation.Hits.Select(h => h.RuleId));
        var detail = $"level={classification.Level};score={classification.Score};hash={classification.RuleHash};rules={rules}";
        if (detail.Length > AuditRecord.MaxDetailLength)
        {
            detail = detail[..AuditRecord.MaxDetailLength];
        }

        _audit.AppendAsync(new AuditRecord("classify", ev.Id, detail), CancellationToken.None).GetAwaiter().GetResult();
    }
}

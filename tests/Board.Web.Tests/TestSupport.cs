using Board.Audit;
using Board.Core.Events;
using Board.Rules.Correlation;
using Board.Rules.Model;
using Board.Web.Model;

namespace Board.Web.Tests;

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Records audit calls; can be told to fail so fail-closed paths are testable.</summary>
internal sealed class RecordingAudit : IAuditLog
{
    private readonly List<AuditRecord> records = [];

    public bool FailAppends { get; set; }

    public IReadOnlyList<AuditRecord> Records
    {
        get
        {
            lock (records)
            {
                return records.ToList();
            }
        }
    }

    public int QueuedCount => 0;

    public AuditStatus? LastStatus { get; set; } = new(AuditState.Ok, 3, null, string.Empty, TestData.AsOf);

    public Task<AuditEntry> AppendAsync(AuditRecord record, CancellationToken ct)
    {
        if (FailAppends)
        {
            throw new AuditWriteException("simulated audit failure", new IOException("disk"));
        }

        lock (records)
        {
            records.Add(record);
        }

        return Task.FromResult<AuditEntry>(null!);
    }

    public Task<bool> AppendViewAsync(AuditRecord record, CancellationToken ct)
    {
        lock (records)
        {
            records.Add(record);
        }

        return Task.FromResult(true);
    }

    public Task<int> FlushQueuedAsync(CancellationToken ct) => Task.FromResult(0);

    public Task<AuditStatus> VerifyAsync(CancellationToken ct) => Task.FromResult(LastStatus!);

    public Task<long> CountAsync(CancellationToken ct) => Task.FromResult((long)Records.Count);

    public Task<IReadOnlyList<AuditEntry>> ReadAsync(long fromIndex, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AuditEntry>>([]);

    public Task<AuditAnchor> ExportAnchorAsync(string path, CancellationToken ct) => throw new NotSupportedException();

    public Task<AuditStatus> VerifyAgainstAnchorAsync(string path, CancellationToken ct) => throw new NotSupportedException();
}

internal sealed class StaticSource(BoardData data) : IBoardDataSource
{
    public Task<BoardData> LoadAsync(DateTimeOffset asOf, CancellationToken ct) => Task.FromResult(data);
}

internal sealed class StaticExposure : IExposureBudgetSource
{
    public IReadOnlyList<ExposurePath> Current() =>
    [
        new("Microsoft 365 (mail)", true, "Collector mailbox"),
        new("Weather/news widgets", false, "Off by default"),
    ];
}

/// <summary>Small hand-built data set with a fixed clock: stable for snapshots and ranking tests.</summary>
internal static class TestData
{
    public static readonly DateTimeOffset AsOf = new(2026, 12, 9, 13, 0, 0, TimeSpan.Zero);

    public static readonly BoardClient Alder = new("ald", "Alder Roofing", false);
    public static readonly BoardClient Birch = new("bir", "Birch <Plumbing> & Co", false);
    public static readonly BoardClient Cedar = new("ced", "Cedar Dental", true);
    public static readonly BoardClient Dun = new("dun", "Dunmore Electric", false);
    public static readonly BoardClient Elm = new("elm", "Elm Street Bakery", false);

    public static BoardData Build()
    {
        var events = new List<ClassifiedEvent>
        {
            Ev("ald", "SRV-ALD01", -2, Source.Datto, Kind.Alert, "[Datto] Device offline: SRV-ALD01", Level.Red, 90, ("datto-offline-server", 50, "Server offline"), ("datto-critical", 40, "Datto critical")),
            Ev("ald", "SRV-ALD01", -1.9, Source.ConnectWise, Kind.Ticket, "Ticket #1 [P1] SRV-ALD01 not responding", Level.Red, 80, ("cw-p1", 80, "P1 ticket")),
            Ev("bir", null, -3, Source.Mail, Kind.Message, "<script>alert(1)</script> printer jam", Level.Amber, 45, ("mail-request", 45, "Client request")),
            Ev("ced", null, -1, Source.Mail, Kind.Message, "Quick question", Level.Amber, 50, ("mail-vip-sender", 30, "VIP sender"), ("vip-client", 20, "VIP client")),
            Ev("dun", null, -5, Source.Datto, Kind.Alert, "[Datto] Patch policy: 3 updates pending on PC-DUN02", Level.Info, 20, ("datto-patch", 20, "Patches pending")),
            Ev("dun", null, -6, Source.Mail, Kind.Message, "Monthly digest", Level.Noise, 0),
            Ev("elm", null, -40, Source.ConnectWise, Kind.Ticket, "Ticket #9 [P1] old outage", Level.Red, 90, ("cw-p1", 90, "P1 ticket")),
            Ev(null, null, -0.5, Source.Mail, Kind.Message, "Unmatched sender hello", Level.Info, 10, ("mail-unknown", 10, "Unknown sender")),
        };
        var threads = new Correlator().Correlate(events, id => id == "ald"
            ? new ClientContext("ald", false, [], new HashSet<string>(), ["SRV-ALD01"])
            : null);
        return new BoardData([Alder, Birch, Cedar, Dun, Elm], events, threads, "hash-test", AsOf, "Test data");
    }

    public static ClassifiedEvent Ev(string? client, string? device, double hoursAgo, Source source, Kind kind, string subject, Level level, int score, params (string Id, int Points, string Reason)[] hits)
    {
        var pointer = new Pointer("test", $"{client}|{subject}|{hoursAgo.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        var id = pointer.EventId(source);
        var ev = new Event(id, AsOf.AddHours(hoursAgo), source, kind, client, device, subject, pointer);
        var explanation = new Explanation(hits.Select(h => new RuleHit(h.Id, h.Points, h.Reason)).ToList());
        return new ClassifiedEvent(ev, new Classification(id, level, score, explanation, "hash-test"));
    }
}

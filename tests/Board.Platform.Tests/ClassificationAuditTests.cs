using Board.Audit;
using Board.Core.Events;
using Board.Platform.Hosting;
using Board.Rules.Model;
using Board.Rules.Scoring;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Platform.Tests;

public sealed class ClassificationAuditTests
{
    [Fact]
    public async Task Observer_writes_one_classify_entry_with_ids_level_and_hash_only()
    {
        using var env = await Env.CreateAsync();
        var observer = new AuditClassificationObserver(env.Audit);
        var ev = new Event("ev-1", DateTimeOffset.UnixEpoch, Source.Mail, Kind.Message, "acme-hvac", null, "Subject text must not be logged", new Pointer("t", "1"));
        var classification = new Classification("ev-1", Level.Red, 90, new Explanation([new RuleHit("r-offline", 50, "Server offline"), new RuleHit("r-vip", 10, "VIP client")]), "hash123");

        observer.OnClassified(ev, classification);

        var entry = Assert.Single(await env.AuditEntriesAsync());
        Assert.Equal("classify", entry.Action);
        Assert.Equal("ev-1", entry.Subject);
        Assert.Equal("level=Red;score=90;hash=hash123;rules=r-offline,r-vip", entry.Detail);
    }

    [Fact]
    public void Observer_fails_closed_when_the_audit_write_fails()
    {
        var observer = new AuditClassificationObserver(new EgressFailingAudit());
        var ev = new Event("ev-1", DateTimeOffset.UnixEpoch, Source.Mail, Kind.Message, null, null, "s", new Pointer("t", "1"));
        var classification = new Classification("ev-1", Level.Info, 1, new Explanation([]), "h");
        Assert.Throws<AuditWriteException>(() => observer.OnClassified(ev, classification));
    }

    [Fact]
    public async Task Platform_registers_the_observer_for_the_rule_engine()
    {
        using var dir = new TempDir();
        using var runtime = await BoardRuntime.OpenAsync(new BoardPaths(dir.Path, dir.File("config")), new Secrets.InMemorySecretStore(), TimeProvider.System, CancellationToken.None);
        var services = new ServiceCollection().AddBoardPlatform(runtime);
        await using var provider = services.BuildServiceProvider();
        Assert.IsType<AuditClassificationObserver>(provider.GetRequiredService<IClassificationObserver>());
    }

    private sealed class EgressFailingAudit : IAuditLog
    {
        public int QueuedCount => 0;

        public AuditStatus? LastStatus => null;

        public Task<AuditEntry> AppendAsync(AuditRecord record, CancellationToken ct) => throw new AuditWriteException("down");

        public Task<bool> AppendViewAsync(AuditRecord record, CancellationToken ct) => throw new AuditWriteException("down");

        public Task<int> FlushQueuedAsync(CancellationToken ct) => Task.FromResult(0);

        public Task<AuditStatus> VerifyAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task<long> CountAsync(CancellationToken ct) => Task.FromResult(0L);

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(long fromIndex, int limit, CancellationToken ct) => Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditAnchor> ExportAnchorAsync(string path, CancellationToken ct) => throw new NotSupportedException();

        public Task<AuditStatus> VerifyAgainstAnchorAsync(string path, CancellationToken ct) => throw new NotSupportedException();
    }
}

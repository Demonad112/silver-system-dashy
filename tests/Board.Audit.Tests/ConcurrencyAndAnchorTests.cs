using System.Text.Json;

namespace Board.Audit.Tests;

public class ConcurrencyAndAnchorTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Parallel_appends_on_one_instance_keep_the_chain_linear()
    {
        using var t = new TempAudit();
        using var log = await t.OpenAsync();

        await Task.WhenAll(Enumerable.Range(0, 64).Select(i => log.AppendAsync(new AuditRecord("ingest", $"e{i}"), Ct)));

        var status = await log.VerifyAsync(Ct);
        Assert.True(status.IsOk);
        Assert.Equal(64, status.EntryCount);
        var entries = await log.ReadAsync(0, 100, Ct);
        Assert.Equal(Enumerable.Range(0, 64).Select(i => (long)i), entries.Select(e => e.Index));
        Assert.Equal(64, entries.Select(e => e.Subject).Distinct().Count());
    }

    [Fact]
    public async Task Parallel_appends_from_two_instances_on_one_file_keep_the_chain_linear()
    {
        using var t = new TempAudit();
        using var a = await t.OpenAsync();
        using var b = await t.OpenAsync();

        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => (i % 2 == 0 ? a : b).AppendAsync(new AuditRecord("ingest", $"e{i}"), Ct)));

        var status = await a.VerifyAsync(Ct);
        Assert.True(status.IsOk);
        Assert.Equal(40, status.EntryCount);
    }

    [Fact]
    public async Task Anchor_export_writes_hash_count_and_timestamp_to_the_chosen_path()
    {
        using var t = new TempAudit();
        using var log = await t.OpenWithEntriesAsync(4);
        var path = Path.Combine(t.Dir, "out", "anchor.json");
        var lastHash = (await log.ReadAsync(3, 1, Ct))[0].Hash;

        var anchor = await log.ExportAnchorAsync(path, Ct);

        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path, Ct));
        Assert.Equal(4, doc.RootElement.GetProperty("count").GetInt64());
        Assert.Equal(lastHash, doc.RootElement.GetProperty("hash").GetString());
        Assert.True(doc.RootElement.TryGetProperty("timestamp", out _));
        Assert.Equal(anchor.Hash, lastHash);
        Assert.Equal(5, await log.CountAsync(Ct));
        Assert.Equal("audit.anchor.export", (await log.ReadAsync(4, 1, Ct))[0].Action);
    }

    [Fact]
    public async Task Verify_against_anchor_passes_after_growth()
    {
        using var t = new TempAudit();
        using var log = await t.OpenWithEntriesAsync(3);
        var path = Path.Combine(t.Dir, "anchor.json");
        await log.ExportAnchorAsync(path, Ct);
        await log.AppendAsync(new AuditRecord("later"), Ct);

        Assert.True((await log.VerifyAgainstAnchorAsync(path, Ct)).IsOk);
    }

    [Fact]
    public async Task Verify_against_anchor_catches_rollback_that_the_head_cannot()
    {
        using var t = new TempAudit();
        using var log = await t.OpenWithEntriesAsync(6);
        var path = Path.Combine(t.Dir, "anchor.json");
        await log.ExportAnchorAsync(path, Ct);

        // Attacker restores an older but internally consistent file; emulated by a separate shorter chain.
        using var older = new TempAudit();
        using (var shorter = await older.OpenWithEntriesAsync(2))
        {
        }

        using var rolledBack = await older.OpenAsync();
        var status = await rolledBack.VerifyAgainstAnchorAsync(path, Ct);

        Assert.False(status.IsOk);
        Assert.Equal(2, status.FirstBadIndex);
    }

    [Fact]
    public async Task Verify_against_anchor_catches_rewritten_history_of_equal_length()
    {
        using var t = new TempAudit();
        using var log = await t.OpenWithEntriesAsync(3);
        var path = Path.Combine(t.Dir, "anchor.json");
        await log.ExportAnchorAsync(path, Ct);

        using var other = new TempAudit();
        using var rewritten = await other.OpenWithEntriesAsync(0);
        for (var i = 0; i < 4; i++)
        {
            await rewritten.AppendAsync(new AuditRecord("other", $"x{i}"), Ct);
        }

        var status = await rewritten.VerifyAgainstAnchorAsync(path, Ct);
        Assert.False(status.IsOk);
        Assert.Equal(2, status.FirstBadIndex);
    }

    [Fact]
    public async Task Anchor_refuses_a_chain_that_does_not_verify()
    {
        using var t = new TempAudit();
        using var log = await t.OpenWithEntriesAsync(3);
        await t.TamperAsync("UPDATE audit_entry SET detail = 'x' WHERE idx = 1;");
        var path = Path.Combine(t.Dir, "anchor.json");

        await Assert.ThrowsAsync<AuditWriteException>(() => log.ExportAnchorAsync(path, Ct));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Cli_verify_anchor_and_exit_codes()
    {
        using var t = new TempAudit();
        using (var seed = await t.OpenWithEntriesAsync(3))
        {
        }

        var env = new AuditCliEnvironment(t.DbPath, _ => TempAudit.DbKey, _ => TempAudit.HmacKey, new FixedClock());
        var anchor = Path.Combine(t.Dir, "a.json");

        var (code, outText, _) = await RunAsync(env, "verify");
        Assert.Equal(0, code);
        Assert.Contains("OK: 3 entries", outText, StringComparison.Ordinal);

        (code, outText, _) = await RunAsync(env, "anchor", "--out", anchor);
        Assert.Equal(0, code);
        Assert.Contains("count=3", outText, StringComparison.Ordinal);
        Assert.True(File.Exists(anchor));

        (code, _, _) = await RunAsync(env, "verify", "--anchor", anchor);
        Assert.Equal(0, code);

        await t.TamperAsync("UPDATE audit_entry SET action = 'x' WHERE idx = 2;");
        (code, outText, _) = await RunAsync(env, "verify");
        Assert.Equal(1, code);
        Assert.Contains("FAILED at entry 2", outText, StringComparison.Ordinal);

        (code, _, var errText) = await RunAsync(env, "bogus");
        Assert.Equal(2, code);
        Assert.Contains("usage", errText, StringComparison.Ordinal);

        (code, _, _) = await RunAsync(env, "anchor");
        Assert.Equal(2, code);
    }

    private static async Task<(int Code, string Out, string Err)> RunAsync(AuditCliEnvironment env, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await AuditCommands.RunAsync(args, env, o, e, Ct);
        return (code, o.ToString(), e.ToString());
    }
}

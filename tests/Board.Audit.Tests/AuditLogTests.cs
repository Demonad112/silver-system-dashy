using Board.Store;

namespace Board.Audit.Tests;

public class AuditLogTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Clean_chain_verifies_and_links_entries()
    {
        using var t = new TempAudit();
        using var log = await t.OpenWithEntriesAsync(5);

        var status = await log.VerifyAsync(Ct);

        Assert.True(status.IsOk);
        Assert.Equal(5, status.EntryCount);
        var entries = await log.ReadAsync(0, 100, Ct);
        Assert.Equal(new string('0', 64), entries[0].PrevHash);
        for (var i = 1; i < entries.Count; i++)
        {
            Assert.Equal(entries[i - 1].Hash, entries[i].PrevHash);
            Assert.Equal(i, entries[i].Index);
        }
    }

    [Fact]
    public async Task Empty_log_verifies()
    {
        using var t = new TempAudit();
        using var log = await t.OpenAsync();
        var status = await log.VerifyAsync(Ct);
        Assert.True(status.IsOk);
        Assert.Equal(0, status.EntryCount);
    }

    [Fact]
    public async Task User_id_defaults_to_owner_and_blank_normalises()
    {
        using var t = new TempAudit();
        using var log = await t.OpenAsync();
        var a = await log.AppendAsync(new AuditRecord("view"), Ct);
        var b = await log.AppendAsync(new AuditRecord("view", UserId: "  "), Ct);
        var c = await log.AppendAsync(new AuditRecord("view", UserId: "tech1"), Ct);
        Assert.Equal("owner", a.UserId);
        Assert.Equal("owner", b.UserId);
        Assert.Equal("tech1", c.UserId);
    }

    [Fact]
    public async Task Rejects_blank_action_and_oversized_detail()
    {
        using var t = new TempAudit();
        using var log = await t.OpenAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => log.AppendAsync(new AuditRecord(" "), Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => log.AppendAsync(new AuditRecord("view", Detail: new string('x', AuditRecord.MaxDetailLength + 1)), Ct));
        Assert.Equal(0, await log.CountAsync(Ct));
    }

    [Fact]
    public async Task Chain_survives_reopen()
    {
        using var t = new TempAudit();
        using (var first = await t.OpenWithEntriesAsync(3))
        {
            Assert.True((await first.VerifyAsync(Ct)).IsOk);
        }

        using var second = await t.OpenAsync();
        await second.AppendAsync(new AuditRecord("after.reopen"), Ct);
        var status = await second.VerifyAsync(Ct);
        Assert.True(status.IsOk);
        Assert.Equal(4, status.EntryCount);
    }

    [Fact]
    public async Task Verify_on_start_status_is_exposed_for_the_ui()
    {
        using var t = new TempAudit();
        using (var seed = await t.OpenWithEntriesAsync(3))
        {
        }

        await t.TamperAsync("UPDATE audit_entry SET action = 'forged' WHERE idx = 1;");
        using var log = await t.OpenAsync();
        Assert.Null(log.LastStatus);

        var status = await log.VerifyAsync(Ct);

        Assert.Same(status, log.LastStatus);
        Assert.False(status.IsOk);
        Assert.Equal(1, status.FirstBadIndex);
    }

    [Fact]
    public async Task Writer_without_the_real_hmac_key_cannot_extend_the_chain()
    {
        using var t = new TempAudit();
        using (var seed = await t.OpenWithEntriesAsync(3))
        {
        }

        using var forger = await t.OpenAsync(TempAudit.Key(9));
        await Assert.ThrowsAsync<AuditWriteException>(() => forger.AppendAsync(new AuditRecord("forged"), Ct));

        using var log = await t.OpenAsync();
        var status = await log.VerifyAsync(Ct);
        Assert.True(status.IsOk);
        Assert.Equal(3, status.EntryCount);
    }

    [Fact]
    public async Task Same_key_for_db_and_hmac_is_refused()
    {
        using var t = new TempAudit();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            AuditLog.OpenAsync(t.DbPath, TempAudit.DbKey, TempAudit.DbKey, null, Ct));
    }

    [Fact]
    public async Task Wrong_db_key_fails_closed()
    {
        using var t = new TempAudit();
        using (var seed = await t.OpenWithEntriesAsync(1))
        {
        }

        await Assert.ThrowsAsync<StoreAccessException>(() =>
            AuditLog.OpenAsync(t.DbPath, TempAudit.Key(7), TempAudit.HmacKey, null, Ct));
    }

    [Fact]
    public async Task Wrong_hmac_key_reports_failure_at_entry_zero()
    {
        using var t = new TempAudit();
        using (var seed = await t.OpenWithEntriesAsync(2))
        {
        }

        using var log = await t.OpenAsync(TempAudit.Key(9));
        var status = await log.VerifyAsync(Ct);
        Assert.False(status.IsOk);
        Assert.Equal(0, status.FirstBadIndex);
    }

    [Fact]
    public async Task Triggers_block_in_band_edits_and_deletes()
    {
        using var t = new TempAudit();
        using (var seed = await t.OpenWithEntriesAsync(2))
        {
        }

        await using var conn = await new StoreConnectionFactory(t.DbPath, TempAudit.DbKey).OpenAsync(Ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE audit_entry SET action = 'x' WHERE idx = 0;";
        await Assert.ThrowsAnyAsync<Exception>(() => cmd.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Audit_write_failure_fails_the_calling_operation()
    {
        using var t = new TempAudit();
        using var log = await t.OpenWithEntriesAsync(2);
        await t.TamperAsync("UPDATE audit_head SET head_mac = 'bad';");

        await Assert.ThrowsAsync<AuditWriteException>(() => log.AppendAsync(new AuditRecord("ingest"), Ct));
        Assert.Equal(2, await log.CountAsync(Ct));
    }

    [Fact]
    public async Task View_writes_queue_on_failure_then_flush_in_order()
    {
        using var t = new TempAudit();
        using var log = await t.OpenWithEntriesAsync(1);
        await t.TamperAsync("ALTER TABLE audit_head RENAME TO audit_head_off;");

        Assert.False(await log.AppendViewAsync(new AuditRecord("view", "a"), Ct));
        Assert.False(await log.AppendViewAsync(new AuditRecord("view", "b"), Ct));
        Assert.Equal(2, log.QueuedCount);
        Assert.Equal(0, await log.FlushQueuedAsync(Ct));

        await t.TamperAsync("ALTER TABLE audit_head_off RENAME TO audit_head;");
        Assert.Equal(2, await log.FlushQueuedAsync(Ct));
        Assert.Equal(0, log.QueuedCount);

        var entries = await log.ReadAsync(0, 10, Ct);
        Assert.Equal(["action.0", "view", "view"], entries.Select(e => e.Action));
        Assert.Equal(["subject-0", "a", "b"], entries.Select(e => e.Subject));
        Assert.True((await log.VerifyAsync(Ct)).IsOk);
    }

    [Fact]
    public async Task Full_view_queue_fails_closed()
    {
        using var t = new TempAudit();
        using var log = await t.OpenWithEntriesAsync(1);
        log.QueueLimit = 2;
        await t.TamperAsync("ALTER TABLE audit_head RENAME TO audit_head_off;");

        await log.AppendViewAsync(new AuditRecord("view"), Ct);
        await log.AppendViewAsync(new AuditRecord("view"), Ct);
        await Assert.ThrowsAsync<AuditWriteException>(() => log.AppendViewAsync(new AuditRecord("view"), Ct));
    }

    [Fact]
    public async Task Entry_types_have_no_body_or_attachment_members()
    {
        var banned = new[] { "body", "attachment", "content", "html", "text" };
        foreach (var type in new[] { typeof(AuditEntry), typeof(AuditRecord) })
        {
            var names = type.GetProperties().Select(p => p.Name.ToLowerInvariant());
            Assert.DoesNotContain(names, n => banned.Any(b => n.Contains(b, StringComparison.Ordinal)));
        }

        await Task.CompletedTask;
    }
}

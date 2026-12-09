namespace Board.Audit;

/// <summary>Append-only, hash-chained audit log.</summary>
public interface IAuditLog
{
    /// <summary>Appends an entry. Throws <see cref="AuditWriteException"/> on any failure: the caller must abort the audited operation.</summary>
    public Task<AuditEntry> AppendAsync(AuditRecord record, CancellationToken ct);

    /// <summary>
    /// For UI reads only: tries to append, and queues the record in memory when the write fails.
    /// Returns true when written now. Throws when the queue is full (fail closed).
    /// </summary>
    public Task<bool> AppendViewAsync(AuditRecord record, CancellationToken ct);

    /// <summary>Writes queued view records. Returns how many were written; stops at the first failure.</summary>
    public Task<int> FlushQueuedAsync(CancellationToken ct);

    /// <summary>Number of view records waiting for a successful write.</summary>
    public int QueuedCount { get; }

    /// <summary>Recomputes the whole chain and the head. Stores the result in <see cref="LastStatus"/>.</summary>
    public Task<AuditStatus> VerifyAsync(CancellationToken ct);

    /// <summary>Verify-on-start status for the UI; null until the first verification.</summary>
    public AuditStatus? LastStatus { get; }

    public Task<long> CountAsync(CancellationToken ct);

    public Task<IReadOnlyList<AuditEntry>> ReadAsync(long fromIndex, int limit, CancellationToken ct);

    /// <summary>Writes hash + count + timestamp to <paramref name="path"/>. Refuses when the chain does not verify.</summary>
    public Task<AuditAnchor> ExportAnchorAsync(string path, CancellationToken ct);

    /// <summary>Checks the log against a previously exported anchor (detects rollback/truncation past the anchor).</summary>
    public Task<AuditStatus> VerifyAgainstAnchorAsync(string path, CancellationToken ct);
}

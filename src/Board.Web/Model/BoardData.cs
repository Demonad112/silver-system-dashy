using Board.Rules.Correlation;

namespace Board.Web.Model;

/// <summary>A client as the board shows it. No secrets, no contact details.</summary>
public sealed record BoardClient(string Id, string Name, bool Vip);

/// <summary>
/// Everything the views render from: clients, classified pointer events and the incident threads
/// built from them. Loaded once per refresh; views rank it against the current time.
/// </summary>
/// <param name="Clients">Configured clients.</param>
/// <param name="Events">Classified events (pointers + subject only, never bodies).</param>
/// <param name="Threads">Correlated incident threads.</param>
/// <param name="RuleHash">Hash of the rule set used to classify.</param>
/// <param name="LoadedAt">When the data was loaded and classified.</param>
/// <param name="SourceLabel">Shown in the header, e.g. "Demo data (synthetic)".</param>
public sealed record BoardData(
    IReadOnlyList<BoardClient> Clients,
    IReadOnlyList<ClassifiedEvent> Events,
    IReadOnlyList<IncidentThread> Threads,
    string RuleHash,
    DateTimeOffset LoadedAt,
    string SourceLabel);

/// <summary>Where board data comes from: demo data in B06, the store once collectors are wired (B05).</summary>
public interface IBoardDataSource
{
    public Task<BoardData> LoadAsync(DateTimeOffset asOf, CancellationToken ct);
}

/// <summary>One network path in the exposure budget (SPEC s7). B04's ExposureBudget feeds this.</summary>
public sealed record ExposurePath(string Name, bool Enabled, string Detail);

/// <summary>Supplies the exposure budget panel.</summary>
public interface IExposureBudgetSource
{
    public IReadOnlyList<ExposurePath> Current();
}

/// <summary>A stored mail event with no matched client (B06d): pointer and time only.</summary>
public sealed record UnmatchedMail(string EventId, DateTimeOffset At, string PointerScheme, string PointerId);

/// <summary>
/// Mail the collector stored but could not match to a client (a domain missing from client YAML, or a tie).
/// Listing never decrypts subjects; <see cref="SubjectAsync"/> does, and callers audit before calling it.
/// </summary>
public interface IUnmatchedMailSource
{
    public Task<int> CountAsync(DateTimeOffset since, CancellationToken ct);

    public Task<IReadOnlyList<UnmatchedMail>> ListAsync(DateTimeOffset since, int limit, CancellationToken ct);

    /// <summary>The unmatched mail event with this id, or null (unknown, matched, or not mail). Never decrypts.</summary>
    public Task<UnmatchedMail?> FindAsync(string eventId, CancellationToken ct);

    /// <summary>Decrypts the subject of an unmatched mail event, or null when there is none.</summary>
    public Task<string?> SubjectAsync(string eventId, CancellationToken ct);
}

/// <summary>Hosts without a store (tests, standalone): nothing is unmatched.</summary>
public sealed class NoUnmatchedMail : IUnmatchedMailSource
{
    public Task<int> CountAsync(DateTimeOffset since, CancellationToken ct) => Task.FromResult(0);

    public Task<IReadOnlyList<UnmatchedMail>> ListAsync(DateTimeOffset since, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<UnmatchedMail>>([]);

    public Task<UnmatchedMail?> FindAsync(string eventId, CancellationToken ct) => Task.FromResult<UnmatchedMail?>(null);

    public Task<string?> SubjectAsync(string eventId, CancellationToken ct) => Task.FromResult<string?>(null);
}

using Board.Core.Security;

namespace Board.Audit;

/// <summary>
/// Where the CLI finds the audit database and its two separate keys. The production instance comes from
/// <c>Board.Platform.Hosting.RuntimeAuditCli</c>, which reads the runtime's Credential Manager entries (B06d, D122).
/// </summary>
public sealed record AuditCliEnvironment(
    string DefaultDbPath,
    Func<string, IKeyProvider> DbKeyFor,
    Func<string, IKeyProvider> HmacKeyFor,
    TimeProvider Clock);

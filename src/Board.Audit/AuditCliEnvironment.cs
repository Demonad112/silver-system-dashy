using Board.Core.Security;

namespace Board.Audit;

/// <summary>Where the CLI finds the audit database and its two separate keys.</summary>
public sealed record AuditCliEnvironment(
    string DefaultDbPath,
    Func<string, IKeyProvider> DbKeyFor,
    Func<string, IKeyProvider> HmacKeyFor,
    TimeProvider Clock)
{
    /// <summary>%LOCALAPPDATA%\Board\audit.db with DPAPI-wrapped audit.key and audit-hmac.key next to it.</summary>
    public static AuditCliEnvironment Default()
    {
        var dir = Path.GetDirectoryName(DpapiKeyProvider.DefaultPath())!;
        return new AuditCliEnvironment(
            Path.Combine(dir, "audit.db"),
            dbPath => new DpapiKeyProvider(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath))!, "audit.key")),
            dbPath => new DpapiKeyProvider(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath))!, "audit-hmac.key")),
            TimeProvider.System);
    }
}

using Board.Audit;
using Board.Platform.Secrets;

namespace Board.Platform.Hosting;

/// <summary>
/// <c>board-cli audit</c> environment aligned with <see cref="BoardRuntime"/> (B06d): the audit database under the
/// runtime's data directory and its two keys read, never created, from the same secret store entries.
/// </summary>
public static class RuntimeAuditCli
{
    public static AuditCliEnvironment Environment(ISecretStore secrets, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        var paths = new BoardPaths(dataDirectory, dataDirectory);
        return new AuditCliEnvironment(
            paths.AuditPath,
            _ => new ExistingSecretKeyProvider(secrets, BoardRuntime.AuditKeyName),
            _ => new ExistingSecretKeyProvider(secrets, BoardRuntime.AuditHmacKeyName),
            TimeProvider.System);
    }

    /// <summary>Credential Manager and <c>%LOCALAPPDATA%\Board</c> on Windows, the same as the app.</summary>
    public static AuditCliEnvironment Default()
    {
        ISecretStore secrets = OperatingSystem.IsWindows() ? new CredentialManagerSecretStore() : new InMemorySecretStore();
        return Environment(secrets, BoardPaths.DefaultDataDirectory());
    }
}

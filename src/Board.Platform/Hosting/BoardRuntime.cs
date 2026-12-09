using Board.Audit;
using Board.Config;
using Board.Platform.Egress;
using Board.Platform.Secrets;
using Board.Store;

namespace Board.Platform.Hosting;

/// <summary>The opened core services every batch builds on: secrets, audit log, encrypted store, egress policy.</summary>
public sealed class BoardRuntime : IDisposable
{
    public const string StoreKeyName = "store-key";
    public const string AuditKeyName = "audit-key";
    public const string AuditHmacKeyName = "audit-hmac-key";

    private BoardRuntime(BoardPaths paths, ISecretStore secrets, AuditLog audit, BoardStore store, NetworkPolicy policy, LoadResult clients)
    {
        Paths = paths;
        Secrets = secrets;
        Audit = audit;
        Store = store;
        Policy = policy;
        ClientConfig = clients;
    }

    public BoardPaths Paths { get; }

    public ISecretStore Secrets { get; }

    public AuditLog Audit { get; }

    public BoardStore Store { get; }

    public NetworkPolicy Policy { get; }

    /// <summary>Result of loading <c>config/clients</c>; invalid files are reported here and never silently dropped.</summary>
    public LoadResult ClientConfig { get; }

    /// <summary>Opens audit first (so everything after it is auditable), verifies it, then the store, then loads config.</summary>
    public static async Task<BoardRuntime> OpenAsync(BoardPaths paths, ISecretStore secrets, TimeProvider clock, CancellationToken ct)
    {
        Directory.CreateDirectory(paths.DataDirectory);
        var audit = await AuditLog.OpenAsync(
            paths.AuditPath,
            new SecretKeyProvider(secrets, AuditKeyName),
            new SecretKeyProvider(secrets, AuditHmacKeyName),
            clock,
            ct).ConfigureAwait(false);
        await audit.VerifyAsync(ct).ConfigureAwait(false);
        await audit.AppendAsync(new AuditRecord("app.start", "host"), ct).ConfigureAwait(false);

        var store = await BoardStore.OpenAsync(paths.StorePath, new SecretKeyProvider(secrets, StoreKeyName), ct).ConfigureAwait(false);
        var policy = await NetworkPolicy.LoadOrDefaultAsync(paths.NetworkConfigPath, ct).ConfigureAwait(false);
        var clients = await ClientConfigLoader.LoadDirectoryAsync(paths.ClientsDirectory, ct).ConfigureAwait(false);
        if (clients.Configs.Count > 0)
        {
            await store.Clients.UpsertAsync(ClientConfigLoader.ToRecords(clients.Configs), ct).ConfigureAwait(false);
        }

        return new BoardRuntime(paths, secrets, audit, store, policy, clients);
    }

    public void Dispose() => Audit.Dispose();
}

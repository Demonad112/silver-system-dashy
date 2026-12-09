namespace Board.Platform.Egress;

/// <summary>
/// The only place an <see cref="HttpClient"/> may be constructed (architecture test). Clients are named by
/// destination, never follow redirects (a 3xx could point off the allowlist), and run through <see cref="EgressGuard"/>.
/// </summary>
public sealed class EgressClientFactory : IDisposable
{
    private readonly EgressGuard _guard;
    private readonly HttpMessageHandler _transport;

    public EgressClientFactory(EgressGuard guard)
        : this(guard, new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
    {
    }

    internal EgressClientFactory(EgressGuard guard, HttpMessageHandler transport)
    {
        _guard = guard;
        _transport = transport;
    }

    /// <summary>Creates a client bound to one destination from <c>network.yaml</c>.</summary>
    public HttpClient CreateClient(string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        return new HttpClient(new EgressHandler(_guard, destination, _transport), disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(100),
        };
    }

    public void Dispose() => _transport.Dispose();
}

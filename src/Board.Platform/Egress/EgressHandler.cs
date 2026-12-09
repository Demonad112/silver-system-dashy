namespace Board.Platform.Egress;

/// <summary>Runs <see cref="EgressGuard"/> before every request (including each retry the caller issues).</summary>
internal sealed class EgressHandler : DelegatingHandler
{
    private readonly EgressGuard _guard;
    private readonly string _destination;

    public EgressHandler(EgressGuard guard, string destination, HttpMessageHandler inner)
        : base(inner)
    {
        _guard = guard;
        _destination = destination;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await _guard.AuthorizeAsync(_destination, request.RequestUri ?? new Uri("relative:", UriKind.Relative), request.Method.Method, cancellationToken).ConfigureAwait(false);
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}

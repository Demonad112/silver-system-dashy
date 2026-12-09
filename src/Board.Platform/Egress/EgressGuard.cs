using Board.Audit;

namespace Board.Platform.Egress;

/// <summary>
/// Decides whether a request may leave the machine and audit-logs the decision first.
/// Allowed: enabled destination, https, port 443, host matches that destination's hosts.
/// If the audit write fails, the request is not sent (fail closed).
/// </summary>
public sealed class EgressGuard
{
    private readonly NetworkPolicy _policy;
    private readonly IAuditLog _audit;

    public EgressGuard(NetworkPolicy policy, IAuditLog audit)
    {
        _policy = policy;
        _audit = audit;
    }

    public NetworkPolicy Policy => _policy;

    /// <summary>Throws <see cref="EgressDeniedException"/> (after auditing the denial) unless the request is allowed.</summary>
    public async Task AuthorizeAsync(string destination, Uri uri, string method, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var host = uri.IsAbsoluteUri ? uri.Host.ToLowerInvariant() : "(relative)";
        var reason = Evaluate(destination, uri, host, out var purpose);
        if (reason is not null)
        {
            await _audit.AppendAsync(new AuditRecord("egress.denied", host, Cap($"destination={destination};method={method};reason={reason}")), ct).ConfigureAwait(false);
            throw new EgressDeniedException(destination, host, reason);
        }

        await _audit.AppendAsync(new AuditRecord("egress", host, Cap($"destination={destination};purpose={purpose};method={method}")), ct).ConfigureAwait(false);
    }

    private string? Evaluate(string destination, Uri uri, string host, out string? purpose)
    {
        purpose = null;
        var dest = _policy.Find(destination);
        if (dest is null)
        {
            return "unknown destination";
        }

        if (!dest.Enabled)
        {
            return "destination disabled";
        }

        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps)
        {
            return "https required";
        }

        if (uri.Port != 443)
        {
            return "port 443 required";
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return "credentials in URL not allowed";
        }

        if (!dest.Matches(host))
        {
            return "host not allowlisted for destination";
        }

        purpose = dest.Purpose;
        return null;
    }

    private static string Cap(string detail) => detail.Length <= AuditRecord.MaxDetailLength ? detail : detail[..AuditRecord.MaxDetailLength];
}

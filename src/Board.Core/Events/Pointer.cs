namespace Board.Core.Events;

/// <summary>
/// Opaque reference back to the item in its source system (message id, alert uid, ticket id).
/// A pointer never carries content.
/// </summary>
/// <param name="Scheme">Namespace of the id, e.g. "graph-msg", "datto-alert", "cw-ticket".</param>
/// <param name="Id">Identifier within the scheme.</param>
public sealed record Pointer(string Scheme, string Id)
{
    /// <summary>Deterministic event id for a (source, pointer) pair so re-ingest is idempotent.</summary>
    public string EventId(Source source)
    {
        var raw = System.Text.Encoding.UTF8.GetBytes($"{(int)source}|{Scheme}|{Id}");
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(raw))[..32].ToLowerInvariant();
    }
}

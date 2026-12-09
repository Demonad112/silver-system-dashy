namespace Board.Rules.Model;

/// <summary>Per-client facts the classifier needs. Built from client config; carries no secrets.</summary>
/// <param name="ClientId">Client key.</param>
/// <param name="Vip">Whether the client as a whole is VIP.</param>
/// <param name="Keywords">Client-specific priority keywords matched against subjects.</param>
/// <param name="VipSenderHashes">Salted sender hashes (D9) that count as VIP senders.</param>
/// <param name="DeviceAliases">Device names used to recognise devices mentioned in subjects.</param>
public sealed record ClientContext(
    string ClientId,
    bool Vip,
    IReadOnlyList<string> Keywords,
    IReadOnlySet<string> VipSenderHashes,
    IReadOnlyList<string> DeviceAliases)
{
    /// <summary>Context for an event whose client is unknown or has no config.</summary>
    public static ClientContext Unknown(string? clientId = null) => new(
        clientId ?? string.Empty,
        false,
        Array.Empty<string>(),
        new HashSet<string>(StringComparer.Ordinal),
        Array.Empty<string>());
}

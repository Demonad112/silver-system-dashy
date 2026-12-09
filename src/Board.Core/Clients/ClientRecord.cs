namespace Board.Core.Clients;

/// <summary>Privacy tier per client (D7). Default is <see cref="Standard"/>.</summary>
public enum PrivacyTier
{
    Standard = 0,
    Strict = 1,
    MailOnly = 2,
}

/// <summary>How a client is collected: all APIs, or mail alone.</summary>
public enum CollectionMode
{
    Api = 0,
    MailOnly = 1,
}

/// <summary>Persisted client row. Built from validated config; contains no secrets.</summary>
public sealed record ClientRecord(
    string Id,
    string Name,
    PrivacyTier Tier,
    CollectionMode Mode,
    bool Vip);

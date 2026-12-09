using Board.Config;

namespace Board.Collectors.Mail;

/// <summary>How a sender was tied to a client.</summary>
public enum MatchKind
{
    None,
    VipAddress,
    Domain,
    Ambiguous,
}

public sealed record SenderMatch(string? ClientId, MatchKind Kind);

/// <summary>
/// Maps a sender address to a client using client YAML. Order: exact <c>vip_senders</c> address, then the longest
/// configured domain that equals or is a parent of the sender's domain. A tie between clients is <see cref="MatchKind.Ambiguous"/>
/// and yields no client (never guess which client a message belongs to).
/// </summary>
public sealed class SenderMatcher
{
    private readonly Dictionary<string, HashSet<string>> _addresses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _domains = new(StringComparer.Ordinal);

    public SenderMatcher(IEnumerable<ClientConfig> clients)
    {
        ArgumentNullException.ThrowIfNull(clients);
        foreach (var c in clients)
        {
            foreach (var a in c.VipSenders)
            {
                Add(_addresses, a.Trim().ToLowerInvariant(), c.Id);
            }

            foreach (var d in c.Domains)
            {
                Add(_domains, d.Trim().TrimEnd('.').ToLowerInvariant(), c.Id);
            }
        }
    }

    public SenderMatch Match(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return new(null, MatchKind.None);
        }

        var addr = address.Trim().ToLowerInvariant();
        if (_addresses.TryGetValue(addr, out var byAddress))
        {
            return byAddress.Count == 1 ? new(byAddress.First(), MatchKind.VipAddress) : new(null, MatchKind.Ambiguous);
        }

        var at = addr.LastIndexOf('@');
        if (at < 0)
        {
            return new(null, MatchKind.None);
        }

        var domain = addr[(at + 1)..].TrimEnd('.');
        while (domain.Length > 0)
        {
            if (_domains.TryGetValue(domain, out var byDomain))
            {
                return byDomain.Count == 1 ? new(byDomain.First(), MatchKind.Domain) : new(null, MatchKind.Ambiguous);
            }

            var dot = domain.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0)
            {
                break;
            }

            domain = domain[(dot + 1)..];
        }

        return new(null, MatchKind.None);
    }

    private static void Add(Dictionary<string, HashSet<string>> map, string key, string clientId)
    {
        if (key.Length == 0)
        {
            return;
        }

        if (!map.TryGetValue(key, out var set))
        {
            map[key] = set = new HashSet<string>(StringComparer.Ordinal);
        }

        set.Add(clientId);
    }
}

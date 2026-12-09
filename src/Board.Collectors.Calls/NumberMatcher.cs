using Board.Config;

namespace Board.Collectors.Calls;

/// <summary>
/// Maps a normalised number to the client whose YAML lists it under <c>phones</c>. A number listed by two clients is
/// ambiguous and matches nobody (same rule as mail, D103): the board never guesses which client called.
/// </summary>
public sealed class NumberMatcher
{
    private readonly Dictionary<string, string> _owners = new(StringComparer.Ordinal);
    private readonly HashSet<string> _shared = new(StringComparer.Ordinal);

    public NumberMatcher(IReadOnlyList<ClientConfig> clients, string defaultCountryCode)
    {
        ArgumentNullException.ThrowIfNull(clients);
        foreach (var c in clients)
        {
            foreach (var raw in c.PhoneNumbers)
            {
                var n = PhoneNumber.Normalize(raw, defaultCountryCode);
                if (n is null)
                {
                    InvalidCount++;
                    continue;
                }

                if (_owners.TryGetValue(n, out var owner) && !string.Equals(owner, c.Id, StringComparison.Ordinal))
                {
                    _shared.Add(n);
                }
                else
                {
                    _owners[n] = c.Id;
                }
            }
        }

        foreach (var n in _shared)
        {
            _owners.Remove(n);
        }
    }

    /// <summary>Configured numbers that are listed by more than one client (reported by <c>doctor calls</c>).</summary>
    public int SharedCount => _shared.Count;

    /// <summary>Configured numbers that do not normalise to E.164 with the default country code.</summary>
    public int InvalidCount { get; }

    public string? Match(string? normalized) =>
        normalized is not null && _owners.TryGetValue(normalized, out var id) ? id : null;
}

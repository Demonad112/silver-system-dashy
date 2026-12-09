using System.Net;
using System.Reflection;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Board.Platform.Egress;

/// <summary>One allowlisted destination: a purpose, a set of host patterns, and an on/off switch.</summary>
public sealed record NetworkDestination(string Name, string Purpose, bool Enabled, IReadOnlyList<string> Hosts)
{
    public bool Matches(string host)
    {
        foreach (var pattern in Hosts)
        {
            if (HostMatches(pattern, host))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool HostMatches(string pattern, string host)
    {
        if (pattern.StartsWith("*.", StringComparison.Ordinal))
        {
            var suffix = pattern[1..];
            return host.Length > suffix.Length && host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(pattern, host, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class NetworkPolicyException : Exception
{
    public NetworkPolicyException(string message)
        : base(message)
    {
    }
}

/// <summary>Parsed <c>config/network.yaml</c>. Immutable; unknown destinations are denied by construction.</summary>
public sealed class NetworkPolicy
{
    private readonly Dictionary<string, NetworkDestination> _byName;

    private NetworkPolicy(IEnumerable<NetworkDestination> destinations)
    {
        Destinations = destinations.OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
        _byName = Destinations.ToDictionary(d => d.Name, StringComparer.Ordinal);
    }

    public IReadOnlyList<NetworkDestination> Destinations { get; }

    public IReadOnlyList<NetworkDestination> Enabled => Destinations.Where(d => d.Enabled).ToList();

    public NetworkDestination? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>The policy embedded in the exe (identical to the committed <c>config/network.yaml</c>): everything disabled.</summary>
    public static NetworkPolicy Default()
    {
        using var stream = typeof(NetworkPolicy).Assembly.GetManifestResourceStream("config/network.yaml")
            ?? throw new InvalidOperationException("Embedded network.yaml is missing.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Loads <paramref name="path"/>, or the embedded default when the file does not exist.</summary>
    public static async Task<NetworkPolicy> LoadOrDefaultAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
        {
            return Default();
        }

        return Parse(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false));
    }

    public static NetworkPolicy Parse(string yaml)
    {
        NetworkFile? file;
        try
        {
            file = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .Build()
                .Deserialize<NetworkFile>(yaml);
        }
        catch (YamlDotNet.Core.YamlException ex)
        {
            throw new NetworkPolicyException($"network.yaml is invalid: {ex.Message}");
        }

        if (file is null || file.Version != 1)
        {
            throw new NetworkPolicyException("network.yaml must declare 'version: 1'.");
        }

        var list = new List<NetworkDestination>();
        foreach (var (name, dto) in file.Destinations ?? [])
        {
            if (string.IsNullOrWhiteSpace(dto.Purpose))
            {
                throw new NetworkPolicyException($"Destination '{name}' needs a purpose.");
            }

            var hosts = dto.Hosts ?? [];
            if (hosts.Count == 0)
            {
                throw new NetworkPolicyException($"Destination '{name}' needs at least one host.");
            }

            foreach (var host in hosts)
            {
                ValidateHostPattern(name, host);
            }

            list.Add(new NetworkDestination(name, dto.Purpose.Trim(), dto.Enabled, hosts.Select(h => h.ToLowerInvariant()).ToList()));
        }

        return new NetworkPolicy(list);
    }

    private static void ValidateHostPattern(string destination, string host)
    {
        var bad = string.IsNullOrWhiteSpace(host)
            || host.Contains('/', StringComparison.Ordinal)
            || host.Contains(':', StringComparison.Ordinal)
            || host.Contains(' ', StringComparison.Ordinal)
            || IPAddress.TryParse(host, out _);
        if (!bad && host.StartsWith("*.", StringComparison.Ordinal))
        {
            bad = host[2..].Split('.').Length < 2 || host[2..].Contains('*', StringComparison.Ordinal);
        }
        else if (!bad)
        {
            bad = host.Contains('*', StringComparison.Ordinal) || !host.Contains('.', StringComparison.Ordinal);
        }

        if (bad)
        {
            throw new NetworkPolicyException($"Destination '{destination}' has an unacceptable host pattern '{host}' (exact names or '*.a.b' only, no IP literals, ports or paths).");
        }
    }

    private sealed class NetworkFile
    {
        public int Version { get; set; }

        public Dictionary<string, DestinationDto>? Destinations { get; set; }
    }

    private sealed class DestinationDto
    {
        public string? Purpose { get; set; }

        public bool Enabled { get; set; }

        public List<string>? Hosts { get; set; }
    }

    internal static Assembly Assembly => typeof(NetworkPolicy).Assembly;
}

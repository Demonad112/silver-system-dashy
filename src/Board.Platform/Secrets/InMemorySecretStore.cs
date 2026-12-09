using System.Collections.Concurrent;

namespace Board.Platform.Secrets;

/// <summary>Fake store for tests and non-Windows dev runs. Nothing is persisted.</summary>
public sealed class InMemorySecretStore : ISecretStore
{
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

    public string? Get(string name)
    {
        SecretNames.Validate(name);
        return _values.TryGetValue(name, out var v) ? v : null;
    }

    public void Set(string name, string value)
    {
        SecretNames.Validate(name);
        SecretNames.ValidateValue(value);
        _values[name] = value;
    }

    public bool Delete(string name)
    {
        SecretNames.Validate(name);
        return _values.TryRemove(name, out _);
    }

    public override string ToString() => $"InMemorySecretStore({_values.Count} entries)";
}

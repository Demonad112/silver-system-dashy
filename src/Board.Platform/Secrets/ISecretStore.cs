namespace Board.Platform.Secrets;

/// <summary>
/// The only place credentials live (hard rule). Production = Windows Credential Manager, tests = in-memory fake.
/// Implementations must never write a value to a log, exception message or <c>ToString</c>.
/// </summary>
public interface ISecretStore
{
    /// <summary>Returns the stored value, or null when the name is unknown.</summary>
    public string? Get(string name);

    /// <summary>Creates or replaces a value.</summary>
    public void Set(string name, string value);

    /// <summary>Removes a value. Returns false when it did not exist.</summary>
    public bool Delete(string name);
}

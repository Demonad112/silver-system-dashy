using System.Text.RegularExpressions;

namespace Board.Platform.Secrets;

/// <summary>Validation shared by every <see cref="ISecretStore"/>: names are lowercase identifiers, never values.</summary>
public static partial class SecretNames
{
    public const int MaxValueLength = 2000;

    public static void Validate(string name)
    {
        if (name is null || !NamePattern().IsMatch(name))
        {
            throw new ArgumentException("Secret names are 1-64 chars of a-z, 0-9, '.', '_' or '-', starting with a letter or digit.", nameof(name));
        }
    }

    public static void ValidateValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length is 0 or > MaxValueLength)
        {
            throw new ArgumentException($"Secret values must be 1-{MaxValueLength} chars.", nameof(value));
        }
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}

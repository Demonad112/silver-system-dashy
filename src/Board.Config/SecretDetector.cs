using System.Text.RegularExpressions;

namespace Board.Config;

/// <summary>Heuristics for values that look like credentials. Config is committed-adjacent; secrets belong in ISecretStore.</summary>
public static partial class SecretDetector
{
    public static bool LooksLikeSecret(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var v = value.Trim();
        return PrivateKey().IsMatch(v)
            || Jwt().IsMatch(v)
            || KnownPrefix().IsMatch(v)
            || BearerOrBasic().IsMatch(v)
            || UrlCredentials().IsMatch(v)
            || LongOpaqueToken().IsMatch(v);
    }

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----")]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"^eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]*$")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"^(sk-|sk_live_|ghp_|gho_|github_pat_|xox[abp]-|AKIA[0-9A-Z]{12}|AIza[0-9A-Za-z_-]{20})")]
    private static partial Regex KnownPrefix();

    [GeneratedRegex(@"^(Bearer|Basic)\s+\S{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex BearerOrBasic();

    [GeneratedRegex(@"://[^/\s:@]+:[^/\s@]+@")]
    private static partial Regex UrlCredentials();

    // 32+ chars of base64/hex alphabet with no separators/spaces: opaque tokens and keys, not words or hostnames.
    [GeneratedRegex(@"^(?=.*\d)(?=.*[A-Za-z])[A-Za-z0-9+/=_-]{32,}$")]
    private static partial Regex LongOpaqueToken();
}

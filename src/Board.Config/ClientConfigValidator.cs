using System.Text.RegularExpressions;
using Board.Core.Clients;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Board.Config;

/// <summary>Parses and validates client YAML. Collects every issue; never echoes a rejected value.</summary>
public static partial class ClientConfigValidator
{
    private static readonly HashSet<string> AllowedKeys = new(StringComparer.Ordinal)
    {
        "id", "name", "tier", "mode", "vip", "domains", "vip_senders", "device_aliases", "datto_site", "cw_company", "keywords", "phones",
    };

    private static readonly string[] SecretKeyHints = ["password", "passwd", "secret", "token", "apikey", "api_key", "private_key", "credential"];

    public static ConfigResult Validate(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        var issues = new List<ConfigIssue>();

        YamlMappingNode? root;
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            root = stream.Documents.Count == 1 ? stream.Documents[0].RootNode as YamlMappingNode : null;
        }
        catch (YamlException ex)
        {
            return Fail("$", $"Invalid YAML at line {ex.Start.Line}.");
        }

        if (root is null)
        {
            return Fail("$", "Config must be a single YAML mapping.");
        }

        foreach (var (keyNode, valueNode) in root.Children)
        {
            var key = (keyNode as YamlScalarNode)?.Value ?? string.Empty;
            if (!AllowedKeys.Contains(key))
            {
                var hinted = SecretKeyHints.Any(h => key.Contains(h, StringComparison.OrdinalIgnoreCase));
                issues.Add(new ConfigIssue(key, hinted ? "Unknown field that looks like a secret; secrets belong in the secret store." : "Unknown field."));
            }

            ScanForSecrets(key, valueNode, issues);
        }

        ClientConfigDto? dto = null;
        try
        {
            dto = new DeserializerBuilder().IgnoreUnmatchedProperties().WithNamingConvention(UnderscoredNamingConvention.Instance).Build().Deserialize<ClientConfigDto>(yaml);
        }
        catch (YamlException ex)
        {
            issues.Add(new ConfigIssue("$", $"Field has the wrong shape (line {ex.Start.Line})."));
        }

        if (dto is null || issues.Any(i => i.Path == "$"))
        {
            return new ConfigResult(null, issues);
        }

        var config = Build(dto, issues);
        return new ConfigResult(issues.Count == 0 ? config : null, issues);
    }

    private static ClientConfig? Build(ClientConfigDto dto, List<ConfigIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            issues.Add(new ConfigIssue("id", "Required."));
        }
        else if (!IdPattern().IsMatch(dto.Id))
        {
            issues.Add(new ConfigIssue("id", "Must be 2-41 chars: lowercase letters, digits, hyphens; start with a letter or digit."));
        }

        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            issues.Add(new ConfigIssue("name", "Required."));
        }

        var tier = PrivacyTier.Standard;
        if (dto.Tier is not null && !TryTier(dto.Tier, out tier))
        {
            issues.Add(new ConfigIssue("tier", "Must be one of: strict, standard, mailonly."));
        }

        var mode = CollectionMode.Api;
        if (dto.Mode is not null && !TryMode(dto.Mode, out mode))
        {
            issues.Add(new ConfigIssue("mode", "Must be one of: api, mail-only."));
        }

        CheckList("domains", dto.Domains, DomainPattern(), "Must be a bare domain such as example.com.", issues);
        CheckList("vip_senders", dto.VipSenders, EmailPattern(), "Must be an email address.", issues);
        CheckList("device_aliases", dto.DeviceAliases, null, null, issues);
        CheckList("keywords", dto.Keywords, null, null, issues);
        CheckList("phones", dto.Phones, PhonePattern(), "Must be a phone number: digits with optional +, spaces, dots, dashes or brackets (7-15 digits).", issues);

        if (issues.Count > 0)
        {
            return null;
        }

        return new ClientConfig(
            dto.Id!,
            dto.Name!.Trim(),
            tier,
            mode,
            dto.Vip ?? false,
            Clean(dto.Domains),
            Clean(dto.VipSenders),
            Clean(dto.DeviceAliases),
            string.IsNullOrWhiteSpace(dto.DattoSite) ? null : dto.DattoSite.Trim(),
            string.IsNullOrWhiteSpace(dto.CwCompany) ? null : dto.CwCompany.Trim(),
            Clean(dto.Keywords),
            Clean(dto.Phones));
    }

    private static void CheckList(string path, List<string>? items, Regex? pattern, string? message, List<ConfigIssue> issues)
    {
        if (items is null)
        {
            return;
        }

        for (var i = 0; i < items.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(items[i]))
            {
                issues.Add(new ConfigIssue($"{path}[{i}]", "Must not be empty."));
            }
            else if (pattern is not null && !pattern.IsMatch(items[i].Trim()))
            {
                issues.Add(new ConfigIssue($"{path}[{i}]", message!));
            }
        }
    }

    private static IReadOnlyList<string> Clean(List<string>? items) =>
        items is null ? [] : items.Select(s => s.Trim()).ToList();

    private static void ScanForSecrets(string path, YamlNode node, List<ConfigIssue> issues)
    {
        switch (node)
        {
            case YamlScalarNode s when s.Value is not null && SecretDetector.LooksLikeSecret(s.Value):
                issues.Add(new ConfigIssue(path, "Value looks like a secret or credential; store it in the secret store instead."));
                break;
            case YamlSequenceNode seq:
                for (var i = 0; i < seq.Children.Count; i++)
                {
                    ScanForSecrets($"{path}[{i}]", seq.Children[i], issues);
                }

                break;
            case YamlMappingNode map:
                foreach (var (k, v) in map.Children)
                {
                    ScanForSecrets($"{path}.{(k as YamlScalarNode)?.Value}", v, issues);
                }

                break;
            default:
                break;
        }
    }

    private static bool TryTier(string s, out PrivacyTier tier)
    {
        switch (s.Trim().ToLowerInvariant())
        {
            case "standard": tier = PrivacyTier.Standard; return true;
            case "strict": tier = PrivacyTier.Strict; return true;
            case "mailonly": tier = PrivacyTier.MailOnly; return true;
            default: tier = PrivacyTier.Standard; return false;
        }
    }

    private static bool TryMode(string s, out CollectionMode mode)
    {
        switch (s.Trim().ToLowerInvariant())
        {
            case "api": mode = CollectionMode.Api; return true;
            case "mail-only": mode = CollectionMode.MailOnly; return true;
            default: mode = CollectionMode.Api; return false;
        }
    }

    private static ConfigResult Fail(string path, string message) => new(null, [new ConfigIssue(path, message)]);

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{1,40}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}$", RegexOptions.IgnoreCase)]
    private static partial Regex DomainPattern();

    [GeneratedRegex(@"^[^@\s]+@([a-z0-9-]+\.)+[a-z]{2,}$", RegexOptions.IgnoreCase)]
    private static partial Regex EmailPattern();

    // 7-15 digits (E.164 max) with optional leading + and common separators.
    [GeneratedRegex(@"^\+?(?:[\s().-]*\d){7,15}[\s().-]*$")]
    private static partial Regex PhonePattern();
}

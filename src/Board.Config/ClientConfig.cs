using Board.Core.Clients;
using YamlDotNet.Serialization;

namespace Board.Config;

/// <summary>Validated, immutable view of one client YAML file.</summary>
public sealed record ClientConfig(
    string Id,
    string Name,
    PrivacyTier Tier,
    CollectionMode Mode,
    bool Vip,
    IReadOnlyList<string> Domains,
    IReadOnlyList<string> VipSenders,
    IReadOnlyList<string> DeviceAliases,
    string? DattoSite,
    string? CwCompany,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string>? Phones = null)
{
    /// <summary>Client phone numbers as written in YAML (B07); the calls matcher normalises them. Never stored.</summary>
    public IReadOnlyList<string> PhoneNumbers => Phones ?? [];

    public ClientRecord ToRecord() => new(Id, Name, Tier, Mode, Vip);
}

/// <summary>Raw YAML shape. Strings stay strings so the validator controls every error message.</summary>
internal sealed class ClientConfigDto
{
    [YamlMember(Alias = "id")]
    public string? Id { get; set; }

    [YamlMember(Alias = "name")]
    public string? Name { get; set; }

    [YamlMember(Alias = "tier")]
    public string? Tier { get; set; }

    [YamlMember(Alias = "mode")]
    public string? Mode { get; set; }

    [YamlMember(Alias = "vip")]
    public bool? Vip { get; set; }

    [YamlMember(Alias = "domains")]
    public List<string>? Domains { get; set; }

    [YamlMember(Alias = "vip_senders")]
    public List<string>? VipSenders { get; set; }

    [YamlMember(Alias = "device_aliases")]
    public List<string>? DeviceAliases { get; set; }

    [YamlMember(Alias = "datto_site")]
    public string? DattoSite { get; set; }

    [YamlMember(Alias = "cw_company")]
    public string? CwCompany { get; set; }

    [YamlMember(Alias = "keywords")]
    public List<string>? Keywords { get; set; }

    [YamlMember(Alias = "phones")]
    public List<string>? Phones { get; set; }
}

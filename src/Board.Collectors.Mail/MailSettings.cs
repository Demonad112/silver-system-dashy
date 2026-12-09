using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace Board.Collectors.Mail;

public enum MailMode
{
    Off,
    Graph,
    Eml,
}

/// <summary>Graph app-only settings. The client secret is not here: it lives in <c>ISecretStore</c> as <see cref="ClientSecretName"/>.</summary>
public sealed record GraphSettings(string TenantId, string ClientId, string Mailbox, string Folder)
{
    public const string ClientSecretName = "mail-graph-client-secret";
}

/// <summary>Validated <c>config/mail.yaml</c>. A missing file means <see cref="MailMode.Off"/>.</summary>
public sealed partial record MailSettings(
    MailMode Mode,
    TimeSpan Interval,
    TimeSpan InitialWindow,
    GraphSettings? Graph,
    string? EmlFolder)
{
    public const string FileName = "mail.yaml";

    public static MailSettings Off { get; } = new(MailMode.Off, TimeSpan.FromMinutes(5), TimeSpan.FromDays(30), null, null);

    /// <summary>Loads <c>mail.yaml</c> from the config directory. Relative <c>eml.folder</c> paths resolve against it.</summary>
    public static MailSettingsLoad Load(string configDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configDirectory);
        var path = Path.Combine(configDirectory, FileName);
        if (!File.Exists(path))
        {
            return new MailSettingsLoad(Off, path, Array.Empty<string>(), FileFound: false);
        }

        return Parse(File.ReadAllText(path), configDirectory, path);
    }

    public static MailSettingsLoad Parse(string yaml, string baseDirectory, string sourceName = FileName)
    {
        var issues = new List<string>();
        MailFileDto? dto;
        try
        {
            dto = new DeserializerBuilder().Build().Deserialize<MailFileDto?>(yaml);
        }
        catch (YamlException ex)
        {
            return Fail(sourceName, $"invalid YAML or unknown field at line {ex.Start.Line}: {ex.Message}");
        }

        if (dto is null)
        {
            return Fail(sourceName, "file is empty");
        }

        if (dto.Version != 1)
        {
            issues.Add("version must be 1");
        }

        var mode = (dto.Mode ?? "off").Trim().ToLowerInvariant() switch
        {
            "off" => MailMode.Off,
            "graph" => MailMode.Graph,
            "eml" => MailMode.Eml,
            _ => (MailMode?)null,
        };
        if (mode is null)
        {
            issues.Add("mode must be off, graph or eml");
        }

        var interval = dto.IntervalMinutes ?? 5;
        if (interval is < 1 or > 1440)
        {
            issues.Add("interval_minutes must be 1-1440");
        }

        var window = dto.InitialWindowDays ?? 30;
        if (window is < 1 or > 365)
        {
            issues.Add("initial_window_days must be 1-365");
        }

        GraphSettings? graph = null;
        if (dto.Graph is { } g)
        {
            if (g.TenantId is null || !TenantPattern().IsMatch(g.TenantId))
            {
                issues.Add("graph.tenant_id must be a GUID or a domain such as contoso.onmicrosoft.com");
            }

            if (g.ClientId is null || !Guid.TryParse(g.ClientId, out _))
            {
                issues.Add("graph.client_id must be the app registration's application (client) id GUID");
            }

            if (g.Mailbox is null || !MailboxPattern().IsMatch(g.Mailbox))
            {
                issues.Add("graph.mailbox must be the collector mailbox address");
            }

            var folder = string.IsNullOrWhiteSpace(g.Folder) ? "inbox" : g.Folder.Trim();
            if (!FolderPattern().IsMatch(folder))
            {
                issues.Add("graph.folder must be a well-known folder name (inbox) or a folder id");
            }

            graph = new GraphSettings(g.TenantId?.Trim() ?? string.Empty, g.ClientId?.Trim() ?? string.Empty, g.Mailbox?.Trim().ToLowerInvariant() ?? string.Empty, folder);
        }

        string? emlFolder = null;
        if (dto.Eml is { } e)
        {
            if (string.IsNullOrWhiteSpace(e.Folder))
            {
                issues.Add("eml.folder is required when the eml section is present");
            }
            else
            {
                emlFolder = Path.GetFullPath(e.Folder, Path.GetFullPath(baseDirectory));
            }
        }

        if (mode == MailMode.Graph && graph is null)
        {
            issues.Add("mode graph needs a graph section");
        }

        if (mode == MailMode.Eml && emlFolder is null)
        {
            issues.Add("mode eml needs an eml section with folder");
        }

        if (issues.Count > 0)
        {
            return new MailSettingsLoad(Off, sourceName, issues, FileFound: true);
        }

        return new MailSettingsLoad(
            new MailSettings(mode!.Value, TimeSpan.FromMinutes(interval), TimeSpan.FromDays(window), graph, emlFolder),
            sourceName,
            Array.Empty<string>(),
            FileFound: true);
    }

    private static MailSettingsLoad Fail(string source, string issue) => new(Off, source, [issue], FileFound: true);

    [GeneratedRegex(@"^([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}|[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+)$", RegexOptions.CultureInvariant)]
    private static partial Regex TenantPattern();

    [GeneratedRegex(@"^[^@\s/\\?#]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$", RegexOptions.CultureInvariant)]
    private static partial Regex MailboxPattern();

    [GeneratedRegex(@"^[A-Za-z0-9=_-]{1,512}$", RegexOptions.CultureInvariant)]
    private static partial Regex FolderPattern();
}

/// <summary>Outcome of loading <c>mail.yaml</c>. Invalid files yield <see cref="MailSettings.Off"/> plus issues; never a half-valid config.</summary>
public sealed record MailSettingsLoad(MailSettings Settings, string Source, IReadOnlyList<string> Issues, bool FileFound)
{
    public bool IsValid => Issues.Count == 0;

    public string Describe() => IsValid
        ? string.Create(CultureInfo.InvariantCulture, $"mail: mode={Settings.Mode.ToString().ToLowerInvariant()} interval={Settings.Interval.TotalMinutes}m")
        : $"mail: {Source}: " + string.Join("; ", Issues);
}

internal sealed class MailFileDto
{
    [YamlMember(Alias = "version")]
    public int Version { get; set; }

    [YamlMember(Alias = "mode")]
    public string? Mode { get; set; }

    [YamlMember(Alias = "interval_minutes")]
    public int? IntervalMinutes { get; set; }

    [YamlMember(Alias = "initial_window_days")]
    public int? InitialWindowDays { get; set; }

    [YamlMember(Alias = "graph")]
    public GraphDto? Graph { get; set; }

    [YamlMember(Alias = "eml")]
    public EmlDto? Eml { get; set; }
}

internal sealed class GraphDto
{
    [YamlMember(Alias = "tenant_id")]
    public string? TenantId { get; set; }

    [YamlMember(Alias = "client_id")]
    public string? ClientId { get; set; }

    [YamlMember(Alias = "mailbox")]
    public string? Mailbox { get; set; }

    [YamlMember(Alias = "folder")]
    public string? Folder { get; set; }
}

internal sealed class EmlDto
{
    [YamlMember(Alias = "folder")]
    public string? Folder { get; set; }
}

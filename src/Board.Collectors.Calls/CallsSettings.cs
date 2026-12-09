using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace Board.Collectors.Calls;

public enum CallsMode
{
    Off,
    Folder,
}

/// <summary>
/// Validated <c>config/calls.yaml</c> (D130). A missing file means: importer off, quick-log on, hotkey ctrl+alt+c,
/// country code 1. An invalid file means the same defaults plus a startup warning (never half-configured).
/// </summary>
public sealed record CallsSettings(
    CallsMode Mode,
    string? Folder,
    TimeSpan Interval,
    TimeSpan Window,
    string DefaultCountryCode,
    HotkeySpec? Hotkey,
    TimeSpan ReconcileWindow,
    int MinBillableSeconds)
{
    public const string FileName = "calls.yaml";

    public static CallsSettings Defaults { get; } = new(CallsMode.Off, null, TimeSpan.FromMinutes(10), TimeSpan.FromDays(30), "1", HotkeySpec.Default, TimeSpan.FromMinutes(15), 60);

    public static CallsSettingsLoad Load(string configDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configDirectory);
        var path = Path.Combine(configDirectory, FileName);
        return File.Exists(path)
            ? Parse(File.ReadAllText(path), configDirectory, path)
            : new CallsSettingsLoad(Defaults, path, [], FileFound: false);
    }

    public static CallsSettingsLoad Parse(string yaml, string baseDirectory, string sourceName = FileName)
    {
        CallsFileDto? dto;
        try
        {
            dto = new DeserializerBuilder().Build().Deserialize<CallsFileDto?>(yaml);
        }
        catch (YamlException ex)
        {
            return new CallsSettingsLoad(Defaults, sourceName, [$"invalid YAML or unknown field at line {ex.Start.Line}: {ex.Message}"], FileFound: true);
        }

        if (dto is null)
        {
            return new CallsSettingsLoad(Defaults, sourceName, ["file is empty"], FileFound: true);
        }

        var issues = new List<string>();
        if (dto.Version != 1)
        {
            issues.Add("version must be 1");
        }

        var mode = (dto.Mode ?? "off").Trim().ToLowerInvariant() switch
        {
            "off" => CallsMode.Off,
            "folder" => CallsMode.Folder,
            _ => (CallsMode?)null,
        };
        if (mode is null)
        {
            issues.Add("mode must be off or folder");
        }

        string? folder = null;
        if (!string.IsNullOrWhiteSpace(dto.Folder))
        {
            folder = Path.GetFullPath(dto.Folder.Trim(), Path.GetFullPath(baseDirectory));
        }
        else if (mode == CallsMode.Folder)
        {
            issues.Add("mode folder needs folder (where SMS Backup & Restore writes its call-log XML)");
        }

        var interval = dto.IntervalMinutes ?? 10;
        if (interval is < 1 or > 1440)
        {
            issues.Add("interval_minutes must be 1-1440");
        }

        var window = dto.WindowDays ?? 30;
        if (window is < 1 or > 365)
        {
            issues.Add("window_days must be 1-365");
        }

        var cc = (dto.DefaultCountryCode ?? "1").Trim().TrimStart('+');
        if (cc.Length is < 1 or > 3 || !cc.All(char.IsAsciiDigit) || cc[0] == '0')
        {
            issues.Add("default_country_code must be 1-3 digits, e.g. 1 for Canada/US");
        }

        HotkeySpec? hotkey = null;
        try
        {
            hotkey = HotkeySpec.Parse(dto.Hotkey ?? HotkeySpec.Default.Text);
        }
        catch (FormatException ex)
        {
            issues.Add("hotkey: " + ex.Message);
        }

        var recWindow = dto.Reconcile?.WindowMinutes ?? 15;
        if (recWindow is < 1 or > 240)
        {
            issues.Add("reconcile.window_minutes must be 1-240");
        }

        var minSeconds = dto.Reconcile?.MinSeconds ?? 60;
        if (minSeconds is < 0 or > 3600)
        {
            issues.Add("reconcile.min_seconds must be 0-3600");
        }

        if (issues.Count > 0)
        {
            return new CallsSettingsLoad(Defaults, sourceName, issues, FileFound: true);
        }

        return new CallsSettingsLoad(
            new CallsSettings(mode!.Value, folder, TimeSpan.FromMinutes(interval), TimeSpan.FromDays(window), cc, hotkey, TimeSpan.FromMinutes(recWindow), minSeconds),
            sourceName,
            [],
            FileFound: true);
    }
}

public sealed record CallsSettingsLoad(CallsSettings Settings, string Source, IReadOnlyList<string> Issues, bool FileFound)
{
    public bool IsValid => Issues.Count == 0;

    public string Describe() => IsValid
        ? string.Create(CultureInfo.InvariantCulture, $"calls: importer={Settings.Mode.ToString().ToLowerInvariant()} hotkey={Settings.Hotkey?.Text ?? "off"}")
        : $"calls: {Source}: " + string.Join("; ", Issues);
}

internal sealed class CallsFileDto
{
    [YamlMember(Alias = "version")]
    public int Version { get; set; }

    [YamlMember(Alias = "mode")]
    public string? Mode { get; set; }

    [YamlMember(Alias = "folder")]
    public string? Folder { get; set; }

    [YamlMember(Alias = "interval_minutes")]
    public int? IntervalMinutes { get; set; }

    [YamlMember(Alias = "window_days")]
    public int? WindowDays { get; set; }

    [YamlMember(Alias = "default_country_code")]
    public string? DefaultCountryCode { get; set; }

    [YamlMember(Alias = "hotkey")]
    public string? Hotkey { get; set; }

    [YamlMember(Alias = "reconcile")]
    public ReconcileDto? Reconcile { get; set; }
}

internal sealed class ReconcileDto
{
    [YamlMember(Alias = "window_minutes")]
    public int? WindowMinutes { get; set; }

    [YamlMember(Alias = "min_seconds")]
    public int? MinSeconds { get; set; }
}

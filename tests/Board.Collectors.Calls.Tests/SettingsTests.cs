namespace Board.Collectors.Calls.Tests;

public class SettingsTests
{
    [Fact]
    public void Missing_file_means_import_off_quick_log_on_default_hotkey()
    {
        using var dir = new TempDir();
        var load = CallsSettings.Load(dir.Path);

        Assert.True(load.IsValid);
        Assert.False(load.FileFound);
        Assert.Equal(CallsMode.Off, load.Settings.Mode);
        Assert.Equal("ctrl+alt+c", load.Settings.Hotkey!.Text);
        Assert.Equal("1", load.Settings.DefaultCountryCode);
    }

    [Fact]
    public void Full_file_parses_and_resolves_the_folder_against_the_config_directory()
    {
        var load = CallsSettings.Parse(
            """
            version: 1
            mode: folder
            folder: phone/calls
            interval_minutes: 5
            window_days: 14
            default_country_code: "+1"
            hotkey: ctrl+shift+f9
            reconcile:
              window_minutes: 20
              min_seconds: 90
            """,
            "/cfg");

        Assert.True(load.IsValid, load.Describe());
        var s = load.Settings;
        Assert.Equal(CallsMode.Folder, s.Mode);
        Assert.Equal(Path.GetFullPath("/cfg/phone/calls"), s.Folder);
        Assert.Equal(TimeSpan.FromMinutes(5), s.Interval);
        Assert.Equal(TimeSpan.FromDays(14), s.Window);
        Assert.Equal("1", s.DefaultCountryCode);
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Shift, s.Hotkey!.Modifiers);
        Assert.Equal(0x78, s.Hotkey.VirtualKey);
        Assert.Equal(TimeSpan.FromMinutes(20), s.ReconcileWindow);
        Assert.Equal(90, s.MinBillableSeconds);
    }

    [Theory]
    [InlineData("version: 2\n", "version")]
    [InlineData("version: 1\nmode: sync\n", "mode")]
    [InlineData("version: 1\nmode: folder\n", "folder")]
    [InlineData("version: 1\nhotkey: shift+c\n", "hotkey")]
    [InlineData("version: 1\nhotkey: ctrl+alt+enter\n", "hotkey")]
    [InlineData("version: 1\ndefault_country_code: \"0\"\n", "default_country_code")]
    [InlineData("version: 1\nreconcile:\n  window_minutes: 0\n", "window_minutes")]
    [InlineData("version: 1\npassword: x\n", "unknown field")]
    public void Invalid_files_fall_back_to_defaults_with_an_issue(string yaml, string expected)
    {
        var load = CallsSettings.Parse(yaml, "/cfg");

        Assert.False(load.IsValid);
        Assert.Contains(load.Issues, i => i.Contains(expected, StringComparison.Ordinal));
        Assert.Equal(CallsSettings.Defaults, load.Settings);
    }

    [Theory]
    [InlineData("ctrl+alt+c", HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x43)]
    [InlineData("win+1", HotkeyModifiers.Win, 0x31)]
    [InlineData("Alt+F24", HotkeyModifiers.Alt, 0x87)]
    public void Hotkeys_parse(string text, HotkeyModifiers mods, int vk)
    {
        var spec = HotkeySpec.Parse(text)!;
        Assert.Equal(mods, spec.Modifiers);
        Assert.Equal(vk, spec.VirtualKey);
    }

    [Fact]
    public void Hotkey_off_disables_it()
    {
        Assert.Null(HotkeySpec.Parse("off"));
        Assert.Throws<FormatException>(() => HotkeySpec.Parse("ctrl+ctrl+c"));
        Assert.Throws<FormatException>(() => HotkeySpec.Parse("c"));
    }
}

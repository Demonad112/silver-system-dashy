namespace Board.Collectors.Mail.Tests;

public sealed class MailSettingsTests
{
    private const string GraphYaml = """
        version: 1
        mode: graph
        interval_minutes: 10
        graph:
          tenant_id: 00000000-0000-0000-0000-000000000001
          client_id: 00000000-0000-0000-0000-000000000002
          mailbox: Collector@msp.example
        """;

    [Fact]
    public void Missing_file_means_off_and_valid()
    {
        using var dir = new TempDir();
        var load = MailSettings.Load(dir.Path);
        Assert.True(load.IsValid);
        Assert.False(load.FileFound);
        Assert.Equal(MailMode.Off, load.Settings.Mode);
    }

    [Fact]
    public void Parses_graph_mode_with_defaults()
    {
        var load = MailSettings.Parse(GraphYaml, "/cfg");
        Assert.True(load.IsValid, string.Join(";", load.Issues));
        var s = load.Settings;
        Assert.Equal(MailMode.Graph, s.Mode);
        Assert.Equal(TimeSpan.FromMinutes(10), s.Interval);
        Assert.Equal(TimeSpan.FromDays(30), s.InitialWindow);
        Assert.Equal("collector@msp.example", s.Graph!.Mailbox);
        Assert.Equal("inbox", s.Graph.Folder);
    }

    [Fact]
    public void Fixture_config_is_eml_mode_with_a_folder_relative_to_the_config_directory()
    {
        var load = MailSettings.Load(Repo.Mail("config"));
        Assert.True(load.IsValid, string.Join(";", load.Issues));
        Assert.Equal(MailMode.Eml, load.Settings.Mode);
        Assert.Equal(Path.GetFullPath(Repo.Mail("eml")), load.Settings.EmlFolder);
    }

    [Fact]
    public void Relative_config_directories_resolve_against_the_working_directory()
    {
        var load = MailSettings.Parse("version: 1\nmode: eml\neml:\n  folder: ../eml\n", Path.Combine("testdata", "mail", "config"));
        Assert.True(load.IsValid, string.Join(";", load.Issues));
        Assert.Equal(Path.GetFullPath(Path.Combine("testdata", "mail", "eml")), load.Settings.EmlFolder);
    }

    [Theory]
    [InlineData("version: 1\nmode: graph\n", "needs a graph section")]
    [InlineData("version: 1\nmode: eml\n", "needs an eml section")]
    [InlineData("version: 2\nmode: off\n", "version must be 1")]
    [InlineData("version: 1\nmode: imap\n", "mode must be")]
    [InlineData("version: 1\nmode: off\ninterval_minutes: 0\n", "interval_minutes")]
    [InlineData("version: 1\nmode: off\nunknown_field: 1\n", "unknown field")]
    [InlineData("version: 1\nmode: graph\ngraph:\n  tenant_id: 'x/../evil'\n  client_id: 00000000-0000-0000-0000-000000000002\n  mailbox: c@msp.example\n", "tenant_id")]
    [InlineData("version: 1\nmode: graph\ngraph:\n  tenant_id: contoso.onmicrosoft.com\n  client_id: nope\n  mailbox: c@msp.example\n", "client_id")]
    [InlineData("version: 1\nmode: graph\ngraph:\n  tenant_id: contoso.onmicrosoft.com\n  client_id: 00000000-0000-0000-0000-000000000002\n  mailbox: 'a/b@x'\n", "mailbox")]
    [InlineData("version: 1\nmode: graph\ngraph:\n  tenant_id: contoso.onmicrosoft.com\n  client_id: 00000000-0000-0000-0000-000000000002\n  mailbox: c@msp.example\n  folder: '../x'\n", "folder")]
    [InlineData("", "empty")]
    public void Invalid_files_turn_mail_off_with_a_reason(string yaml, string expected)
    {
        var load = MailSettings.Parse(yaml, "/cfg");
        Assert.False(load.IsValid);
        Assert.Equal(MailMode.Off, load.Settings.Mode);
        Assert.Contains(load.Issues, i => i.Contains(expected, StringComparison.OrdinalIgnoreCase));
    }
}

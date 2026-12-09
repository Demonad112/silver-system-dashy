using System.Text;
using Board.Core.Calls;

namespace Board.Collectors.Calls.Tests;

public class XmlImportTests
{
    private static CallLogRead ReadFixture(string name)
    {
        using var s = File.OpenRead(Repo.Calls(name));
        return SmsBackupXmlReader.Read(s);
    }

    [Fact]
    public void Reads_number_date_duration_and_type_from_the_fixture()
    {
        var read = ReadFixture("sms-backup-calls.xml");

        Assert.Equal(11, read.Calls.Count);
        Assert.Equal(0, read.SkippedElements);
        var first = read.Calls[0];
        Assert.Equal("4035550100", first.Number);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero), first.At);
        Assert.Equal(754, first.DurationSeconds);
        Assert.Equal(CallDirection.Outgoing, first.Direction);
        Assert.Equal(
            [CallDirection.Outgoing, CallDirection.Incoming, CallDirection.Missed, CallDirection.Outgoing, CallDirection.Incoming, CallDirection.Missed, CallDirection.Incoming, CallDirection.Outgoing, CallDirection.Rejected, CallDirection.Voicemail, CallDirection.Incoming],
            read.Calls.Select(c => c.Direction));
    }

    [Fact]
    public void Unknown_attributes_and_elements_are_tolerated_and_a_dateless_call_is_skipped()
    {
        var read = ReadFixture("sms-backup-calls-newer-app.xml");

        Assert.Equal(12, read.Calls.Count);
        Assert.Equal(1, read.SkippedElements);
    }

    [Fact]
    public void Contact_names_never_leave_the_reader()
    {
        var props = typeof(RawCall).GetProperties().Select(p => p.Name.ToLowerInvariant()).ToList();
        Assert.DoesNotContain(props, p => p.Contains("name", StringComparison.Ordinal) || p.Contains("contact", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("truncated.xml")]
    [InlineData("sms-backup-messages.xml")]
    public void Truncated_files_and_sms_exports_are_refused(string name)
    {
        Assert.Throws<InvalidDataException>(() => ReadFixture(name));
    }

    [Fact]
    public void Dtds_and_external_entities_are_refused()
    {
        const string xml = """
            <?xml version="1.0"?>
            <!DOCTYPE calls [<!ENTITY x SYSTEM "file:///etc/passwd">]>
            <calls><call number="&x;" date="1764601200000" duration="1" type="1" /></calls>
            """;
        using var s = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        Assert.Throws<InvalidDataException>(() => SmsBackupXmlReader.Read(s));
    }

    [Theory]
    [InlineData("date=\"abc\" duration=\"1\" type=\"1\"")]
    [InlineData("date=\"-5\" duration=\"1\" type=\"1\"")]
    [InlineData("date=\"1764601200000\" duration=\"-1\" type=\"1\"")]
    [InlineData("date=\"1764601200000\" duration=\"999999\" type=\"1\"")]
    public void Bad_call_elements_are_skipped_not_fatal(string attrs)
    {
        var xml = $"<calls><call number=\"4035550100\" {attrs} /><call number=\"4035550100\" date=\"1764601200000\" duration=\"5\" type=\"9\" /></calls>";
        using var s = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var read = SmsBackupXmlReader.Read(s);

        Assert.Equal(1, read.SkippedElements);
        Assert.Equal(CallDirection.Other, Assert.Single(read.Calls).Direction);
    }
}

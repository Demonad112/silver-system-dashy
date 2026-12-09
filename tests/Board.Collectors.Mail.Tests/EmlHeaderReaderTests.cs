using System.Text;
using Board.Collectors.Mail.Eml;

namespace Board.Collectors.Mail.Tests;

public sealed class EmlHeaderReaderTests
{
    private static MailMessageMeta Parse(string text) => EmlHeaderReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Reads_headers_and_stops_at_the_blank_line()
    {
        var meta = Parse("Message-ID: <a@x.example>\r\nFrom: A <A@X.example>\r\nSubject: Hello\r\nDate: Tue, 1 Dec 2026 08:00:00 +0000\r\n\r\nSubject: not a header\r\nbody");
        Assert.Equal(new MailMessageMeta("<a@x.example>", "a@x.example", "Hello", new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero)), meta);
    }

    [Fact]
    public void Does_not_read_past_the_header_block()
    {
        var bytes = Encoding.UTF8.GetBytes("Message-ID: <a@x.example>\nDate: 1 Dec 2026 08:00 +0000\n\nBODY");
        var stream = new MemoryStream(bytes);
        EmlHeaderReader.Read(stream);
        Assert.Equal(bytes.Length - 4, stream.Position);
    }

    [Theory]
    [InlineData("Subject: plain", "plain")]
    [InlineData("Subject: folded\r\n  across lines", "folded across lines")]
    [InlineData("Subject: =?UTF-8?Q?caf=C3=A9_menu?=", "café menu")]
    [InlineData("Subject: =?utf-8?b?w6lsw6h2ZQ==?=", "élève")]
    [InlineData("Subject: =?ISO-8859-1?Q?a=E9?= =?ISO-8859-1?Q?b?=", "aéb")]
    [InlineData("Subject: =?windows-1252?Q?=93quoted=94?=", "“quoted”")]
    [InlineData("Subject: =?x-unknown?Q?raw?=", "=?x-unknown?Q?raw?=")]
    [InlineData("Subject: Café raw utf8", "Café raw utf8")]
    public void Decodes_subjects(string header, string expected)
    {
        Assert.Equal(expected, Parse($"Message-ID: <a@x.example>\r\nDate: 1 Dec 2026 08:00 +0000\r\n{header}\r\n\r\n").Subject);
    }

    [Theory]
    [InlineData("Tue, 1 Dec 2026 08:00:00 +0000", "2026-12-01T08:00:00Z")]
    [InlineData("1 Dec 2026 01:00:00 -0700", "2026-12-01T08:00:00Z")]
    [InlineData("Tue, 01 Dec 26 08:00 GMT", "2026-12-01T08:00:00Z")]
    [InlineData("Tue,  1 Dec 2026 03:00:00 EST (Eastern)", "2026-12-01T08:00:00Z")]
    [InlineData("Tue, 1 Dec 2026 08:00:00 XYZ", "2026-12-01T08:00:00Z")]
    public void Parses_dates(string date, string expectedUtc)
    {
        Assert.Equal(DateTimeOffset.Parse(expectedUtc, System.Globalization.CultureInfo.InvariantCulture), EmlHeaderReader.ParseDate(date));
    }

    [Theory]
    [InlineData("not a date")]
    [InlineData("31 Feb 2026 08:00:00 +0000")]
    [InlineData("1 Foo 2026 08:00:00 +0000")]
    [InlineData("1 Dec 2026 08:00:00 +9999")]
    public void Rejects_bad_dates(string date) => Assert.Null(EmlHeaderReader.ParseDate(date));

    [Fact]
    public void Prefers_the_topmost_received_date_over_date()
    {
        var meta = Parse("Received: by b.example; Tue, 1 Dec 2026 09:00:00 +0000\r\nReceived: by a.example; Tue, 1 Dec 2026 08:59:00 +0000\r\nDate: Tue, 1 Dec 2026 07:00:00 +0000\r\nMessage-ID: <a@x.example>\r\n\r\n");
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), meta.ReceivedAt);
    }

    [Theory]
    [InlineData("Name <User@Example.COM>", "user@example.com")]
    [InlineData("user@example.com", "user@example.com")]
    [InlineData("\"Last, First\" <first@example.com>", "first@example.com")]
    [InlineData("undisclosed-recipients:;", null)]
    [InlineData("<@>", null)]
    [InlineData("", null)]
    public void Parses_sender_address(string from, string? expected) => Assert.Equal(expected, EmlHeaderReader.ParseAddress(from));

    [Theory]
    [InlineData(" <abc@x.example> ", "<abc@x.example>")]
    [InlineData("abc@x.example", "<abc@x.example>")]
    [InlineData("<abc@x.example> <def@x.example>", "<abc@x.example>")]
    [InlineData("no at sign", null)]
    public void Normalises_message_ids(string raw, string? expected) => Assert.Equal(expected, EmlHeaderReader.NormalizeMessageId(raw));

    [Theory]
    [InlineData("From: a@x.example\r\nDate: 1 Dec 2026 08:00 +0000\r\n\r\n")]
    [InlineData("Message-ID: <a@x.example>\r\nDate: someday\r\n\r\n")]
    [InlineData(" continuation first\r\n\r\n")]
    [InlineData("no colon line\r\n\r\n")]
    [InlineData("")]
    public void Malformed_messages_throw_invalid_data(string text) => Assert.Throws<InvalidDataException>(() => Parse(text));

    [Fact]
    public void Oversized_header_blocks_are_rejected()
    {
        var huge = "X-Pad: " + new string('a', EmlHeaderReader.MaxHeaderBytes) + "\r\n\r\n";
        Assert.Throws<InvalidDataException>(() => Parse(huge));
    }

    [Fact]
    public void Latin1_raw_headers_fall_back_cleanly()
    {
        var bytes = Encoding.Latin1.GetBytes("Message-ID: <a@x.example>\r\nDate: 1 Dec 2026 08:00 +0000\r\nSubject: café\r\n\r\n");
        Assert.Equal("café", EmlHeaderReader.Read(new MemoryStream(bytes)).Subject);
    }
}

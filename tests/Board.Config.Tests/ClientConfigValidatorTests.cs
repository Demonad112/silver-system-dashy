using Board.Config;
using Board.Core.Clients;

namespace Board.Config.Tests;

public class ClientConfigValidatorTests
{
    private const string Minimal = "id: acme-co\nname: Acme Co\n";

    [Fact]
    public void Minimal_IsValid_WithDefaults()
    {
        var r = ClientConfigValidator.Validate(Minimal);

        Assert.True(r.IsValid);
        Assert.Equal(PrivacyTier.Standard, r.Config!.Tier);
        Assert.Equal(CollectionMode.Api, r.Config.Mode);
        Assert.False(r.Config.Vip);
        Assert.Empty(r.Config.Domains);
    }

    [Fact]
    public void Full_ParsesAllFields()
    {
        var r = ClientConfigValidator.Validate("""
            id: acme-co
            name: Acme Co
            tier: strict
            mode: mail-only
            vip: true
            domains: [acme.example]
            vip_senders: [boss@acme.example]
            device_aliases: [SRV-01]
            datto_site: acme-site
            cw_company: ACME
            keywords: ["no dispatch"]
            """);

        Assert.True(r.IsValid);
        var c = r.Config!;
        Assert.Equal(PrivacyTier.Strict, c.Tier);
        Assert.Equal(CollectionMode.MailOnly, c.Mode);
        Assert.True(c.Vip);
        Assert.Equal(["acme.example"], c.Domains);
        Assert.Equal("acme-site", c.DattoSite);
        Assert.Equal(new ClientRecord("acme-co", "Acme Co", PrivacyTier.Strict, CollectionMode.MailOnly, true), c.ToRecord());
    }

    [Fact]
    public void Phones_AreParsed_AsWritten()
    {
        var r = ClientConfigValidator.Validate(Minimal + "phones: ['+1 (403) 555-0100', '403.555.0199']\n");

        Assert.True(r.IsValid, string.Join("; ", r.Issues.Select(i => i.Path + " " + i.Message)));
        Assert.Equal(["+1 (403) 555-0100", "403.555.0199"], r.Config!.PhoneNumbers);
    }

    [Fact]
    public void Phones_DefaultToEmpty()
    {
        Assert.Empty(ClientConfigValidator.Validate(Minimal).Config!.PhoneNumbers);
    }

    public static TheoryData<string, string, string> Invalid => new()
    {
        { "unknown field", Minimal + "colour: red\n", "colour" },
        { "missing id", "name: Acme\n", "id" },
        { "missing name", "id: acme-co\n", "name" },
        { "bad id uppercase", "id: Acme\nname: A\n", "id" },
        { "bad id spaces", "id: a b\nname: A\n", "id" },
        { "bad id too short", "id: a\nname: A\n", "id" },
        { "bad tier", Minimal + "tier: gold\n", "tier" },
        { "bad mode", Minimal + "mode: both\n", "mode" },
        { "bad domain", Minimal + "domains: [not a domain]\n", "domains[0]" },
        { "bad sender", Minimal + "vip_senders: [nope]\n", "vip_senders[0]" },
        { "phone with letters", Minimal + "phones: ['403-555-CALL']\n", "phones[0]" },
        { "phone too short", Minimal + "phones: ['555-01']\n", "phones[0]" },
        { "phone too long", Minimal + "phones: ['+1 403 555 0100 1234 5']\n", "phones[0]" },
        { "empty alias", Minimal + "device_aliases: ['']\n", "device_aliases[0]" },
        { "vip wrong type", Minimal + "vip: [1]\n", "$" },
        { "not a mapping", "- a\n- b\n", "$" },
        { "bad yaml", "id: [unclosed\n", "$" },
        { "two documents", "id: a1\nname: A\n---\nid: b1\nname: B\n", "$" },
        { "secret-named field", Minimal + "password: hunter2\n", "password" },
        { "api_key field", Minimal + "api_key: x\n", "api_key" },
        { "jwt value", Minimal + "datto_site: eyJhbGciOiJIUzI1NiJ9" + ".eyJzdWIiOiIxMjM0NTY3ODkwIn0" + ".abcdefghijk\n", "datto_site" },
        { "private key value", Minimal + "keywords: ['-----BEGIN RSA PRIVATE KEY-----']\n", "keywords[0]" },
        { "aws key value", Minimal + "cw_company: AKIA" + "ABCDEFGHIJKLMNOP\n", "cw_company" },
        { "github token value", Minimal + "cw_company: ghp" + "_abcdefghijklmnopqrstuvwxyz0123456789\n", "cw_company" },
        { "long opaque token", Minimal + "datto_site: 9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08\n", "datto_site" },
        { "url credentials", Minimal + "keywords: ['https://user:pass@host.example/x']\n", "keywords[0]" },
        { "bearer value", Minimal + "keywords: ['Bearer abcdefgh12345678']\n", "keywords[0]" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Invalid_IsRejected_WithPath(string label, string yaml, string path)
    {
        var r = ClientConfigValidator.Validate(yaml);

        Assert.False(r.IsValid, label);
        Assert.Null(r.Config);
        Assert.Contains(r.Issues, i => i.Path == path);
    }

    [Fact]
    public void Issues_NeverEchoTheSecretValue()
    {
        const string secret = "ghp" + "_abcdefghijklmnopqrstuvwxyz0123456789";

        var r = ClientConfigValidator.Validate(Minimal + $"cw_company: {secret}\n");

        Assert.DoesNotContain(r.Issues, i => i.Message.Contains(secret, StringComparison.Ordinal) || i.Path.Contains(secret, StringComparison.Ordinal));
    }

    [Fact]
    public void MultipleProblems_AreAllReported()
    {
        var r = ClientConfigValidator.Validate("id: Bad Id\nname: A\ntier: gold\nmode: x\nextra: 1\n");

        Assert.True(r.Issues.Count >= 4);
    }

    [Theory]
    [InlineData("MyServer01", false)]
    [InlineData("no dispatch", false)]
    [InlineData("acme-site", false)]
    [InlineData("a-hostname-with-dashes-that-is-long.example.com", false)]
    [InlineData("Basic dXNlcjpwYXNzd29yZA==", true)]
    [InlineData("xoxb-1234", true)]
    [InlineData("sk-abc", true)]
    public void SecretDetector_Cases(string value, bool expected)
    {
        Assert.Equal(expected, SecretDetector.LooksLikeSecret(value));
    }
}

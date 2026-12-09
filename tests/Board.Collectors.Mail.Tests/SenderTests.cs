using Board.Platform.Secrets;

namespace Board.Collectors.Mail.Tests;

public sealed class SenderTests
{
    private static readonly SenderMatcher Matcher = new(Fixtures.Clients());

    [Theory]
    [InlineData("dana@alder-roofing.example", "alder-roofing", MatchKind.Domain)]
    [InlineData("DANA@Alder-Roofing.Example", "alder-roofing", MatchKind.Domain)]
    [InlineData("ops@mx.birch-plumbing.example", "birch-plumbing", MatchKind.Domain)]
    [InlineData("it@mail.cedar-group.example", "cedar-electric", MatchKind.Domain)]
    [InlineData("it@cedar-group.example", null, MatchKind.None)]
    [InlineData("owner.alder@freemail.example", "alder-roofing", MatchKind.VipAddress)]
    [InlineData("someone.else@freemail.example", null, MatchKind.None)]
    [InlineData("front@shared-office.example", null, MatchKind.Ambiguous)]
    [InlineData("x@notalder-roofing.example", null, MatchKind.None)]
    [InlineData(null, null, MatchKind.None)]
    [InlineData("not-an-address", null, MatchKind.None)]
    public void Matches_senders_to_clients(string? address, string? client, MatchKind kind)
    {
        Assert.Equal(new SenderMatch(client, kind), Matcher.Match(address));
    }

    [Fact]
    public void Longest_domain_wins()
    {
        var clients = Fixtures.Clients().Select(c => c.Id == "birch-plumbing" ? c with { Domains = ["sub.alder-roofing.example"] } : c).ToList();
        var m = new SenderMatcher(clients);
        Assert.Equal("birch-plumbing", m.Match("a@x.sub.alder-roofing.example").ClientId);
        Assert.Equal("alder-roofing", m.Match("a@alder-roofing.example").ClientId);
    }

    [Fact]
    public void Hash_is_stable_case_insensitive_and_hides_the_address()
    {
        var secrets = new InMemorySecretStore();
        var a = new SenderHasher(secrets);
        var b = new SenderHasher(secrets);
        var h = a.Hash("Dana@Alder-Roofing.example");
        Assert.NotNull(h);
        Assert.Equal(32, h!.Length);
        Assert.Equal(h, b.Hash(" dana@alder-roofing.example "));
        Assert.DoesNotContain("alder", h, StringComparison.Ordinal);
        Assert.Null(a.Hash(null));
        Assert.Null(a.Hash("  "));
    }

    [Fact]
    public void Hash_key_is_created_once_and_differs_per_install()
    {
        var s1 = new InMemorySecretStore();
        var s2 = new InMemorySecretStore();
        var h1 = new SenderHasher(s1).Hash("a@b.example");
        var stored = s1.Get(SenderHasher.KeyName);
        Assert.NotNull(stored);
        _ = new SenderHasher(s1);
        Assert.Equal(stored, s1.Get(SenderHasher.KeyName));
        Assert.NotEqual(h1, new SenderHasher(s2).Hash("a@b.example"));
    }

    [Fact]
    public void Short_hash_keys_are_refused()
    {
        var s = new InMemorySecretStore();
        s.Set(SenderHasher.KeyName, Convert.ToBase64String(new byte[8]));
        Assert.Throws<InvalidOperationException>(() => new SenderHasher(s));
    }

    [Fact]
    public void Vip_sender_hashes_match_event_sender_hashes()
    {
        var secrets = Fixtures.Secrets();
        var hasher = new SenderHasher(secrets);
        var factory = new MailEventFactory(Matcher, hasher);
        var ev = factory.Create(new MailMessageMeta("<v@freemail.example>", "owner.alder@freemail.example", "hi", Fixtures.Now));
        Assert.Contains(ev.SenderHash!, hasher.HashAll(Fixtures.Clients().Single(c => c.Id == "alder-roofing").VipSenders));
    }
}

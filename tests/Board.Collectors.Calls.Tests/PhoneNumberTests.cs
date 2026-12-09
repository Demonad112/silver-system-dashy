using Board.Platform.Secrets;

namespace Board.Collectors.Calls.Tests;

public class PhoneNumberTests
{
    [Theory]
    [InlineData("4035550100", "+14035550100")]
    [InlineData("(403) 555-0100", "+14035550100")]
    [InlineData("403.555.0100", "+14035550100")]
    [InlineData("1-403-555-0100", "+14035550100")]
    [InlineData("+1 403 555 0100", "+14035550100")]
    [InlineData("011 44 20 7946 0000", "+442079460000")]
    [InlineData("0044 20 7946 0000", "+442079460000")]
    [InlineData("+44 20 7946 0000", "+442079460000")]
    public void Normalizes_north_american_and_international_numbers(string raw, string expected) =>
        Assert.Equal(expected, PhoneNumber.Normalize(raw, "1"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("-2")]
    [InlineData("Private")]
    [InlineData("555-0100")]
    [InlineData("611")]
    [InlineData("+1234567")]
    [InlineData("+1234567890123456")]
    public void Private_short_or_invalid_numbers_normalize_to_null(string? raw) =>
        Assert.Null(PhoneNumber.Normalize(raw, "1"));

    [Fact]
    public void Other_country_codes_drop_the_trunk_zero()
    {
        Assert.Equal("+442079460000", PhoneNumber.Normalize("020 7946 0000", "44"));
    }

    [Fact]
    public void Hash_is_stable_per_key_and_differs_across_installs()
    {
        var secrets = new InMemorySecretStore();
        var a = new NumberHasher(secrets);
        var again = new NumberHasher(secrets);
        var other = new NumberHasher(new InMemorySecretStore());

        Assert.Equal(a.Hash("+14035550100"), again.Hash("+14035550100"));
        Assert.NotEqual(a.Hash("+14035550100"), other.Hash("+14035550100"));
        Assert.Matches("^[0-9a-f]{32}$", a.Hash("+14035550100"));
        Assert.NotNull(secrets.Get(NumberHasher.KeyName));
    }

    [Fact]
    public void Matcher_maps_numbers_written_any_way_and_refuses_shared_numbers()
    {
        var m = new NumberMatcher(Fixtures.Clients, "1");
        Assert.Equal("acme", m.Match("+14035550100"));
        Assert.Equal("acme", m.Match("+14035550101"));
        Assert.Equal("bir", m.Match("+15875550150"));
        Assert.Null(m.Match("+14035550199"));
        Assert.Null(m.Match(null));

        var shared = new NumberMatcher(
        [
            Fixtures.Clients[0],
            Fixtures.Clients[1] with { Phones = ["403 555 0100", "not-a-number-12"] },
        ], "1");
        Assert.Null(shared.Match("+14035550100"));
        Assert.Equal(1, shared.SharedCount);
        Assert.Equal(1, shared.InvalidCount);
    }

    [Fact]
    public void Factory_keeps_only_hash_and_last4()
    {
        var f = Fixtures.Factory();
        var (ev, call) = f.FromImport(new RawCall("(403) 555-0100", Fixtures.Now, 754, Board.Core.Calls.CallDirection.Outgoing));

        Assert.Equal("acme", ev.ClientId);
        Assert.Equal("0100", call.Last4);
        Assert.Equal(ev.SenderHash, call.NumberHash);
        Assert.Equal("Outgoing call, 13 min (…0100)", ev.Subject);
        Assert.DoesNotContain("403", ev.Pointer.Id, StringComparison.Ordinal);
        Assert.DoesNotContain("5550100", ev.Subject + ev.Pointer.Id + ev.Id, StringComparison.Ordinal);
    }
}

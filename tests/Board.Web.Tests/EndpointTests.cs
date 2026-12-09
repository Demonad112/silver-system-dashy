using System.Net;
using System.Text.RegularExpressions;
using Board.Web.Security;

namespace Board.Web.Tests;

public class EndpointTests
{
    public static TheoryData<string> Views => new() { "/", "/timeline", "/timeline?noise=1", "/tiles", "/clients/ald" };

    [Theory]
    [MemberData(nameof(Views))]
    public async Task Every_view_renders_and_is_audited(string path)
    {
        await using var h = await WebHarness.StartAsync();

        var res = await h.Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/html", res.Content.Headers.ContentType?.MediaType);
        var view = Assert.Single(h.Audit.Records);
        Assert.Equal("view", view.Action);
        Assert.Equal("owner", view.UserId);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public async Task Every_view_sends_strict_csp_and_no_store(string path)
    {
        await using var h = await WebHarness.StartAsync();

        var res = await h.Client.GetAsync(path);

        Assert.Equal(BoardSecurityMiddleware.ContentSecurityPolicy, string.Join(";", res.Headers.GetValues("Content-Security-Policy")));
        Assert.DoesNotContain("unsafe-inline", BoardSecurityMiddleware.ContentSecurityPolicy, StringComparison.Ordinal);
        Assert.DoesNotContain("http", BoardSecurityMiddleware.ContentSecurityPolicy, StringComparison.Ordinal);
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());

        // "no-referrer" would make Chromium send "Origin: null" on form posts and break every action.
        Assert.Equal("same-origin", res.Headers.GetValues("Referrer-Policy").Single());
        Assert.True(res.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public async Task Markup_has_no_inline_script_style_or_external_urls(string path)
    {
        await using var h = await WebHarness.StartAsync();

        var html = await h.Client.GetStringAsync(path);

        Assert.DoesNotMatch(new Regex("<script(?![^>]*\\ssrc=\"/assets/)", RegexOptions.IgnoreCase), html);
        Assert.DoesNotMatch(new Regex("<style", RegexOptions.IgnoreCase), html);
        Assert.DoesNotMatch(new Regex("\\sstyle=", RegexOptions.IgnoreCase), html);
        Assert.DoesNotMatch(new Regex("\\son[a-z]+=", RegexOptions.IgnoreCase), html);
        Assert.DoesNotMatch(new Regex("(src|href|action)=\"(https?:)?//", RegexOptions.IgnoreCase), html);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public async Task Pages_have_language_title_one_h1_and_skip_link(string path)
    {
        await using var h = await WebHarness.StartAsync();

        var html = await h.Client.GetStringAsync(path);

        Assert.Contains("<html lang=\"en\">", html, StringComparison.Ordinal);
        Assert.Matches("<title>[^<]+</title>", html);
        Assert.Single(Regex.Matches(html, "<h1[ >]"));
        Assert.Contains("href=\"#main\"", html, StringComparison.Ordinal);
        foreach (Match m in Regex.Matches(html, "<(input|select|textarea) id=\"([^\"]+)\""))
        {
            Assert.Contains($"<label for=\"{m.Groups[2].Value}\"", html, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Views))]
    public async Task Levels_are_never_colour_only(string path)
    {
        await using var h = await WebHarness.StartAsync();

        var html = await h.Client.GetStringAsync(path);

        var badges = Regex.Matches(html, "class=\"lvl lvl-(red|amber)\"").Count;
        var labelled = Regex.Matches(html, "class=\"lvl lvl-(red|amber)\"><span aria-hidden=\"true\">.</span> (RED|AMBER)</span>").Count;
        Assert.True(badges > 0, "expected red or amber badges");
        Assert.Equal(badges, labelled);
    }

    [Fact]
    public async Task Subjects_are_html_encoded()
    {
        await using var h = await WebHarness.StartAsync();

        var html = await h.Client.GetStringAsync("/timeline");

        Assert.DoesNotContain("<script>alert(1)</script>", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("Birch &lt;Plumbing&gt; &amp; Co", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Assets_are_served_and_unknown_assets_404()
    {
        await using var h = await WebHarness.StartAsync();

        var css = await h.Client.GetAsync("/assets/app.css");
        var js = await h.Client.GetAsync("/assets/app.js");
        var other = await h.Client.GetAsync("/assets/evil.js");

        Assert.Equal("text/css", css.Content.Headers.ContentType?.MediaType);
        Assert.Equal("text/javascript", js.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        var script = await js.Content.ReadAsStringAsync();
        Assert.DoesNotContain("http", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("eval(", script, StringComparison.Ordinal);
        var style = await css.Content.ReadAsStringAsync();
        Assert.Contains("prefers-reduced-motion: reduce", style, StringComparison.Ordinal);
        Assert.DoesNotContain("url(", style, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_client_is_404()
    {
        await using var h = await WebHarness.StartAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.GetAsync("/clients/nope")).StatusCode);
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("192.168.1.10")]
    [InlineData("127.0.0.1.nip.io")]
    public async Task Non_loopback_host_header_is_refused(string host)
    {
        await using var h = await WebHarness.StartAsync();
        var req = new HttpRequestMessage(HttpMethod.Get, "/");
        req.Headers.Host = host;

        var res = await h.Client.SendAsync(req);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Empty(h.Audit.Records);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://evil.example")]
    [InlineData("http://127.0.0.1:9999")]
    [InlineData("null")]
    public async Task Posts_without_same_origin_are_refused(string? origin)
    {
        await using var h = await WebHarness.StartAsync();

        var res = await h.PostFormAsync("/lock", origin: origin);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Empty(h.Audit.Records);
        Assert.DoesNotContain("Board locked", await h.Client.GetStringAsync("/"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cross_site_fetch_metadata_is_refused_even_with_origin()
    {
        await using var h = await WebHarness.StartAsync();
        var req = new HttpRequestMessage(HttpMethod.Post, "/lock") { Content = new FormUrlEncodedContent([]) };
        req.Headers.Add("Origin", WebHarness.Origin);
        req.Headers.Add("Sec-Fetch-Site", "cross-site");

        Assert.Equal(HttpStatusCode.Forbidden, (await h.Client.SendAsync(req)).StatusCode);
    }
}

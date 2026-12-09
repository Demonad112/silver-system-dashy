using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Board.Platform.Hosting;
using Microsoft.AspNetCore.Http;

namespace Board.Platform.Tests;

public sealed class LocalHostTests
{
    private sealed class CountingCache : IClearableCache
    {
        public int Cleared { get; private set; }

        public void Clear() => Cleared++;
    }

    private static async Task<(LocalHost Host, Env Env, SessionLock Lock, CountingCache Cache)> StartAsync()
    {
        var env = await Env.CreateAsync();
        var cache = new CountingCache();
        var sessionLock = new SessionLock([cache]);
        var host = await LocalHost.StartAsync(new LocalHostOptions(), sessionLock, env.Audit, null, CancellationToken.None);
        return (host, env, sessionLock, cache);
    }

    private static HttpClient NewClient() => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

    private static HttpRequestMessage Req(LocalHost host, HttpMethod method, string path, string? token = null, string? hostHeader = null, string? origin = null)
    {
        var req = new HttpRequestMessage(method, new Uri(host.BaseUri, path));
        if (token is not null)
        {
            req.Headers.Add(LocalHost.TokenHeader, token);
        }

        if (hostHeader is not null)
        {
            req.Headers.Host = hostHeader;
        }

        if (origin is not null)
        {
            req.Headers.Add("Origin", origin);
        }

        return req;
    }

    [Fact]
    public async Task Binds_only_loopback_on_a_random_port_and_refuses_other_interfaces()
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        Assert.InRange(host.Port, 1024, 65535);
        Assert.Equal([$"127.0.0.1:{host.Port}"], host.Listeners);

        var foreign = NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
            .ToList();
        foreach (var ip in foreign)
        {
            using var probe = new TcpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await Assert.ThrowsAnyAsync<Exception>(() => probe.ConnectAsync(ip, host.Port, cts.Token).AsTask());
        }

        using var loopback = new TcpClient();
        await loopback.ConnectAsync(IPAddress.Loopback, host.Port);
        Assert.True(loopback.Connected);
    }

    [Fact]
    public async Task Two_hosts_get_different_ports_and_tokens()
    {
        var (a, ea, _, _) = await StartAsync();
        var (b, eb, _, _) = await StartAsync();
        await using var _a = a;
        await using var _b = b;
        using var _ea = ea;
        using var _eb = eb;
        Assert.NotEqual(a.Port, b.Port);
        Assert.NotEqual(a.Token, b.Token);
        Assert.True(a.Token.Length >= 43);
    }

    [Fact]
    public async Task Valid_token_header_is_served()
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        using var res = await client.SendAsync(Req(host, HttpMethod.Get, LocalHost.PingPath, host.Token));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("ok", await res.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    [InlineData("")]
    public async Task Missing_or_bad_token_is_401(string? token)
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        using var res = await client.SendAsync(Req(host, HttpMethod.Get, LocalHost.PingPath, token));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Theory]
    [InlineData("evil.example.com")]
    [InlineData("127.0.0.1:1")]
    [InlineData("localhost:1")]
    [InlineData("192.168.1.10")]
    [InlineData("[::1]")]
    public async Task Bad_host_header_is_refused_even_with_a_valid_token(string hostHeader)
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        using var res = await client.SendAsync(Req(host, HttpMethod.Get, LocalHost.PingPath, host.Token, hostHeader));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Localhost_host_header_with_the_right_port_is_accepted()
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        using var res = await client.SendAsync(Req(host, HttpMethod.Get, LocalHost.PingPath, host.Token, $"localhost:{host.Port}"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Theory]
    [InlineData("https://evil.example.com")]
    [InlineData("null")]
    [InlineData("http://127.0.0.1:1")]
    public async Task Bad_origin_is_refused_even_with_a_valid_token(string origin)
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        using var res = await client.SendAsync(Req(host, HttpMethod.Post, LocalHost.LockPath, host.Token, origin: origin));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Same_origin_is_accepted()
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        using var res = await client.SendAsync(Req(host, HttpMethod.Get, LocalHost.PingPath, host.Token, origin: $"http://127.0.0.1:{host.Port}"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Launch_url_sets_an_http_only_strict_cookie_and_redirects_without_the_token()
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        using var res = await client.GetAsync(host.IssueLaunchUri());
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.DoesNotContain("t=", res.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var cookie = Assert.Single(res.Headers.GetValues("Set-Cookie"));
        Assert.Contains(LocalHost.CookieName, cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

        var req = Req(host, HttpMethod.Get, LocalHost.PingPath);
        req.Headers.Add("Cookie", $"{LocalHost.CookieName}={host.Token}");
        using var second = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task Launch_code_works_once_and_is_not_the_session_token()
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        var launch = host.IssueLaunchUri();
        Assert.DoesNotContain(host.Token, launch.OriginalString, StringComparison.Ordinal);

        using (var first = await client.GetAsync(launch))
        {
            Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
            Assert.True(first.Headers.Contains("Set-Cookie"));
        }

        using var replay = await client.GetAsync(launch);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.False(replay.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Each_issued_launch_code_is_independent()
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        var a = host.IssueLaunchUri();
        var b = host.IssueLaunchUri();
        Assert.NotEqual(a, b);
        using (var resB = await client.GetAsync(b))
        {
            Assert.Equal(HttpStatusCode.Redirect, resB.StatusCode);
        }

        using var resA = await client.GetAsync(a);
        Assert.Equal(HttpStatusCode.Redirect, resA.StatusCode);
    }

    [Fact]
    public async Task Session_token_in_the_query_string_does_not_bootstrap()
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        using var res = await client.GetAsync(new Uri(host.BaseUri, "/?t=" + Uri.EscapeDataString(host.Token)));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.False(res.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Launch_code_on_a_post_is_refused_and_not_consumed()
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        var launch = host.IssueLaunchUri();
        using (var post = await client.PostAsync(launch, null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        }

        using var get = await client.GetAsync(launch);
        Assert.Equal(HttpStatusCode.Redirect, get.StatusCode);
    }

    [Fact]
    public async Task Bootstrap_with_a_wrong_token_does_not_set_a_cookie()
    {
        var (host, env, _, _) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();
        using var res = await client.GetAsync(new Uri(host.BaseUri, "/?t=nope"));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.False(res.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Panic_lock_clears_caches_blocks_everything_but_unlock_and_is_audited()
    {
        var (host, env, sessionLock, cache) = await StartAsync();
        await using var _h = host;
        using var _e = env;
        using var client = NewClient();

        using (var lockRes = await client.SendAsync(Req(host, HttpMethod.Post, LocalHost.LockPath, host.Token)))
        {
            Assert.Equal(HttpStatusCode.OK, lockRes.StatusCode);
        }

        Assert.True(sessionLock.IsLocked);
        Assert.Equal(1, cache.Cleared);
        using (var ping = await client.SendAsync(Req(host, HttpMethod.Get, LocalHost.PingPath, host.Token)))
        {
            Assert.Equal((HttpStatusCode)423, ping.StatusCode);
        }

        using (var noToken = await client.SendAsync(Req(host, HttpMethod.Post, LocalHost.UnlockPath)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        }

        using (var unlock = await client.SendAsync(Req(host, HttpMethod.Post, LocalHost.UnlockPath, host.Token)))
        {
            Assert.Equal(HttpStatusCode.OK, unlock.StatusCode);
        }

        using (var ping = await client.SendAsync(Req(host, HttpMethod.Get, LocalHost.PingPath, host.Token)))
        {
            Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
        }

        var actions = (await env.AuditEntriesAsync()).Select(e => e.Action).ToList();
        Assert.Equal(["session.lock", "session.unlock"], actions);
    }

    [Fact]
    public void Lock_attempts_every_cache_even_when_one_throws_and_still_locks()
    {
        var good = new CountingCache();
        var sessionLock = new SessionLock([new ThrowingCache(), good]);
        Assert.Throws<AggregateException>(sessionLock.Lock);
        Assert.True(sessionLock.IsLocked);
        Assert.Equal(1, good.Cleared);
    }

    [Fact]
    public async Task Locked_handler_can_serve_a_lock_page_but_never_bypasses_the_token()
    {
        var env = await Env.CreateAsync();
        using var _e = env;
        var sessionLock = new SessionLock([]);
        var options = new LocalHostOptions
        {
            LockedHandler = async ctx =>
            {
                if (ctx.Request.Path != "/")
                {
                    return false;
                }

                ctx.Response.StatusCode = 423;
                await ctx.Response.WriteAsync("lock page");
                return true;
            },
        };
        await using var host = await LocalHost.StartAsync(options, sessionLock, env.Audit, null, CancellationToken.None);
        using var client = NewClient();
        sessionLock.Lock();

        using (var page = await client.SendAsync(Req(host, HttpMethod.Get, "/", host.Token)))
        {
            Assert.Equal((HttpStatusCode)423, page.StatusCode);
            Assert.Equal("lock page", await page.Content.ReadAsStringAsync());
        }

        using (var other = await client.SendAsync(Req(host, HttpMethod.Get, LocalHost.PingPath, host.Token)))
        {
            Assert.Equal((HttpStatusCode)423, other.StatusCode);
            Assert.Equal("denied", await other.Content.ReadAsStringAsync());
        }

        using (var noToken = await client.SendAsync(Req(host, HttpMethod.Get, "/")))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        }
    }

    private sealed class ThrowingCache : IClearableCache
    {
        public void Clear() => throw new InvalidOperationException();
    }
}

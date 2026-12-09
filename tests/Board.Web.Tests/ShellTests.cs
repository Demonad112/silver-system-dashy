using System.Net;
using Board.Platform.Hosting;
using Board.Platform.Secrets;
using Board.Shell;
using Board.Web.Security;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Web.Tests;

public class ShellTests
{
    [Fact]
    public void Parses_ui_options_and_ignores_other_flags()
    {
        var o = ShellOptions.Parse(["--data-dir", "x", "--demo-data", "--browser", "--port", "5077", "--rules", "r", "--check"]);

        Assert.Equal(new ShellOptions(true, true, false, 5077, "r"), o);
        Assert.Equal(new ShellOptions(false, false, true, 0, null), ShellOptions.Parse(["--no-open"]));
    }

    [Theory]
    [InlineData("--port")]
    [InlineData("--port", "abc")]
    [InlineData("--port", "70000")]
    [InlineData("--rules")]
    [InlineData("--rules", "--demo-data")]
    public void Rejects_bad_values(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => ShellOptions.Parse(args));
    }

    /// <summary>The real composition: B04 runtime + LocalHost (token guard, session lock) + B06 UI with demo data.</summary>
    [Fact]
    public async Task Ui_runs_on_platform_host_with_token_lock_page_and_assets()
    {
        var dir = Path.Combine(Path.GetTempPath(), "board-b06-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var runtime = await BoardRuntime.OpenAsync(new BoardPaths(dir, Path.Combine(dir, "config")), new InMemorySecretStore(), TimeProvider.System, CancellationToken.None);
            var services = new ServiceCollection();
            services.AddBoardPlatform(runtime);
            var options = new ShellOptions(true, false, true, 0, null);
            services.AddBoardUi(options, runtime);
            await using var provider = services.BuildServiceProvider();
            await using var host = await BoardUi.StartAsync(provider, options, CancellationToken.None);

            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = host.BaseUri };
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/")).StatusCode);

            HttpRequestMessage Req(HttpMethod m, string path)
            {
                var r = new HttpRequestMessage(m, path);
                r.Headers.Add(LocalHost.TokenHeader, host.Token);
                if (m == HttpMethod.Post)
                {
                    r.Headers.Add("Origin", $"http://127.0.0.1:{host.Port}");
                    r.Content = new FormUrlEncodedContent([]);
                }

                return r;
            }

            var page = await http.SendAsync(Req(HttpMethod.Get, "/"));
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            var html = await page.Content.ReadAsStringAsync();
            Assert.Contains("Demo data (synthetic)", html, StringComparison.Ordinal);
            Assert.Contains("Needs me today", html, StringComparison.Ordinal);
            Assert.Contains($"Listener 127.0.0.1:{host.Port}", html, StringComparison.Ordinal);
            Assert.Contains(">OFF</span> Outbound network", html, StringComparison.Ordinal);
            Assert.Equal(BoardSecurityMiddleware.ContentSecurityPolicy, page.Headers.GetValues("Content-Security-Policy").Single());

            var locked = await http.SendAsync(Req(HttpMethod.Post, "/lock"));
            Assert.Equal(HttpStatusCode.Redirect, locked.StatusCode);
            Assert.True(provider.GetRequiredService<SessionLock>().IsLocked);

            var lockPage = await http.SendAsync(Req(HttpMethod.Get, "/"));
            Assert.Equal((HttpStatusCode)423, lockPage.StatusCode);
            var lockHtml = await lockPage.Content.ReadAsStringAsync();
            Assert.Contains("Board locked", lockHtml, StringComparison.Ordinal);
            Assert.Contains($"action=\"{LocalHost.UnlockPath}\"", lockHtml, StringComparison.Ordinal);
            Assert.DoesNotContain("Needs me", lockHtml, StringComparison.Ordinal);
            Assert.Equal(BoardSecurityMiddleware.ContentSecurityPolicy, lockPage.Headers.GetValues("Content-Security-Policy").Single());
            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(Req(HttpMethod.Get, "/assets/app.js"))).StatusCode);
            Assert.Equal((HttpStatusCode)423, (await http.SendAsync(Req(HttpMethod.Post, "/clients/ald1/notes"))).StatusCode);

            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(Req(HttpMethod.Post, LocalHost.UnlockPath))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(Req(HttpMethod.Get, "/tiles"))).StatusCode);

            var actions = (await runtime.Audit.ReadAsync(0, 1000, CancellationToken.None)).Select(e => e.Action).ToList();
            Assert.Contains("classify", actions);
            Assert.Contains("view", actions);
            Assert.Contains("session.lock", actions);
            Assert.Contains("session.unlock", actions);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Without_demo_data_shows_configured_clients_and_live_label()
    {
        var dir = Path.Combine(Path.GetTempPath(), "board-b06-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var runtime = await BoardRuntime.OpenAsync(new BoardPaths(dir, Path.Combine(dir, "config")), new InMemorySecretStore(), TimeProvider.System, CancellationToken.None);
            var data = await new ConfiguredClientsSource(runtime.Store).LoadAsync(DateTimeOffset.UtcNow, CancellationToken.None);

            Assert.Equal(BoardUi.LiveLabel, data.SourceLabel);
            Assert.Empty(data.Events);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(dir, recursive: true);
        }
    }
}

public class AppWindowTests
{
    [Fact]
    public void Edge_arguments_open_app_mode_with_own_profile_and_quiet_flags()
    {
        var args = AppWindow.EdgeArguments(new Uri("http://127.0.0.1:5077/?t=abc"), "C:\\data\\window");

        Assert.Equal("--app=http://127.0.0.1:5077/?t=abc", args[0]);
        Assert.Contains("--user-data-dir=C:\\data\\window", args);
        Assert.Contains("--no-first-run", args);
        Assert.Contains("--disable-sync", args);
        Assert.Contains("--disable-background-networking", args);
        Assert.Contains("--disable-extensions", args);
    }

    [Theory]
    [InlineData("https://127.0.0.1:5077/")]
    [InlineData("http://example.com/")]
    [InlineData("http://192.168.1.5:5077/")]
    [InlineData("file:///C:/x.html")]
    public void Edge_arguments_refuse_anything_but_loopback_http(string url)
    {
        Assert.Throws<ArgumentException>(() => AppWindow.EdgeArguments(new Uri(url), "p"));
    }

    [Fact]
    public void Find_edge_returns_null_when_not_installed_and_a_path_when_present()
    {
        Assert.Null(AppWindow.FindEdge(_ => false));

        var found = AppWindow.FindEdge(p => p.EndsWith("msedge.exe", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(OperatingSystem.IsWindows(), found is not null);
    }
}

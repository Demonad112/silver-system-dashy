using Board.Shell;
using Board.Web.Model;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Web.Tests;

/// <summary>Runs the real host pipeline on TestServer with a fixed clock and recording audit.</summary>
internal sealed class WebHarness : IAsyncDisposable
{
    public const string Origin = "http://127.0.0.1";

    private WebHarness(WebApplication app, RecordingAudit audit, FixedClock clock)
    {
        App = app;
        Audit = audit;
        Clock = clock;
        Client = app.GetTestClient();
        Client.BaseAddress = new Uri("http://127.0.0.1/");
    }

    public WebApplication App { get; }

    public RecordingAudit Audit { get; }

    public FixedClock Clock { get; }

    public HttpClient Client { get; }

    public static async Task<WebHarness> StartAsync(IBoardDataSource? source = null)
    {
        var audit = new RecordingAudit();
        var clock = new FixedClock(TestData.AsOf);
        var app = ShellHost.Build(
            new ShellOptions(true, true, true, 0, null),
            audit,
            source ?? new StaticSource(TestData.Build()),
            new StaticExposure(),
            b =>
            {
                b.WebHost.UseTestServer();
                b.Services.AddSingleton<TimeProvider>(clock);
                b.Services.Configure<BoardWebOptions>(o => o.TimeZone = TimeZoneInfo.Utc);
            });
        await app.StartAsync();
        return new WebHarness(app, audit, clock);
    }

    public Task<HttpResponseMessage> PostFormAsync(string path, IDictionary<string, string>? form = null, string? origin = Origin)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new FormUrlEncodedContent(form ?? new Dictionary<string, string>()),
        };
        if (origin is not null)
        {
            req.Headers.Add("Origin", origin);
        }

        return Client.SendAsync(req);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.DisposeAsync();
    }
}

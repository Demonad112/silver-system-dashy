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

    public static async Task<WebHarness> StartAsync(IBoardDataSource? source = null, Action<IServiceCollection>? configure = null)
    {
        var audit = new RecordingAudit();
        var clock = new FixedClock(TestData.AsOf);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<Board.Audit.IAuditLog>(audit);
        builder.Services.AddSingleton(source ?? new StaticSource(TestData.Build()));
        builder.Services.AddSingleton<IExposureBudgetSource>(new StaticExposure());
        builder.Services.AddSingleton<TimeProvider>(clock);
        configure?.Invoke(builder.Services);
        builder.Services.AddBoardWeb(o => o.TimeZone = TimeZoneInfo.Utc);
        var app = builder.Build();
        app.UseBoardWebSecurity();
        app.MapBoardWeb();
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

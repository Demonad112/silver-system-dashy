using Board.Web.Model;
using Board.Web.Rendering;
using Board.Web.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Board.Web;

/// <summary>DI and routing for the board UI. The host supplies IBoardDataSource, IAuditLog and IExposureBudgetSource.</summary>
public static class BoardWebEndpoints
{
    private const string Html = "text/html; charset=utf-8";

    public static IServiceCollection AddBoardWeb(this IServiceCollection services, Action<BoardWebOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions<BoardWebOptions>();
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<SnoozeStore>();
        services.TryAddSingleton<NoteStore>();
        services.TryAddSingleton<LockState>();
        services.TryAddSingleton<BoardDataCache>();
        services.TryAddSingleton<BoardHandlers>();
        services.TryAddSingleton(sp => new BoardPages(sp.GetRequiredService<IOptions<BoardWebOptions>>().Value));
        return services;
    }

    /// <summary>Adds the security middleware. Call before routing.</summary>
    public static IApplicationBuilder UseBoardWebSecurity(this IApplicationBuilder app) =>
        app.UseMiddleware<BoardSecurityMiddleware>();

    public static IEndpointRouteBuilder MapBoardWeb(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/assets/{name}", (string name) => Asset(name));

        routes.MapGet("/", (HttpContext ctx, BoardHandlers h) => h.RankedAsync(ctx));
        routes.MapGet("/timeline", (HttpContext ctx, BoardHandlers h) => h.TimelineAsync(ctx));
        routes.MapGet("/tiles", (HttpContext ctx, BoardHandlers h) => h.TilesAsync(ctx));
        routes.MapGet("/clients/{id}", (string id, HttpContext ctx, BoardHandlers h) => h.ClientAsync(ctx, id, null));
        routes.MapPost("/clients/{id}/snooze", (string id, HttpContext ctx, BoardHandlers h) => h.SnoozeAsync(ctx, id));
        routes.MapPost("/clients/{id}/unsnooze", (string id, HttpContext ctx, BoardHandlers h) => h.UnsnoozeAsync(ctx, id));
        routes.MapPost("/clients/{id}/notes", (string id, HttpContext ctx, BoardHandlers h) => h.AddNoteAsync(ctx, id));
        routes.MapPost("/lock", (HttpContext ctx, BoardHandlers h) => h.LockAsync(ctx));
        routes.MapPost("/unlock", (HttpContext ctx, BoardHandlers h) => h.UnlockAsync(ctx));
        return routes;
    }

    internal static readonly IReadOnlyDictionary<string, string> AssetTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["app.css"] = "text/css; charset=utf-8",
        ["app.js"] = "text/javascript; charset=utf-8",
    };

    private static IResult Asset(string name)
    {
        if (!AssetTypes.TryGetValue(name, out var type))
        {
            return Results.NotFound();
        }

        var stream = typeof(BoardWebEndpoints).Assembly.GetManifestResourceStream($"Board.Web.Assets.{name}");
        return stream is null ? Results.NotFound() : Results.Stream(stream, type);
    }

    internal static IResult Page(string html, int status = StatusCodes.Status200OK) =>
        Results.Content(html, Html, System.Text.Encoding.UTF8, status);
}

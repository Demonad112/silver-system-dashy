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

/// <summary>
/// DI and routing for the board UI. The host supplies <see cref="IBoardDataSource"/>,
/// <c>IAuditLog</c> and <see cref="IExposureBudgetSource"/>, and may supply its own <see cref="IBoardLock"/>.
/// </summary>
public static class BoardWebEndpoints
{
    private const string HtmlType = "text/html; charset=utf-8";

    internal static readonly IReadOnlyDictionary<string, string> AssetTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["app.css"] = "text/css; charset=utf-8",
        ["app.js"] = "text/javascript; charset=utf-8",
    };

    public static IServiceCollection AddBoardWeb(this IServiceCollection services, Action<BoardWebOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions<BoardWebOptions>();
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ISnoozeStore, SnoozeStore>();
        services.TryAddSingleton<INoteStore, NoteStore>();
        services.TryAddSingleton<IUnmatchedMailSource, NoUnmatchedMail>();
        services.TryAddSingleton<ICallLog, InMemoryCallLog>();
        services.TryAddSingleton<IBoardLock, LockState>();
        services.TryAddSingleton<BoardDataCache>();
        services.TryAddSingleton<BoardHandlers>();
        services.TryAddSingleton(sp => new BoardPages(sp.GetRequiredService<IOptions<BoardWebOptions>>().Value));
        return services;
    }

    /// <summary>Adds the security middleware. Call before mapping the routes.</summary>
    public static IApplicationBuilder UseBoardWebSecurity(this IApplicationBuilder app) =>
        app.UseMiddleware<BoardSecurityMiddleware>();

    /// <summary>
    /// Maps the UI. <paramref name="services"/> is the provider holding the <see cref="AddBoardWeb"/>
    /// registrations when it is not the web host's own container (B04's <c>LocalHost</c>).
    /// </summary>
    public static IEndpointRouteBuilder MapBoardWeb(this IEndpointRouteBuilder routes, IServiceProvider? services = null)
    {
        ArgumentNullException.ThrowIfNull(routes);
        BoardHandlers H(HttpContext ctx) => (services ?? ctx.RequestServices).GetRequiredService<BoardHandlers>();

        routes.MapGet("/assets/{name}", (string name) => Asset(name));
        routes.MapGet("/", (Func<HttpContext, Task<IResult>>)(ctx => H(ctx).RankedAsync(ctx)));
        routes.MapGet("/timeline", (Func<HttpContext, Task<IResult>>)(ctx => H(ctx).TimelineAsync(ctx)));
        routes.MapGet("/tiles", (Func<HttpContext, Task<IResult>>)(ctx => H(ctx).TilesAsync(ctx)));
        routes.MapGet("/unmatched", (Func<HttpContext, Task<IResult>>)(ctx => H(ctx).UnmatchedAsync(ctx)));
        routes.MapGet("/unmatched/{id}", (string id, HttpContext ctx) => H(ctx).UnmatchedSubjectAsync(ctx, id));
        routes.MapGet("/calls", (Func<HttpContext, Task<IResult>>)(ctx => H(ctx).CallsAsync(ctx)));
        routes.MapGet("/calls/new", (Func<HttpContext, Task<IResult>>)(ctx => H(ctx).NewCallAsync(ctx, null)));
        routes.MapPost("/calls", (Func<HttpContext, Task<IResult>>)(ctx => H(ctx).LogCallAsync(ctx)));
        routes.MapGet("/clients/{id}", (string id, HttpContext ctx) => H(ctx).ClientAsync(ctx, id, null));
        routes.MapPost("/clients/{id}/snooze", (string id, HttpContext ctx) => H(ctx).SnoozeAsync(ctx, id));
        routes.MapPost("/clients/{id}/unsnooze", (string id, HttpContext ctx) => H(ctx).UnsnoozeAsync(ctx, id));
        routes.MapPost("/clients/{id}/notes", (string id, HttpContext ctx) => H(ctx).AddNoteAsync(ctx, id));
        routes.MapPost("/lock", (Func<HttpContext, Task<IResult>>)(ctx => H(ctx).LockAsync(ctx)));
        routes.MapPost("/unlock", (Func<HttpContext, Task<IResult>>)(ctx => H(ctx).UnlockAsync(ctx)));
        return routes;
    }

    /// <summary>
    /// For a host that refuses every request while locked (B04's guard): serves the UI assets and,
    /// for page GETs, the lock page (HTTP 423, security headers set). Returns false for anything else.
    /// </summary>
    public static async Task<bool> HandleLockedAsync(HttpContext context, string unlockPath)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        BoardSecurityMiddleware.ApplyHeaders(context.Response);
        var path = context.Request.Path.Value ?? "/";
        const string prefix = "/assets/";
        if (path.StartsWith(prefix, StringComparison.Ordinal))
        {
            var name = path[prefix.Length..];
            if (!AssetTypes.TryGetValue(name, out var type) || OpenAsset(name) is not { } stream)
            {
                return false;
            }

            await using (stream.ConfigureAwait(false))
            {
                context.Response.ContentType = type;
                await stream.CopyToAsync(context.Response.Body, context.RequestAborted).ConfigureAwait(false);
            }

            return true;
        }

        context.Response.StatusCode = StatusCodes.Status423Locked;
        context.Response.ContentType = HtmlType;
        await context.Response.WriteAsync(BoardPages.LockPage(unlockPath), context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    private static Stream? OpenAsset(string name) =>
        typeof(BoardWebEndpoints).Assembly.GetManifestResourceStream($"Board.Web.Assets.{name}");

    private static IResult Asset(string name)
    {
        if (!AssetTypes.TryGetValue(name, out var type))
        {
            return Results.NotFound();
        }

        var stream = OpenAsset(name);
        return stream is null ? Results.NotFound() : Results.Stream(stream, type);
    }

    internal static IResult Page(string html, int status = StatusCodes.Status200OK) =>
        Results.Content(html, HtmlType, System.Text.Encoding.UTF8, status);
}

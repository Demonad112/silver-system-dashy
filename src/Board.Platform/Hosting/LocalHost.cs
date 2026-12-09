using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Board.Audit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Board.Platform.Hosting;

public sealed record LocalHostOptions
{
    /// <summary>0 = pick a random free port (default). There is deliberately no address option: the bind is always 127.0.0.1.</summary>
    public int Port { get; init; }

    /// <summary>Per-process session token. Null = generate 256 random bits.</summary>
    public string? SessionToken { get; init; }

    public ILoggerProvider? LoggerProvider { get; init; }

    /// <summary>
    /// Optional: while locked, an authenticated request is offered here first (the UI serves its lock page
    /// and assets). Return true when handled; false falls through to the plain 423.
    /// </summary>
    public Func<HttpContext, Task<bool>>? LockedHandler { get; init; }
}

/// <summary>
/// Kestrel on 127.0.0.1 only. Every request must carry a loopback Host, a loopback Origin (if any) and the session
/// token (header <c>X-Board-Token</c> or cookie <c>board_session</c>). The session token never goes in a URL: a GET with
/// <c>?t=</c> carrying a single-use launch code from <see cref="IssueLaunchUri"/> sets the cookie and redirects without it.
/// While locked, everything except unlock answers 423.
/// </summary>
public sealed class LocalHost : IAsyncDisposable
{
    public const string TokenHeader = "X-Board-Token";
    public const string CookieName = "board_session";
    public const string PingPath = "/_board/ping";
    public const string LockPath = "/_board/lock";
    public const string UnlockPath = "/_board/unlock";

    private readonly WebApplication _app;
    private readonly Guard _guard;

    private LocalHost(WebApplication app, Guard guard)
    {
        _app = app;
        _guard = guard;
    }

    public int Port => _guard.Port;

    public string Token => _guard.Token;

    public Uri BaseUri => new($"http://127.0.0.1:{Port}/");

    /// <summary>
    /// A fresh URL for the shell/browser to open. Its <c>?t=</c> is a single-use launch code (not the session token):
    /// the first GET with it sets the session cookie and redirects without it; any later use (Edge history, a copied
    /// command line, a second paste) is refused with 401.
    /// </summary>
    public Uri IssueLaunchUri() => IssueLaunchUri("/");

    /// <summary>
    /// Same as <see cref="IssueLaunchUri()"/> but lands on <paramref name="path"/> (B07: the hotkey opens <c>/calls/new</c>).
    /// Only an absolute local path is accepted; the redirect after sign-in keeps the path and drops the query.
    /// </summary>
    public Uri IssueLaunchUri(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) || path.Contains('?', StringComparison.Ordinal) || path.Contains('#', StringComparison.Ordinal) || path.Contains('\\', StringComparison.Ordinal))
        {
            throw new ArgumentException("Launch path must be an absolute local path without query or fragment.", nameof(path));
        }

        return new Uri($"http://127.0.0.1:{Port}{path}?t={Uri.EscapeDataString(_guard.IssueLaunchCode())}");
    }

    public IReadOnlyList<string> Listeners => [$"127.0.0.1:{Port}"];

    public static async Task<LocalHost> StartAsync(
        LocalHostOptions options,
        SessionLock sessionLock,
        IAuditLog audit,
        Action<WebApplication>? mapRoutes,
        CancellationToken ct)
    {
        var token = options.SessionToken ?? NewSecret();
        var guard = new Guard(token, sessionLock, options.LockedHandler);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        if (options.LoggerProvider is not null)
        {
            builder.Logging.AddProvider(options.LoggerProvider);
        }

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Listen(IPAddress.Loopback, options.Port);
        });
        var app = builder.Build();
        app.Use((ctx, next) => guard.InvokeAsync(ctx, next));
        app.MapGet(PingPath, () => Results.Text("ok"));
        app.MapPost(LockPath, async (HttpContext http) =>
        {
            await audit.AppendAsync(new AuditRecord("session.lock", "ui"), http.RequestAborted).ConfigureAwait(false);
            sessionLock.Lock();
            return Results.Text("locked");
        });
        app.MapPost(UnlockPath, async (HttpContext http) =>
        {
            await audit.AppendAsync(new AuditRecord("session.unlock", "ui"), http.RequestAborted).ConfigureAwait(false);
            sessionLock.Unlock();
            return Results.Text("unlocked");
        });
        mapRoutes?.Invoke(app);

        await app.StartAsync(ct).ConfigureAwait(false);
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        var bound = addresses.Select(a => new Uri(a)).ToList();
        if (bound.Count == 0 || bound.Any(u => !IPAddress.TryParse(u.Host, out var ip) || !IPAddress.IsLoopback(ip)))
        {
            await app.StopAsync(CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("Refusing to run: the server bound a non-loopback address.");
        }

        guard.Port = bound[0].Port;
        return new LocalHost(app, guard);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    private static string NewSecret() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private sealed class Guard
    {
        private readonly byte[] _tokenHash;
        private readonly SessionLock _lock;
        private readonly Func<HttpContext, Task<bool>>? _lockedHandler;
        private readonly ConcurrentDictionary<string, byte> _launchCodes = new(StringComparer.Ordinal);

        public Guard(string token, SessionLock sessionLock, Func<HttpContext, Task<bool>>? lockedHandler)
        {
            _lockedHandler = lockedHandler;
            Token = token;
            _tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
            _lock = sessionLock;
        }

        public string Token { get; }

        public int Port { get; set; }

        /// <summary>Mints a single-use launch code; only its SHA-256 is kept.</summary>
        public string IssueLaunchCode()
        {
            var code = NewSecret();
            _launchCodes[HashHex(code)] = 0;
            return code;
        }

        public async Task InvokeAsync(HttpContext ctx, RequestDelegate next)
        {
            var request = ctx.Request;
            if (!HostAllowed(request.Host))
            {
                await DenyAsync(ctx, StatusCodes.Status403Forbidden).ConfigureAwait(false);
                return;
            }

            if (request.Headers.TryGetValue("Origin", out var origin) && !OriginAllowed(origin.ToString()))
            {
                await DenyAsync(ctx, StatusCodes.Status403Forbidden).ConfigureAwait(false);
                return;
            }

            var presented = request.Headers[TokenHeader].ToString();
            if (presented.Length == 0)
            {
                presented = request.Cookies[CookieName] ?? string.Empty;
            }

            if (!TokenValid(presented))
            {
                var bootstrap = request.Query["t"].ToString();
                if (HttpMethods.IsGet(request.Method) && bootstrap.Length > 0 && _launchCodes.TryRemove(HashHex(bootstrap), out _))
                {
                    ctx.Response.Cookies.Append(CookieName, Token, new CookieOptions
                    {
                        HttpOnly = true,
                        SameSite = SameSiteMode.Strict,
                        Path = "/",
                        IsEssential = true,
                    });
                    ctx.Response.Redirect(request.Path.HasValue ? request.Path.Value! : "/");
                    return;
                }

                await DenyAsync(ctx, StatusCodes.Status401Unauthorized).ConfigureAwait(false);
                return;
            }

            if (_lock.IsLocked && !(HttpMethods.IsPost(request.Method) && request.Path == UnlockPath))
            {
                if (_lockedHandler is not null && await _lockedHandler(ctx).ConfigureAwait(false))
                {
                    return;
                }

                await DenyAsync(ctx, StatusCodes.Status423Locked).ConfigureAwait(false);
                return;
            }

            await next(ctx).ConfigureAwait(false);
        }

        private bool HostAllowed(HostString host) =>
            host.Port == Port && (string.Equals(host.Host, "127.0.0.1", StringComparison.Ordinal) || string.Equals(host.Host, "localhost", StringComparison.OrdinalIgnoreCase));

        private bool OriginAllowed(string origin) =>
            string.Equals(origin, $"http://127.0.0.1:{Port}", StringComparison.Ordinal) || string.Equals(origin, $"http://localhost:{Port}", StringComparison.OrdinalIgnoreCase);

        private bool TokenValid(string presented)
        {
            if (presented.Length == 0)
            {
                return false;
            }

            return CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(presented)), _tokenHash);
        }

        private static string HashHex(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

        private static Task DenyAsync(HttpContext ctx, int status)
        {
            ctx.Response.StatusCode = status;
            return ctx.Response.WriteAsync("denied");
        }
    }
}

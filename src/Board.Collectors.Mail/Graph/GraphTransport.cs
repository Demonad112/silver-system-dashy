using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Board.Platform.Collectors;
using Board.Platform.Secrets;

namespace Board.Collectors.Mail.Graph;

/// <summary>Sends one request. Production binds this to a client from <c>EgressClientFactory.CreateClient("m365-graph")</c>.</summary>
public delegate Task<HttpResponseMessage> SendRequest(HttpRequestMessage request, CancellationToken ct);

/// <summary>Waits between retries. Production: <c>Task.Delay</c> on the board clock; tests record the waits.</summary>
public delegate Task DelayAsync(TimeSpan delay, CancellationToken ct);

public sealed record GraphRetryOptions
{
    /// <summary>Attempts per request, including the first.</summary>
    public int MaxAttempts { get; init; } = 4;

    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>A Retry-After longer than this is not waited out in-run; the collector host reschedules instead.</summary>
    public TimeSpan MaxInRunDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// For a request the owner is waiting on (body view): one quick retry at most, and any 429 asking for more than
    /// 2 s fails at once, so a throttled mailbox cannot hang the UI on the collector's ~14 s retry budget.
    /// </summary>
    public static GraphRetryOptions Interactive { get; } = new()
    {
        MaxAttempts = 2,
        BaseDelay = TimeSpan.FromMilliseconds(500),
        MaxInRunDelay = TimeSpan.FromSeconds(2),
    };
}

/// <summary>Graph returned a non-retryable error. Carries the status and Graph error code only, never the response body.</summary>
public sealed class GraphRequestException : Exception
{
    public GraphRequestException(HttpStatusCode status, string? code)
        : base($"Graph request failed: {(int)status} {code ?? "(no code)"}")
    {
        Status = status;
        Code = code;
    }

    public HttpStatusCode Status { get; }

    public string? Code { get; }
}

/// <summary>Graph kept failing with 5xx after every retry. The collector host backs off and may open its circuit.</summary>
public sealed class GraphUnavailableException : Exception
{
    public GraphUnavailableException(HttpStatusCode status)
        : base($"Graph unavailable after retries: {(int)status}")
    {
        Status = status;
    }

    public HttpStatusCode Status { get; }
}

/// <summary>HTTP 410: the delta token expired; the caller restarts from an initial sync.</summary>
public sealed class GraphSyncResetException : Exception
{
    public GraphSyncResetException()
        : base("Graph delta token is no longer valid (410).")
    {
    }
}

/// <summary>
/// App-only Graph access: client-credentials token (cached until 5 minutes before expiry), bounded in-run retries with
/// Retry-After for 429/5xx, one token refresh on 401. Only <c>graph.microsoft.com</c> and <c>login.microsoftonline.com</c>
/// are ever addressed, and the egress guard re-checks every request.
/// </summary>
public sealed class GraphTransport
{
    public const string GraphRoot = "https://graph.microsoft.com/";
    public const string LoginRoot = "https://login.microsoftonline.com/";

    private readonly SendRequest _send;
    private readonly GraphSettings _settings;
    private readonly ISecretStore _secrets;
    private readonly TimeProvider _clock;
    private readonly DelayAsync _delay;
    private readonly GraphRetryOptions _retry;
    private readonly SemaphoreSlim _tokenGate = new(1, 1);
    private string? _token;
    private DateTimeOffset _tokenExpires;

    public GraphTransport(SendRequest send, GraphSettings settings, ISecretStore secrets, TimeProvider clock, DelayAsync delay, GraphRetryOptions? retry = null)
    {
        _send = send;
        _settings = settings;
        _secrets = secrets;
        _clock = clock;
        _delay = delay;
        _retry = retry ?? new GraphRetryOptions();
    }

    /// <summary>Number of token requests made (tests check caching).</summary>
    public int TokenRequests { get; private set; }

    /// <summary>GET a Graph URL and parse the JSON body. <paramref name="prefer"/> values go in the Prefer header.</summary>
    public Task<JsonDocument> GetJsonAsync(Uri uri, IReadOnlyList<string> prefer, CancellationToken ct) =>
        GetJsonAsync(uri, prefer, _retry, ct);

    /// <summary>As above with a per-call retry policy (e.g. <see cref="GraphRetryOptions.Interactive"/>), token request included.</summary>
    public async Task<JsonDocument> GetJsonAsync(Uri uri, IReadOnlyList<string> prefer, GraphRetryOptions retry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(retry);
        if (!uri.AbsoluteUri.StartsWith(GraphRoot, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Refusing to follow a link outside https://graph.microsoft.com/.");
        }

        var refreshed = false;
        while (true)
        {
            var token = await GetTokenAsync(retry, ct).ConfigureAwait(false);
            using var response = await SendWithRetryAsync(
                () =>
                {
                    var req = new HttpRequestMessage(HttpMethod.Get, uri);
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    foreach (var p in prefer)
                    {
                        req.Headers.TryAddWithoutValidation("Prefer", p);
                    }

                    return req;
                },
                retry,
                ct).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized && !refreshed)
            {
                refreshed = true;
                _token = null;
                continue;
            }

            if (response.StatusCode == HttpStatusCode.Gone)
            {
                throw new GraphSyncResetException();
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new GraphRequestException(response.StatusCode, await ReadErrorCodeAsync(response, ct).ConfigureAwait(false));
            }

            var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonDocument.ParseAsync(stream, default, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Drops the cached token (session lock, tests).</summary>
    public void ClearToken() => _token = null;

    private async Task<string> GetTokenAsync(GraphRetryOptions retry, CancellationToken ct)
    {
        await _tokenGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_token is not null && _clock.GetUtcNow() < _tokenExpires)
            {
                return _token;
            }

            var secret = _secrets.Get(GraphSettings.ClientSecretName)
                ?? throw new InvalidOperationException($"Secret '{GraphSettings.ClientSecretName}' is not set. See docs/runbooks/m365-collector-setup.md.");
            var tokenUri = new Uri($"{LoginRoot}{Uri.EscapeDataString(_settings.TenantId)}/oauth2/v2.0/token");
            TokenRequests++;
            using var response = await SendWithRetryAsync(
                () => new HttpRequestMessage(HttpMethod.Post, tokenUri)
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["client_id"] = _settings.ClientId,
                        ["client_secret"] = secret,
                        ["scope"] = GraphRoot + ".default",
                        ["grant_type"] = "client_credentials",
                    }),
                },
                retry,
                ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new GraphRequestException(response.StatusCode, await ReadErrorCodeAsync(response, ct, "error").ConfigureAwait(false));
            }

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), default, ct).ConfigureAwait(false);
            var root = doc.RootElement;
            var token = root.TryGetProperty("access_token", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            if (string.IsNullOrEmpty(token))
            {
                throw new InvalidDataException("Token response had no access_token.");
            }

            var seconds = root.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            _token = token;
            _tokenExpires = _clock.GetUtcNow() + TimeSpan.FromSeconds(Math.Max(seconds - 300, 60));
            return token;
        }
        finally
        {
            _tokenGate.Release();
        }
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(Func<HttpRequestMessage> build, GraphRetryOptions retry, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = build();
            var response = await _send(request, ct).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            var retryable = status == 429 || status >= 500;
            if (!retryable)
            {
                return response;
            }

            var retryAfter = RetryAfter(response);
            response.Dispose();
            if (retryAfter is { } ra && ra > retry.MaxInRunDelay)
            {
                if (status == 429)
                {
                    throw new RateLimitedException(ra);
                }

                throw new GraphUnavailableException((HttpStatusCode)status);
            }

            if (attempt >= retry.MaxAttempts)
            {
                if (status == 429)
                {
                    throw new RateLimitedException(retryAfter);
                }

                throw new GraphUnavailableException((HttpStatusCode)status);
            }

            var wait = retryAfter ?? TimeSpan.FromTicks(retry.BaseDelay.Ticks * (1L << Math.Min(attempt - 1, 10)));
            await _delay(wait, ct).ConfigureAwait(false);
        }
    }

    private TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta)
        {
            return delta;
        }

        if (header?.Date is { } date)
        {
            var wait = date - _clock.GetUtcNow();
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return null;
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response, CancellationToken ct, string field = "code")
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), default, ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.String)
                {
                    return Clean(err.GetString());
                }

                if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty(field, out var code) && code.ValueKind == JsonValueKind.String)
                {
                    return Clean(code.GetString());
                }
            }
        }
        catch (JsonException)
        {
            // non-JSON error bodies are ignored on purpose
        }

        return null;
    }

    private static string? Clean(string? code) =>
        code is null ? null : new string(code.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.').Take(64).ToArray());

    internal static string FormatIso(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}

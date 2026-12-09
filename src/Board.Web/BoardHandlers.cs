using Board.Audit;
using Board.Web.Model;
using Board.Web.Rendering;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Board.Web;

/// <summary>
/// Request handlers. Every view is audited with <c>AppendViewAsync</c> (queued on failure); every
/// state change is audited with <c>AppendAsync</c> first and is not applied if the audit write fails.
/// </summary>
public sealed class BoardHandlers(
    BoardDataCache cache,
    ISnoozeStore snoozes,
    INoteStore notes,
    IUnmatchedMailSource unmatched,
    ICallLog calls,
    IBoardLock lockState,
    IAuditLog audit,
    IExposureBudgetSource exposure,
    BoardPages pages,
    TimeProvider clock,
    IOptions<BoardWebOptions> options)
{
    private readonly BoardWebOptions opts = options.Value;

    public async Task<IResult> RankedAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (lockState.IsLocked)
        {
            return Locked();
        }

        var ct = ctx.RequestAborted;
        var data = await cache.GetAsync(ct).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var board = Ranker.Rank(data, await snoozes.ActiveAsync(now, ct).ConfigureAwait(false), now, opts.Window);
        var unmatchedCount = await unmatched.CountAsync(now - opts.UnmatchedWindow, ct).ConfigureAwait(false);
        await audit.AppendViewAsync(new AuditRecord("view", "board:ranked", $"clients={board.NeedsMe.Count + board.Quiet.Count + board.Snoozed.Count}"), ct).ConfigureAwait(false);
        return BoardWebEndpoints.Page(pages.Page(Chrome("Ranked", "ranked", data), pages.RankedBody(board, unmatchedCount)));
    }

    public async Task<IResult> TimelineAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (lockState.IsLocked)
        {
            return Locked();
        }

        var ct = ctx.RequestAborted;
        var includeNoise = string.Equals(ctx.Request.Query["noise"], "1", StringComparison.Ordinal);
        var data = await cache.GetAsync(ct).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var items = Ranker.Timeline(data, now, opts.Window, includeNoise, null, opts.TimelineLimit);
        await audit.AppendViewAsync(new AuditRecord("view", "board:timeline", $"items={items.Count};noise={(includeNoise ? 1 : 0)}"), ct).ConfigureAwait(false);
        return BoardWebEndpoints.Page(pages.Page(Chrome("Timeline", "timeline", data), pages.TimelineBody(items, includeNoise, now)));
    }

    public async Task<IResult> TilesAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (lockState.IsLocked)
        {
            return Locked();
        }

        var ct = ctx.RequestAborted;
        var data = await cache.GetAsync(ct).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var board = Ranker.Rank(data, await snoozes.ActiveAsync(now, ct).ConfigureAwait(false), now, opts.Window);
        await audit.AppendViewAsync(new AuditRecord("view", "board:tiles"), ct).ConfigureAwait(false);
        return BoardWebEndpoints.Page(pages.Page(Chrome("Tiles", "tiles", data), pages.TilesBody(board)));
    }

    /// <summary>Read-only list of unmatched mail: pointers and times, no subjects (B06d).</summary>
    public async Task<IResult> UnmatchedAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (lockState.IsLocked)
        {
            return Locked();
        }

        var ct = ctx.RequestAborted;
        var data = await cache.GetAsync(ct).ConfigureAwait(false);
        var since = clock.GetUtcNow() - opts.UnmatchedWindow;
        var total = await unmatched.CountAsync(since, ct).ConfigureAwait(false);
        var items = await unmatched.ListAsync(since, opts.UnmatchedLimit, ct).ConfigureAwait(false);
        await audit.AppendViewAsync(new AuditRecord("view", "board:unmatched", $"items={items.Count}"), ct).ConfigureAwait(false);
        return BoardWebEndpoints.Page(pages.Page(Chrome("Unmatched mail", "", data), pages.UnmatchedBody(items, total)));
    }

    /// <summary>One unmatched mail with its subject. The subject is decrypted only after a fail-closed audit entry (like the body view, D108).</summary>
    public async Task<IResult> UnmatchedSubjectAsync(HttpContext ctx, string id)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (lockState.IsLocked)
        {
            return Locked();
        }

        var ct = ctx.RequestAborted;
        var data = await cache.GetAsync(ct).ConfigureAwait(false);
        var item = await unmatched.FindAsync(id, ct).ConfigureAwait(false);
        if (item is null)
        {
            return BoardWebEndpoints.Page(pages.Page(Chrome("Not found", "", data), BoardPages.NotFoundBody("No unmatched mail with that id.")), StatusCodes.Status404NotFound);
        }

        try
        {
            await audit.AppendAsync(new AuditRecord("view", "mail.subject", $"event={item.EventId}"), ct).ConfigureAwait(false);
        }
        catch (AuditWriteException)
        {
            return BoardWebEndpoints.Page(
                pages.Page(Chrome("Audit unavailable", "", data), BoardPages.ErrorBody("The audit log could not record this view, so the subject is not shown.")),
                StatusCodes.Status503ServiceUnavailable);
        }

        var subject = await unmatched.SubjectAsync(item.EventId, ct).ConfigureAwait(false);
        if (subject is null)
        {
            return BoardWebEndpoints.Page(pages.Page(Chrome("Not found", "", data), BoardPages.NotFoundBody("No unmatched mail with that id.")), StatusCodes.Status404NotFound);
        }

        return BoardWebEndpoints.Page(pages.Page(Chrome("Unmatched mail", "", data), pages.UnmatchedSubjectBody(item, subject)));
    }

    /// <summary>Recent calls with their time status (B07). Numbers appear as last-4 hints only.</summary>
    public async Task<IResult> CallsAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (lockState.IsLocked)
        {
            return Locked();
        }

        var ct = ctx.RequestAborted;
        var data = await cache.GetAsync(ct).ConfigureAwait(false);
        var items = await calls.RecentAsync(clock.GetUtcNow() - opts.CallsWindow, opts.CallsLimit, ct).ConfigureAwait(false);
        var savedId = ctx.Request.Query["saved"].ToString();
        var saved = savedId.Length == 0 ? null : items.FirstOrDefault(c => string.Equals(c.EventId, savedId, StringComparison.Ordinal));
        await audit.AppendViewAsync(new AuditRecord("view", "board:calls", $"items={items.Count}"), ct).ConfigureAwait(false);
        return BoardWebEndpoints.Page(pages.Page(Chrome("Calls", "", data), pages.CallsBody(items, data.Clients, saved)));
    }

    /// <summary>The quick-log form. The hidden start time is the server's clock when the form opened; it times the call.</summary>
    public async Task<IResult> NewCallAsync(HttpContext ctx, string? error)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (lockState.IsLocked)
        {
            return Locked();
        }

        var ct = ctx.RequestAborted;
        var data = await cache.GetAsync(ct).ConfigureAwait(false);
        await audit.AppendViewAsync(new AuditRecord("view", "board:calls.new"), ct).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var started = error is not null && ParseStarted(ctx) is { } t && t <= now && now - t <= QuickLog.MaxOpen ? t : now;
        return BoardWebEndpoints.Page(
            pages.Page(Chrome("Log a call", "", data), pages.QuickLogBody(data.Clients, started, error)),
            error is null ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest);
    }

    /// <summary>Saves a quick-logged call: audit first (fail closed), then event + call + draft time entry together.</summary>
    public async Task<IResult> LogCallAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (lockState.IsLocked)
        {
            return Locked();
        }

        if (!ctx.Request.HasFormContentType)
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        var ct = ctx.RequestAborted;
        var data = await cache.GetAsync(ct).ConfigureAwait(false);
        var form = await ctx.Request.ReadFormAsync(ct).ConfigureAwait(false);
        QuickLogEntry entry;
        try
        {
            entry = QuickLog.Parse(form, clock.GetUtcNow(), data.Clients);
        }
        catch (BoardInputException ex)
        {
            ctx.Items[StartedKey] = form["started"].ToString();
            return await NewCallAsync(ctx, ex.Message).ConfigureAwait(false);
        }

        try
        {
            await audit.AppendAsync(
                new AuditRecord(
                    "call.log",
                    entry.ClientId is null ? "call:unmatched" : $"client:{entry.ClientId}",
                    string.Create(System.Globalization.CultureInfo.InvariantCulture, $"direction={entry.Direction.ToString().ToLowerInvariant()};minutes={entry.Minutes};number={(entry.Number is null ? 0 : 1)};summary_len={entry.Summary.Length}")),
                ct).ConfigureAwait(false);
        }
        catch (AuditWriteException)
        {
            return BoardWebEndpoints.Page(
                pages.Page(Chrome("Audit unavailable", "", data), BoardPages.ErrorBody("The audit log could not record this call, so it was not saved.")),
                StatusCodes.Status503ServiceUnavailable);
        }

        var logged = await calls.LogAsync(entry, ct).ConfigureAwait(false);
        await cache.InvalidateAsync(ct).ConfigureAwait(false);
        return Results.Redirect($"/calls?saved={Uri.EscapeDataString(logged.EventId)}", permanent: false, preserveMethod: false);
    }

    private const string StartedKey = "board.calls.started";

    private static DateTimeOffset? ParseStarted(HttpContext ctx) =>
        ctx.Items[StartedKey] is string s && DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    public async Task<IResult> ClientAsync(HttpContext ctx, string id, string? error)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (lockState.IsLocked)
        {
            return Locked();
        }

        var ct = ctx.RequestAborted;
        var data = await cache.GetAsync(ct).ConfigureAwait(false);
        var client = data.Clients.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.Ordinal));
        if (client is null)
        {
            return BoardWebEndpoints.Page(pages.Page(Chrome("Not found", "", data), BoardPages.NotFoundBody("No client with that id.")), StatusCodes.Status404NotFound);
        }

        var now = clock.GetUtcNow();
        var board = Ranker.Rank(data, await snoozes.ActiveAsync(now, ct).ConfigureAwait(false), now, opts.Window);
        var ranked = board.NeedsMe.Concat(board.Quiet).FirstOrDefault(r => r.Client.Id == client.Id);
        var snoozed = board.Snoozed.FirstOrDefault(s => s.Client.Id == client.Id);
        var items = Ranker.Timeline(data, now, opts.VaultWindow, includeNoise: true, client.Id, opts.VaultLimit);
        await audit.AppendViewAsync(new AuditRecord("view", $"client:{client.Id}", $"items={items.Count}"), ct).ConfigureAwait(false);
        var body = pages.ClientBody(client, ranked, snoozed, items, await notes.ForAsync(client.Id, ct).ConfigureAwait(false), error);
        return BoardWebEndpoints.Page(pages.Page(Chrome(client.Name, "", data), body), error is null ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest);
    }

    public async Task<IResult> SnoozeAsync(HttpContext ctx, string id)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return await ClientActionAsync(ctx, id, async (client, form, now, ct) =>
        {
            _ = int.TryParse(form["hours"], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var hours);
            var snooze = SnoozeStore.Create(client.Id, hours, form["reason"], now);
            await audit.AppendAsync(new AuditRecord("snooze", $"client:{client.Id}", $"hours={hours};reason_len={snooze.Reason.Length}"), ct).ConfigureAwait(false);
            await snoozes.SetAsync(snooze, ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public async Task<IResult> UnsnoozeAsync(HttpContext ctx, string id)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return await ClientActionAsync(ctx, id, async (client, _, _, ct) =>
        {
            await audit.AppendAsync(new AuditRecord("unsnooze", $"client:{client.Id}"), ct).ConfigureAwait(false);
            await snoozes.ClearAsync(client.Id, ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public async Task<IResult> AddNoteAsync(HttpContext ctx, string id)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return await ClientActionAsync(ctx, id, async (client, form, now, ct) =>
        {
            var note = NoteStore.Create(client.Id, form["text"], now);
            await audit.AppendAsync(new AuditRecord("note.add", $"client:{client.Id}", $"len={note.Text.Length}"), ct).ConfigureAwait(false);
            await notes.AddAsync(note, ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public async Task<IResult> LockAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        try
        {
            await audit.AppendAsync(new AuditRecord("session.lock", "ui"), ctx.RequestAborted).ConfigureAwait(false);
        }
        catch (AuditWriteException)
        {
            // Locking hides data; never refuse it. The failed write is visible in the audit badge on unlock.
        }

        lockState.Lock();
        return Results.Redirect("/", permanent: false, preserveMethod: false);
    }

    public async Task<IResult> UnlockAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        try
        {
            await audit.AppendAsync(new AuditRecord("session.unlock", "ui"), ctx.RequestAborted).ConfigureAwait(false);
        }
        catch (AuditWriteException)
        {
            return BoardWebEndpoints.Page(BoardPages.LockPage(opts.UnlockPath), StatusCodes.Status503ServiceUnavailable);
        }

        lockState.Unlock();
        return Results.Redirect("/", permanent: false, preserveMethod: false);
    }

    private async Task<IResult> ClientActionAsync(
        HttpContext ctx,
        string id,
        Func<BoardClient, IFormCollection, DateTimeOffset, CancellationToken, Task> action)
    {
        if (lockState.IsLocked)
        {
            return Locked();
        }

        var ct = ctx.RequestAborted;
        var data = await cache.GetAsync(ct).ConfigureAwait(false);
        var client = data.Clients.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.Ordinal));
        if (client is null)
        {
            return BoardWebEndpoints.Page(pages.Page(Chrome("Not found", "", data), BoardPages.NotFoundBody("No client with that id.")), StatusCodes.Status404NotFound);
        }

        if (!ctx.Request.HasFormContentType)
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        var form = await ctx.Request.ReadFormAsync(ct).ConfigureAwait(false);
        try
        {
            await action(client, form, clock.GetUtcNow(), ct).ConfigureAwait(false);
        }
        catch (BoardInputException ex)
        {
            return await ClientAsync(ctx, id, ex.Message).ConfigureAwait(false);
        }
        catch (AuditWriteException)
        {
            return BoardWebEndpoints.Page(
                pages.Page(Chrome("Audit unavailable", "", data), BoardPages.ErrorBody("The audit log could not record this action, so it was not applied.")),
                StatusCodes.Status503ServiceUnavailable);
        }

        return Results.Redirect($"/clients/{Uri.EscapeDataString(client.Id)}", permanent: false, preserveMethod: false);
    }

    private PageChrome Chrome(string title, string view, BoardData data) => new(
        title,
        view,
        data.SourceLabel,
        AuditBadge.From(audit.LastStatus, audit.QueuedCount),
        exposure.Current(),
        data.Clients);

    private IResult Locked() => BoardWebEndpoints.Page(BoardPages.LockPage(opts.UnlockPath));
}

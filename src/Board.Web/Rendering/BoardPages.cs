using System.Globalization;
using Board.Audit;
using Board.Rules.Model;
using Board.Web.Model;

namespace Board.Web.Rendering;

/// <summary>Header badge for the audit chain state.</summary>
public sealed record AuditBadge(string State, string Text)
{
    public static AuditBadge From(AuditStatus? status, int queued)
    {
        var suffix = queued > 0 ? $", {queued} view records queued" : string.Empty;
        if (status is null)
        {
            return new AuditBadge("unverified", $"Audit not verified yet{suffix}");
        }

        return status.IsOk
            ? new AuditBadge("ok", $"Audit verified, {status.EntryCount.ToString(CultureInfo.InvariantCulture)} entries{suffix}")
            : new AuditBadge("failed", $"Audit FAILED at entry {status.FirstBadIndex?.ToString(CultureInfo.InvariantCulture) ?? "?"}: {status.Reason}{suffix}");
    }
}

/// <summary>Everything the page frame needs besides the view body.</summary>
public sealed record PageChrome(
    string Title,
    string ActiveView,
    string SourceLabel,
    AuditBadge Audit,
    IReadOnlyList<ExposurePath> Exposure,
    IReadOnlyList<BoardClient> PaletteClients);

/// <summary>Server-rendered views. No inline script or style anywhere (strict CSP).</summary>
public sealed class BoardPages(BoardWebOptions options)
{
    private static readonly (string Key, string Href, string Label, string Shortcut)[] Views =
    [
        ("ranked", "/", "Ranked", "1"),
        ("timeline", "/timeline", "Timeline", "2"),
        ("tiles", "/tiles", "Tiles", "3"),
    ];

    public string Page(PageChrome chrome, string body)
    {
        ArgumentNullException.ThrowIfNull(chrome);
        var h = new Html();
        h.Line("<!DOCTYPE html>")
            .Line("<html lang=\"en\">")
            .Line("<head>")
            .Line("<meta charset=\"utf-8\">")
            .Line("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">")
            .Raw("<title>").Text(chrome.Title).Line(" · Board</title>")
            .Line("<link rel=\"stylesheet\" href=\"/assets/app.css\">")
            .Line("<script src=\"/assets/app.js\" defer></script>")
            .Line("</head>")
            .Line("<body>")
            .Line("<a class=\"skip\" href=\"#main\">Skip to content</a>")
            .Line("<header class=\"top\">")
            .Line("<p class=\"brand\">Board</p>")
            .Line("<nav aria-label=\"Views\"><ul class=\"views\">");
        foreach (var v in Views)
        {
            h.Raw("<li><a").Attr("href", v.Href).Attr("data-key", v.Shortcut);
            if (v.Key == chrome.ActiveView)
            {
                h.Raw(" aria-current=\"page\"");
            }

            h.Raw(">").Text(v.Label).Raw(" <kbd>").Text(v.Shortcut).Line("</kbd></a></li>");
        }

        h.Line("</ul></nav>")
            .Raw("<p class=\"source\">").Text(chrome.SourceLabel).Line("</p>")
            .Raw("<p class=\"audit audit-").Raw(Html.Enc(chrome.Audit.State)).Raw("\" role=\"status\">").Text(chrome.Audit.Text).Line("</p>")
            .Line("<a class=\"log-call\" href=\"/calls/new\">Log call <kbd>c</kbd></a>")
            .Line("<button type=\"button\" class=\"palette-open\" aria-haspopup=\"dialog\" aria-controls=\"palette\">Go to… <kbd>/</kbd></button>")
            .Line("<form method=\"post\" action=\"/lock\" class=\"lock-form\"><button type=\"submit\">Lock <kbd>l</kbd></button></form>")
            .Line("</header>")
            .Line("<div class=\"layout\">")
            .Line("<main id=\"main\" tabindex=\"-1\">")
            .Raw(body)
            .Line("</main>")
            .Raw(ExposurePanel(chrome.Exposure))
            .Line("</div>")
            .Line("<footer class=\"keys\"><p><kbd>j</kbd>/<kbd>k</kbd> move · <kbd>Enter</kbd> open · <kbd>/</kbd> go to · <kbd>1</kbd> <kbd>2</kbd> <kbd>3</kbd> views · <kbd>c</kbd> log call · <kbd>l</kbd> lock</p></footer>")
            .Raw(Palette(chrome.PaletteClients))
            .Line("</body>")
            .Line("</html>");
        return h.ToString();
    }

    public static string ExposurePanel(IReadOnlyList<ExposurePath> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var h = new Html();
        h.Line("<aside class=\"exposure\" aria-labelledby=\"exposure-h\">")
            .Line("<h2 id=\"exposure-h\">Network exposure</h2>")
            .Line("<ul>");
        foreach (var p in paths)
        {
            h.Raw("<li><span class=\"state state-").Raw(p.Enabled ? "on" : "off").Raw("\">").Raw(p.Enabled ? "ON" : "OFF").Raw("</span> ")
                .Text(p.Name).Raw(" <span class=\"detail\">").Text(p.Detail).Line("</span></li>");
        }

        return h.Line("</ul>").Line("</aside>").ToString();
    }

    public static string Palette(IReadOnlyList<BoardClient> clients)
    {
        ArgumentNullException.ThrowIfNull(clients);
        var h = new Html();
        h.Line("<dialog id=\"palette\" aria-labelledby=\"palette-h\">")
            .Line("<h2 id=\"palette-h\">Go to</h2>")
            .Line("<label for=\"palette-input\">Client or view</label>")
            .Line("<input id=\"palette-input\" type=\"search\" autocomplete=\"off\" aria-controls=\"palette-list\">")
            .Line("<ul id=\"palette-list\">");
        foreach (var v in Views)
        {
            h.Raw("<li><a").Attr("href", v.Href).Raw(">").Text($"View: {v.Label}").Line("</a></li>");
        }

        foreach (var c in clients.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            h.Raw("<li><a").Attr("href", $"/clients/{Html.UrlSegment(c.Id)}").Raw(">").Text(c.Name).Line("</a></li>");
        }

        return h.Line("</ul>")
            .Line("<form method=\"dialog\"><button type=\"submit\">Close <kbd>Esc</kbd></button></form>")
            .Line("</dialog>")
            .ToString();
    }

    /// <param name="board">The ranked board.</param>
    /// <param name="unmatchedMail">Unmatched mail count for the window (B06d); null leaves the line out.</param>
    public string RankedBody(RankedBoard board, int? unmatchedMail = null)
    {
        ArgumentNullException.ThrowIfNull(board);
        var h = new Html();
        h.Raw("<h1>Needs me today <span class=\"sub\">as of ").Text(Html.Time(board.AsOf, options.TimeZone)).Line("</span></h1>");
        if (unmatchedMail is { } count)
        {
            h.Raw(UnmatchedCountLine(count, (int)Math.Round(options.UnmatchedWindow.TotalDays)));
        }

        h.Raw("<section aria-labelledby=\"needs-h\"><h2 id=\"needs-h\">Red and amber (").Text(Count(board.NeedsMe.Count)).Line(")</h2>");
        if (board.NeedsMe.Count == 0)
        {
            h.Line("<p class=\"empty\">No client has a red or amber item right now.</p>");
        }
        else
        {
            RankedList(h, board.NeedsMe);
        }

        h.Line("</section>");
        if (board.Snoozed.Count > 0)
        {
            h.Raw("<section aria-labelledby=\"snoozed-h\"><h2 id=\"snoozed-h\">Snoozed (").Text(Count(board.Snoozed.Count)).Line(")</h2>")
                .Line("<ul class=\"rows\">");
            foreach (var s in board.Snoozed)
            {
                h.Raw("<li class=\"row\" data-nav-row>").Raw(Html.Badge(s.LevelBeneath)).Raw(" <a class=\"name\"").Attr("href", $"/clients/{Html.UrlSegment(s.Client.Id)}").Raw(">").Text(s.Client.Name).Raw("</a>")
                    .Raw(" <span class=\"reason\">Snoozed until ").Text(Html.Time(s.Until, options.TimeZone)).Raw(": ").Text(s.Reason).Line("</span></li>");
            }

            h.Line("</ul></section>");
        }

        h.Raw("<section aria-labelledby=\"quiet-h\"><h2 id=\"quiet-h\">Quiet (").Text(Count(board.Quiet.Count)).Line(")</h2>");
        RankedList(h, board.Quiet);
        return h.Line("</section>").ToString();
    }

    private void RankedList(Html h, IReadOnlyList<RankedClient> rows)
    {
        h.Line("<ol class=\"rows\">");
        foreach (var r in rows)
        {
            h.Raw("<li class=\"row\" data-nav-row").Attr("value", r.Rank.ToString(CultureInfo.InvariantCulture)).Raw(">")
                .Raw(Html.Badge(r.Level)).Raw(" <a class=\"name\"").Attr("href", $"/clients/{Html.UrlSegment(r.Client.Id)}").Raw(">").Text(r.Client.Name).Raw("</a>");
            if (r.Client.Vip)
            {
                h.Raw(" <span class=\"tag\">VIP</span>");
            }

            h.Raw(" <span class=\"reason\">").Text(r.Reason).Raw("</span>");
            if (r.LastAt is { } last)
            {
                h.Raw(" <time").Attr("datetime", Html.IsoTime(last)).Raw(">").Text(Html.Time(last, options.TimeZone)).Raw("</time>");
            }

            h.Line("</li>");
        }

        h.Line("</ol>");
    }

    public string TimelineBody(IReadOnlyList<TimelineItem> items, bool includeNoise, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(items);
        var h = new Html();
        var hours = ((int)Math.Round(options.Window.TotalHours)).ToString(CultureInfo.InvariantCulture);
        h.Raw("<h1>Timeline <span class=\"sub\">last ").Text(hours).Raw(" h to ").Text(Html.Time(asOf, options.TimeZone)).Line("</span></h1>");
        h.Raw("<p class=\"filters\">")
            .Raw(includeNoise
                ? "<a href=\"/timeline\">Hide quiet items</a>"
                : "<a href=\"/timeline?noise=1\">Show quiet items too</a>")
            .Line("</p>");
        TimelineList(h, items, showClient: true);
        return h.ToString();
    }

    private void TimelineList(Html h, IReadOnlyList<TimelineItem> items, bool showClient)
    {
        if (items.Count == 0)
        {
            h.Line("<p class=\"empty\">Nothing in this period.</p>");
            return;
        }

        h.Line("<ol class=\"rows timeline\">");
        foreach (var i in items)
        {
            h.Raw("<li class=\"row\" data-nav-row>").Raw("<time").Attr("datetime", Html.IsoTime(i.At)).Raw(">").Text(Html.Time(i.At, options.TimeZone)).Raw("</time> ")
                .Raw(Html.Badge(i.Level)).Raw(" <span class=\"src\">").Text(Html.SourceLabel(i.Source)).Raw("</span> ");
            if (showClient)
            {
                if (i.ClientId is not null)
                {
                    h.Raw("<a class=\"name\"").Attr("href", $"/clients/{Html.UrlSegment(i.ClientId)}").Raw(">").Text(i.ClientName ?? i.ClientId).Raw("</a> ");
                }
                else
                {
                    h.Raw("<span class=\"name\">Unmatched</span> ");
                }
            }

            h.Raw("<span class=\"subject\">").Text(i.Subject).Raw("</span> <span class=\"reason\">").Text(i.Reason).Line("</span></li>");
        }

        h.Line("</ol>");
    }

    public string TilesBody(RankedBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var h = new Html();
        h.Raw("<h1>Tiles <span class=\"sub\">as of ").Text(Html.Time(board.AsOf, options.TimeZone)).Line("</span></h1>");
        h.Line("<ul class=\"tiles\">");
        foreach (var r in board.NeedsMe.Concat(board.Quiet))
        {
            h.Raw("<li class=\"tile tile-").Raw(r.Level.ToString().ToLowerInvariant()).Raw("\" data-nav-row>")
                .Raw("<a class=\"name\"").Attr("href", $"/clients/{Html.UrlSegment(r.Client.Id)}").Raw(">").Text(r.Client.Name).Raw("</a> ")
                .Raw(Html.Badge(r.Level))
                .Raw(" <span class=\"counts\">").Text($"{r.Counts.Red} red, {r.Counts.Amber} amber, {r.Counts.Info} info").Raw("</span>")
                .Raw(" <span class=\"reason\">").Text(r.Reason).Line("</span></li>");
        }

        foreach (var s in board.Snoozed)
        {
            h.Raw("<li class=\"tile tile-snoozed\" data-nav-row>")
                .Raw("<a class=\"name\"").Attr("href", $"/clients/{Html.UrlSegment(s.Client.Id)}").Raw(">").Text(s.Client.Name).Raw("</a> ")
                .Raw("<span class=\"lvl lvl-snoozed\"><span aria-hidden=\"true\">◷</span> SNOOZED</span>")
                .Raw(" <span class=\"reason\">").Text(s.Reason).Line("</span></li>");
        }

        return h.Line("</ul>").ToString();
    }

    public string ClientBody(
        BoardClient client,
        RankedClient? ranked,
        SnoozedClient? snoozed,
        IReadOnlyList<TimelineItem> items,
        IReadOnlyList<ClientNote> notes,
        string? error)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(notes);
        var id = Html.UrlSegment(client.Id);
        var h = new Html();
        h.Raw("<h1>").Text(client.Name);
        if (client.Vip)
        {
            h.Raw(" <span class=\"tag\">VIP</span>");
        }

        h.Line("</h1>");
        if (error is not null)
        {
            h.Raw("<p class=\"error\" role=\"alert\">").Text(error).Line("</p>");
        }

        if (snoozed is not null)
        {
            h.Raw("<p class=\"summary\">").Raw(Html.Badge(snoozed.LevelBeneath)).Raw(" Snoozed until ").Text(Html.Time(snoozed.Until, options.TimeZone)).Raw(": ").Text(snoozed.Reason).Line("</p>")
                .Raw("<form method=\"post\"").Attr("action", $"/clients/{id}/unsnooze").Line("><button type=\"submit\">End snooze</button></form>");
        }
        else if (ranked is not null)
        {
            h.Raw("<p class=\"summary\">").Raw(Html.Badge(ranked.Level)).Raw(" Rank ").Text(ranked.Rank.ToString(CultureInfo.InvariantCulture)).Raw(": ").Text(ranked.Reason).Line("</p>");
            h.Raw("<form method=\"post\" class=\"snooze\"").Attr("action", $"/clients/{id}/snooze").Line(">")
                .Line("<fieldset><legend>Snooze this client</legend>")
                .Line("<label for=\"snooze-hours\">For</label>")
                .Line("<select id=\"snooze-hours\" name=\"hours\">");
            foreach (var hours in SnoozeStore.AllowedHours)
            {
                h.Raw("<option").Attr("value", hours.ToString(CultureInfo.InvariantCulture)).Raw(">").Text($"{hours} h").Line("</option>");
            }

            h.Line("</select>")
                .Line("<label for=\"snooze-reason\">Reason (required)</label>")
                .Line($"<input id=\"snooze-reason\" name=\"reason\" type=\"text\" required minlength=\"{SnoozeStore.MinReasonLength}\" maxlength=\"{SnoozeStore.MaxReasonLength}\">")
                .Line("<button type=\"submit\">Snooze</button>")
                .Line("</fieldset></form>");
        }

        h.Line("<section aria-labelledby=\"notes-h\"><h2 id=\"notes-h\">Notes</h2>");
        h.Raw("<form method=\"post\" class=\"note\"").Attr("action", $"/clients/{id}/notes").Line(">")
            .Line("<label for=\"note-text\">Add a note</label>")
            .Line($"<textarea id=\"note-text\" name=\"text\" rows=\"3\" required maxlength=\"{NoteStore.MaxLength}\"></textarea>")
            .Line("<button type=\"submit\">Save note</button>")
            .Line("</form>");
        if (notes.Count == 0)
        {
            h.Line("<p class=\"empty\">No notes yet.</p>");
        }
        else
        {
            h.Line("<ul class=\"notes\">");
            foreach (var n in notes)
            {
                h.Raw("<li><time").Attr("datetime", Html.IsoTime(n.At)).Raw(">").Text(Html.Time(n.At, options.TimeZone)).Raw("</time> ").Text(n.Text).Line("</li>");
            }

            h.Line("</ul>");
        }

        h.Line("</section>");
        var days = ((int)Math.Round(options.VaultWindow.TotalDays)).ToString(CultureInfo.InvariantCulture);
        h.Raw("<section aria-labelledby=\"vault-h\"><h2 id=\"vault-h\">Timeline, last ").Text(days).Line(" days (read-only)</h2>");
        TimelineList(h, items, showClient: false);
        return h.Line("</section>").ToString();
    }

    /// <summary>The ranked view's "Unmatched mail" line: a link to the list when there is any, plain text otherwise.</summary>
    public static string UnmatchedCountLine(int count, int days = 30)
    {
        var label = $"Unmatched mail (last {days.ToString(CultureInfo.InvariantCulture)} days): ";
        var h = new Html().Raw("<p class=\"unmatched\">");
        if (count > 0)
        {
            h.Raw("<a href=\"/unmatched\">").Text(label + count.ToString(CultureInfo.InvariantCulture)).Raw("</a>");
        }
        else
        {
            h.Text(label + "none");
        }

        return h.Line("</p>").ToString();
    }

    /// <summary>Unmatched mail list: time and pointer per row, no subject (B06d).</summary>
    public string UnmatchedBody(IReadOnlyList<UnmatchedMail> items, int total)
    {
        ArgumentNullException.ThrowIfNull(items);
        var days = ((int)Math.Round(options.UnmatchedWindow.TotalDays)).ToString(CultureInfo.InvariantCulture);
        var h = new Html();
        h.Raw("<h1>Unmatched mail <span class=\"sub\">last ").Text(days).Line(" days</span></h1>")
            .Line("<p>Mail from senders that match no client file (or more than one). Add the sender's domain to a client YAML file to put it on that client's board. Subjects stay encrypted until you open one; each opening is audited.</p>");
        if (items.Count == 0)
        {
            return h.Line("<p class=\"empty\">No unmatched mail.</p>").ToString();
        }

        if (total > items.Count)
        {
            h.Raw("<p>Showing the newest ").Text(Count(items.Count)).Raw(" of ").Text(Count(total)).Line(".</p>");
        }

        h.Line("<table class=\"unmatched-list\">")
            .Line("<caption>Unmatched mail, newest first</caption>")
            .Line("<thead><tr><th scope=\"col\">Received</th><th scope=\"col\">Message pointer</th><th scope=\"col\">Subject</th></tr></thead>")
            .Line("<tbody>");
        foreach (var m in items)
        {
            h.Raw("<tr data-nav-row><td>").Text(Html.Time(m.At, options.TimeZone)).Raw("</td><td><code>").Text(m.PointerId).Raw("</code></td><td><a")
                .Attr("href", $"/unmatched/{Html.UrlSegment(m.EventId)}").Raw(">Show subject<span class=\"visually-hidden\"> of ").Text(m.PointerId).Line("</span></a></td></tr>");
        }

        return h.Line("</tbody>").Line("</table>").ToString();
    }

    /// <summary>One unmatched mail with its decrypted subject (shown only after an audit entry).</summary>
    public string UnmatchedSubjectBody(UnmatchedMail item, string subject)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(subject);
        return new Html()
            .Line("<h1>Unmatched mail</h1>")
            .Line("<dl class=\"unmatched-item\">")
            .Raw("<dt>Received</dt><dd>").Text(Html.Time(item.At, options.TimeZone)).Line("</dd>")
            .Raw("<dt>Message pointer</dt><dd><code>").Text(item.PointerId).Line("</code></dd>")
            .Raw("<dt>Subject</dt><dd>").Text(subject).Line("</dd>")
            .Line("</dl>")
            .Line("<p><a href=\"/unmatched\">Back to unmatched mail</a></p>")
            .ToString();
    }

    /// <summary>Quick-log form (B07). Client first and focused, then summary, so pick + type + Enter saves the call.</summary>
    public string QuickLogBody(IReadOnlyList<BoardClient> clients, DateTimeOffset startedAt, string? error)
    {
        ArgumentNullException.ThrowIfNull(clients);
        var h = new Html();
        h.Line("<h1>Log a call</h1>");
        if (error is not null)
        {
            h.Raw("<p class=\"error\" role=\"alert\">").Text(error).Line("</p>");
        }

        h.Raw("<p class=\"call-timer\">Timer: <time id=\"call-timer\"").Attr("datetime", Html.IsoTime(startedAt)).Raw(" data-started=\"").Raw(Html.Enc(startedAt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture))).Raw("\">0:00</time>")
            .Line(" <span class=\"detail\">Leave minutes empty to log the time since this form opened.</span></p>")
            .Line("<form method=\"post\" action=\"/calls\" class=\"quick-log\">")
            .Raw("<input type=\"hidden\" name=\"started\"").Attr("value", startedAt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)).Line(">")
            .Line("<label for=\"call-client\">Client</label>")
            .Line("<select id=\"call-client\" name=\"client\" autofocus>")
            .Line("<option value=\"\">No client / unknown</option>");
        foreach (var c in clients.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            h.Raw("<option").Attr("value", c.Id).Raw(">").Text(c.Name).Line("</option>");
        }

        h.Line("</select>")
            .Line("<label for=\"call-summary\">Summary (draft time entry note)</label>")
            .Line($"<input id=\"call-summary\" name=\"summary\" type=\"text\" maxlength=\"{QuickLog.MaxSummaryLength}\" autocomplete=\"off\">")
            .Line("<fieldset><legend>Direction</legend>")
            .Line("<label><input type=\"radio\" name=\"direction\" value=\"outgoing\" checked> Outgoing</label>")
            .Line("<label><input type=\"radio\" name=\"direction\" value=\"incoming\"> Incoming</label>")
            .Line("</fieldset>")
            .Line("<label for=\"call-number\">Number (optional; stored as a hash and last 4 digits)</label>")
            .Line($"<input id=\"call-number\" name=\"number\" type=\"tel\" maxlength=\"{QuickLog.MaxNumberLength}\" autocomplete=\"off\">")
            .Line("<label for=\"call-minutes\">Minutes (optional)</label>")
            .Line($"<input id=\"call-minutes\" name=\"minutes\" type=\"number\" min=\"1\" max=\"{QuickLog.MaxMinutes}\" inputmode=\"numeric\">")
            .Line("<button type=\"submit\">Save call <kbd>Enter</kbd></button>")
            .Line("</form>")
            .Line("<p class=\"detail\">Saves a call on the client's timeline and a draft time entry. Nothing is sent to ConnectWise.</p>");
        return h.ToString();
    }

    /// <summary>Recent calls with their time status (B07).</summary>
    public string CallsBody(IReadOnlyList<LoggedCall> calls, IReadOnlyList<BoardClient> clients, LoggedCall? saved)
    {
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(clients);
        var names = clients.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);
        string ClientName(string? id) => id is null ? "No client" : names.GetValueOrDefault(id, id);
        var days = ((int)Math.Round(options.CallsWindow.TotalDays)).ToString(CultureInfo.InvariantCulture);
        var h = new Html();
        h.Raw("<h1>Calls <span class=\"sub\">last ").Text(days).Line(" days</span></h1>");
        if (saved is not null)
        {
            h.Raw("<p class=\"saved\" role=\"status\">Call saved: ").Text(ClientName(saved.ClientId)).Raw(", ")
                .Text(saved.DraftMinutes is { } m ? $"{m.ToString(CultureInfo.InvariantCulture)} min draft time entry" : "no draft").Line(".</p>");
        }

        h.Line("<p><a href=\"/calls/new\">Log a call <kbd>c</kbd></a></p>");
        var flagged = calls.Count(c => c.Status == CallTimeStatus.NoTimeLogged);
        h.Raw("<p class=\"calls-flagged\">").Text(flagged == 0 ? "Every connected call has time logged." : $"{Count(flagged)} connected call(s) with no time logged.").Line("</p>");
        if (calls.Count == 0)
        {
            return h.Line("<p class=\"empty\">No calls in this period.</p>").ToString();
        }

        h.Line("<table class=\"calls-list\">")
            .Line("<caption>Calls, newest first</caption>")
            .Line("<thead><tr><th scope=\"col\">When</th><th scope=\"col\">Client</th><th scope=\"col\">Call</th><th scope=\"col\">Number</th><th scope=\"col\">Time logged</th></tr></thead>")
            .Line("<tbody>");
        foreach (var c in calls)
        {
            h.Raw("<tr data-nav-row><td><time").Attr("datetime", Html.IsoTime(c.At)).Raw(">").Text(Html.Time(c.At, options.TimeZone)).Raw("</time></td><td>");
            if (c.ClientId is not null)
            {
                h.Raw("<a").Attr("href", $"/clients/{Html.UrlSegment(c.ClientId)}").Raw(">").Text(ClientName(c.ClientId)).Raw("</a>");
            }
            else
            {
                h.Text("No client");
            }

            h.Raw("</td><td>").Text(CallLabel(c)).Raw("</td><td>").Text(c.Last4 is null ? "hidden" : "…" + c.Last4).Raw("</td><td>")
                .Raw(StatusCell(c)).Line("</td></tr>");
        }

        return h.Line("</tbody>").Line("</table>").ToString();
    }

    private static string CallLabel(LoggedCall c)
    {
        var what = c.Direction switch
        {
            Board.Core.Calls.CallDirection.Incoming => "Incoming",
            Board.Core.Calls.CallDirection.Outgoing => "Outgoing",
            Board.Core.Calls.CallDirection.Missed => "Missed",
            Board.Core.Calls.CallDirection.Voicemail => "Voicemail",
            Board.Core.Calls.CallDirection.Rejected => "Rejected",
            Board.Core.Calls.CallDirection.Blocked => "Blocked",
            _ => "Call",
        };
        var length = c.DurationSeconds <= 0 ? string.Empty : c.DurationSeconds < 60 ? $", {Count(c.DurationSeconds)} s" : $", {Count((c.DurationSeconds + 59) / 60)} min";
        return what + length + (c.Origin == Board.Core.Calls.CallOrigin.Manual ? " (logged here)" : " (phone)");
    }

    private static string StatusCell(LoggedCall c) => c.Status switch
    {
        CallTimeStatus.Logged => new Html().Raw("<span class=\"lvl lvl-info\"><span aria-hidden=\"true\">✓</span> ").Text(c.DraftMinutes is { } m ? $"{Count(m)} min draft" : "Logged").Raw("</span>").ToString(),
        CallTimeStatus.NoTimeLogged => "<span class=\"lvl lvl-amber\"><span aria-hidden=\"true\">◆</span> NO TIME LOGGED</span>",
        CallTimeStatus.Short => "Short call",
        _ => "Not connected",
    };

    public static string NotFoundBody(string what) =>
        new Html().Raw("<h1>Not found</h1>\n<p>").Text(what).Line("</p>").Line("<p><a href=\"/\">Back to the ranked list</a></p>").ToString();

    public static string ErrorBody(string message) =>
        new Html().Raw("<h1>Action not applied</h1>\n<p role=\"alert\">").Text(message).Line("</p>").Line("<p><a href=\"/\">Back to the ranked list</a></p>").ToString();

    /// <summary>Lock screen: no client data, only the unlock button.</summary>
    public static string LockPage(string unlockPath = "/unlock")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unlockPath);
        var h = new Html();
        return h.Line("<!DOCTYPE html>")
            .Line("<html lang=\"en\">")
            .Line("<head>")
            .Line("<meta charset=\"utf-8\">")
            .Line("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">")
            .Line("<title>Locked · Board</title>")
            .Line("<link rel=\"stylesheet\" href=\"/assets/app.css\">")
            .Line("<script src=\"/assets/app.js\" defer></script>")
            .Line("</head>")
            .Line("<body class=\"locked\">")
            .Line("<main id=\"main\">")
            .Line("<h1>Board locked</h1>")
            .Line("<p>Client data is hidden.</p>")
            .Raw("<form method=\"post\" class=\"unlock-form\"").Attr("action", unlockPath).Line("><button type=\"submit\" autofocus>Unlock</button></form>")
            .Line("</main>")
            .Line("</body>")
            .Line("</html>")
            .ToString();
    }

    private static string Count(int n) => n.ToString(CultureInfo.InvariantCulture);
}

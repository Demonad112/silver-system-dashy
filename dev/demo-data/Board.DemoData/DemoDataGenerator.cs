using Board.Core.Events;
using Board.Rules.Model;

namespace Board.DemoData;

/// <summary>A synthetic demo client. Names are invented; nothing maps to a real business.</summary>
public sealed record DemoClient(string Id, string Name, bool Vip, string Keyword, IReadOnlyList<string> Devices)
{
    public string OwnerSender => $"s-{Id}-owner";

    public ClientContext ToContext() => new(
        Id,
        Vip,
        [Keyword],
        new HashSet<string>([OwnerSender], StringComparer.Ordinal),
        Devices);
}

/// <summary>Demo clients plus their pointer events (subjects are synthetic text; no bodies exist).</summary>
public sealed record DemoDataSet(IReadOnlyList<DemoClient> Clients, IReadOnlyList<Event> Events);

/// <summary>
/// Deterministic synthetic board data for <c>--demo-data</c>: by default 75 clients and 30 days
/// ending at <c>end</c>. Same seed + end gives byte-identical output.
/// </summary>
public static class DemoDataGenerator
{
    public const long DefaultSeed = 20261209;
    public const int DefaultClients = 75;
    public const int DefaultDays = 30;
    public const int DefaultEventsPerDay = 400;

    private static readonly string[] Prefixes =
    [
        "Alder", "Birch", "Cedar", "Dunmore", "Elm", "Fir Ridge", "Grove", "Hazel", "Ivy", "Juniper",
        "Kestrel", "Linden", "Maple", "Nettle", "Oakridge", "Pine Hollow", "Quill", "Rowan", "Spruce", "Tamarack",
        "Umber", "Vale", "Willow", "Yarrow", "Zinnia",
    ];

    private static readonly (string Trade, string Keyword)[] Trades =
    [
        ("Roofing", "payroll"), ("Plumbing", "dispatch"), ("Dental", "x-ray"), ("Electric", "estimating"),
        ("Bakery", "till"), ("Framing", "payroll"), ("Landscaping", "invoicing"), ("Accounting", "tax filing"),
        ("Cabinetry", "cnc"), ("HVAC", "dispatch"), ("Concrete", "batch plant"), ("Law", "e-filing"),
        ("Excavating", "scale ticket"), ("Fabrication", "plasma"), ("Glass", "template"),
    ];

    private static readonly string[] Vendors = ["Northwind Software", "Brightline Telecom", "Cobalt Backup", "Meridian Hosting", "Tallis Office Supply"];

    public static IReadOnlyList<DemoClient> Clients(int count = DefaultClients)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Prefixes.Length * Trades.Length);
        var list = new List<DemoClient>(count);
        for (var i = 0; i < count; i++)
        {
            var prefix = Prefixes[i % Prefixes.Length];
            var round = i / Prefixes.Length;
            var (trade, keyword) = Trades[((i * 7) + round) % Trades.Length];
            var code = new string(prefix.Where(char.IsLetter).Take(3).ToArray()).ToLowerInvariant() + (round + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var upper = code.ToUpperInvariant();
            list.Add(new DemoClient(
                code,
                $"{prefix} {trade}",
                i % 9 == 2,
                keyword,
                [$"SRV-{upper}", $"DC-{upper}", $"PC-{upper}-01", $"PC-{upper}-02", $"PC-{upper}-03"]));
        }

        return list;
    }

    public static DemoDataSet Generate(
        DateTimeOffset end,
        int clientCount = DefaultClients,
        int days = DefaultDays,
        int eventsPerDay = DefaultEventsPerDay,
        long seed = DefaultSeed)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(days);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventsPerDay);
        var clients = Clients(clientCount);
        var rng = new DemoPrng(seed);
        var events = new List<Event>(days * eventsPerDay);
        var start = end.AddDays(-days);
        var minutes = days * 24 * 60;
        var seq = 0;
        var table = Scenarios();
        var totalWeight = table.Sum(s => s.Weight);

        for (var i = 0; i < days * eventsPerDay; i++)
        {
            var at = start.AddSeconds(1 + rng.Next((minutes * 60) - 1));
            var client = rng.Pick(clients);
            var pick = rng.Next(totalWeight);
            var scenario = table[^1];
            foreach (var s in table)
            {
                if (pick < s.Weight)
                {
                    scenario = s;
                    break;
                }

                pick -= s.Weight;
            }

            events.Add(scenario.Build(new Ctx(rng, client, at, ++seq)));
        }

        // Correlated incidents: Datto alert, CW ticket and client mail about one server (3 per day).
        for (var day = 0; day < days; day++)
        {
            for (var k = 0; k < 3; k++)
            {
                var client = rng.Pick(clients);
                var server = client.Devices[rng.Next(2)];
                var at = start.AddDays(day).AddMinutes(30 + rng.Next((24 * 60) - 90));
                var t = ++seq;
                events.Add(Make(at, Source.Datto, Kind.Alert, client.Id, server, $"[Datto] Device offline: {server}", "datto-alert", $"d-{t}", 90, null));
                events.Add(Make(at.AddMinutes(5), Source.ConnectWise, Kind.Ticket, client.Id, server, $"Ticket #{20000 + t} [P1] {server} not responding", "cw-ticket", $"t-{t}", 90, null));
                events.Add(Make(at.AddMinutes(15), Source.Mail, Kind.Message, client.Id, null, $"{server} is down, nobody can reach files", "graph-msg", $"m-{t}", 0, $"s-{client.Id}-2"));
            }
        }

        var sorted = events
            .Where(e => e.At <= end)
            .OrderBy(e => e.At)
            .ThenBy(e => e.Id, StringComparer.Ordinal)
            .ToList();
        return new DemoDataSet(clients, sorted);
    }

    private static Event Make(DateTimeOffset at, Source source, Kind kind, string client, string? device, string subject, string scheme, string id, int hint, string? sender)
    {
        var pointer = new Pointer(scheme, id);
        return new Event(pointer.EventId(source), at, source, kind, client, device, subject, pointer, sender, hint);
    }

    private readonly record struct Ctx(DemoPrng Rng, DemoClient Client, DateTimeOffset At, int Seq)
    {
        public string Server => Client.Devices[Rng.Next(2)];

        public string Workstation => Client.Devices[2 + Rng.Next(3)];

        public string Sender => $"s-{Client.Id}-{1 + Rng.Next(4)}";

        public string Vendor => Rng.Pick(Vendors);

        public Event Alert(string subject, int hint, string? device) =>
            Make(At, Source.Datto, Kind.Alert, Client.Id, device, subject, "datto-alert", $"d-{Seq}", hint, null);

        public Event Ticket(string subject, int hint) =>
            Make(At, Source.ConnectWise, Kind.Ticket, Client.Id, null, $"Ticket #{20000 + Seq} {subject}", "cw-ticket", $"t-{Seq}", hint, null);

        public Event Mail(string subject, string? sender = null) =>
            Make(At, Source.Mail, Kind.Message, Client.Id, null, subject, "graph-msg", $"m-{Seq}", 0, sender ?? Sender);
    }

    private sealed record Scenario(int Weight, Func<Ctx, Event> Build);

    private static List<Scenario> Scenarios() =>
    [
        new(3, c => c.Alert($"[Datto] Device offline: {c.Server}", 90, c.Server)),
        new(2, c => c.Alert($"[Datto] Critical: Disk C: {95 + c.Rng.Next(5)}% full on {c.Server}", 90, c.Server)),
        new(1, c => c.Alert($"[Datto] Antivirus threat detected on {c.Workstation}", 90, c.Workstation)),
        new(3, c => c.Alert($"[Datto] Backup job failed on {c.Server}", 70, c.Server)),
        new(6, c => c.Alert($"[Datto] Warning: Disk C: {82 + c.Rng.Next(8)}% full on {c.Workstation}", 40, c.Workstation)),
        new(60, c => c.Alert($"[Datto] Patch policy: {1 + c.Rng.Next(9)} updates pending on {c.Workstation}", 20, c.Workstation)),
        new(40, c => c.Alert($"[Datto] Device offline: {c.Workstation}", 40, c.Workstation)),
        new(100, c => c.Alert($"[Datto] Resolved: Device offline on {c.Workstation}", 0, c.Workstation)),
        new(2, c => c.Ticket($"[P1] {c.Rng.Pick(new[] { "Email down for the whole office", "Cannot take card payments", "Phones not ringing" })}", 90)),
        new(8, c => c.Ticket($"[P2] {c.Rng.Pick(new[] { "Shared drive not accessible for two users", "Printer offline in front office", "VPN drops every hour" })}", 70)),
        new(15, c => c.Ticket($"[P3] {c.Rng.Pick(new[] { "New hire setup", "Replace old monitor", "Install CAD plug-in" })}", 40)),
        new(45, c => c.Ticket($"closed: {c.Rng.Pick(new[] { "Mailbox quota raised", "Scanner reinstalled", "Wi-Fi password reset done" })}", 0)),
        new(8, c => c.Ticket("updated: client replied", 40)),
        new(160, c => c.Mail(c.Rng.Pick(new[] { $"{c.Vendor} newsletter: monthly roundup", $"Webinar invite: {c.Vendor} security basics", $"Unsubscribe options for {c.Vendor} updates" }), $"s-vendor-{c.Rng.Next(5)}")),
        new(50, c => c.Mail(c.Rng.Pick(new[] { "Automatic reply: Out of the office until Monday", "Delivery Status Notification (Delay)" }))),
        new(40, c => c.Mail($"Invoice {1000 + c.Rng.Next(9000)} from {c.Vendor}", $"s-vendor-{c.Rng.Next(5)}")),
        new(120, c => c.Mail(c.Rng.Pick(new[] { "Thanks!", "Re: schedule for Thursday", "FYI: office closed Monday", "Thank you for the quick fix" }))),
        new(20, c => c.Mail(c.Rng.Pick(new[] { "Request: add new user for Monday start", "Please add a user to the shared mailbox", "Quote for 3 new laptops", "Printer in the back office is jamming" }))),
        new(3, c => c.Mail(c.Rng.Pick(new[] { "URGENT: cannot log in to anything", "Everything is down, whole office stopped", "Emergency: no internet, customers waiting" }))),
        new(4, c => c.Mail(c.Rng.Pick(new[] { "Quick question", "Re: schedule" }), c.Client.OwnerSender)),
        new(1, c => c.Mail("URGENT: can you call me", c.Client.OwnerSender)),
        new(4, c => c.Mail($"Problem with {c.Client.Keyword} this morning")),
    ];
}

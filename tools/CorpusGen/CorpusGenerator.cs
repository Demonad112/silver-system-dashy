using Board.Core.Events;
using Board.Rules.Model;
using Board.Rules.Replay;

namespace CorpusGen;

/// <summary>
/// Generates a labeled, fully synthetic 14-day corpus of pointer events (about 300 per day).
/// Labels come from the scenario that produced the event, never from running the rules, so the
/// replay accuracy is an honest measure. Some scenarios are deliberately ambiguous and will be missed.
/// </summary>
public static class CorpusGenerator
{
    public const long DefaultSeed = 20261123;
    public const int Days = 14;
    public const int EventsPerDay = 300;
    public const int IncidentsPerDay = 3;
    public const int Version = 1;

    private static readonly DateTimeOffset Start = new(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);

    private static readonly (string Code, string Name, bool Vip, string Keyword)[] ClientDefs =
    [
        ("ALD", "Alder Roofing", false, "payroll"),
        ("BIR", "Birch Plumbing", false, "dispatch"),
        ("CED", "Cedar Dental", true, "x-ray"),
        ("DUN", "Dunmore Electric", false, "estimating"),
        ("ELM", "Elm Street Bakery", false, "till"),
        ("FIR", "Fir Ridge Framing", false, "payroll"),
        ("GRO", "Grove Landscaping", false, "invoicing"),
        ("HAZ", "Hazel Accounting", true, "tax filing"),
        ("IVY", "Ivy Cabinetry", false, "cnc"),
        ("JUN", "Juniper HVAC", false, "dispatch"),
        ("KES", "Kestrel Concrete", false, "batch plant"),
        ("LIN", "Linden Law", true, "e-filing"),
        ("MAP", "Maple Excavating", false, "scale ticket"),
        ("NET", "Nettle Fabrication", false, "plasma"),
        ("OAK", "Oakridge Paving", false, "payroll"),
        ("PIN", "Pine Hollow Vet", false, "lab results"),
        ("QUI", "Quill Print Shop", false, "press"),
        ("ROW", "Rowan Insulation", false, "estimating"),
        ("SPR", "Spruce Drywall", false, "invoicing"),
        ("TAM", "Tamarack Glass", false, "template"),
    ];

    private static readonly string[] NoiseVendors = ["Northwind Software", "Brightline Telecom", "Cobalt Backup", "Meridian Hosting", "Tallis Office Supply", "Zephyr Security Training"];

    public static Corpus Generate(long seed = DefaultSeed)
    {
        var rng = new Prng(seed);
        var clients = ClientDefs.Select(d => new CorpusClient(
            d.Code.ToLowerInvariant(),
            d.Name,
            d.Vip,
            [d.Keyword],
            [$"s-{d.Code.ToLowerInvariant()}-owner"],
            Devices(d.Code))).ToList();

        var events = new List<CorpusEvent>();
        var seq = 0;
        var ticket = 10000;

        for (var day = 0; day < Days; day++)
        {
            var dayStart = Start.AddDays(day);
            for (var i = 0; i < IncidentsPerDay; i++)
            {
                AddIncident(events, rng, clients, dayStart, ref seq, ref ticket);
            }

            var table = Scenarios();
            var totalWeight = table.Sum(s => s.Weight);
            for (var i = 0; i < EventsPerDay - (IncidentsPerDay * 3); i++)
            {
                var pick = rng.Next(totalWeight);
                var scenario = table[0];
                foreach (var s in table)
                {
                    if (pick < s.Weight)
                    {
                        scenario = s;
                        break;
                    }

                    pick -= s.Weight;
                }

                var client = rng.Pick(clients);
                var at = dayStart.AddMinutes(rng.Next(24 * 60)).AddSeconds(rng.Next(60));
                events.Add(scenario.Build(new Ctx(rng, client, at, ++seq, ++ticket)));
            }
        }

        var sorted = events
            .OrderBy(e => e.At)
            .ThenBy(e => e.Scheme, StringComparer.Ordinal)
            .ThenBy(e => e.Ref, StringComparer.Ordinal)
            .ToList();
        var manifest = new CorpusManifest("CorpusGen", Version, seed, Days, sorted.Count, Start.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        return new Corpus(manifest, clients, sorted);
    }

    private static List<string> Devices(string code)
    {
        var c = code.ToUpperInvariant();
        return [$"SRV-{c}01", $"DC-{c}01", $"PC-{c}01", $"PC-{c}02", $"PC-{c}03", $"PC-{c}04"];
    }

    private static void AddIncident(List<CorpusEvent> events, Prng rng, List<CorpusClient> clients, DateTimeOffset dayStart, ref int seq, ref int ticket)
    {
        var client = rng.Pick(clients);
        var server = client.Devices[rng.Next(2)];
        var at = dayStart.AddMinutes(rng.Next(60, 22 * 60));
        seq++;
        ticket++;
        events.Add(new CorpusEvent(at, Source.Datto, Kind.Alert, client.Id, server, $"[Datto] Device offline: {server}", "datto-alert", $"a-{seq}", 90, null, 0, Level.Red));
        seq++;
        events.Add(new CorpusEvent(at.AddMinutes(4 + rng.Next(8)), Source.ConnectWise, Kind.Ticket, client.Id, server, $"Ticket #{ticket} [P1] {server} not responding", "cw-ticket", $"t-{ticket}", 90, null, 0, Level.Red));
        seq++;
        events.Add(new CorpusEvent(at.AddMinutes(10 + rng.Next(20)), Source.Mail, Kind.Message, client.Id, null, $"{server} is down, nobody can reach files", "graph-msg", $"m-{seq}", 0, $"s-{client.Id}-{1 + rng.Next(4)}", 0, Level.Red));
    }

    private readonly record struct Ctx(Prng Rng, CorpusClient Client, DateTimeOffset At, int Seq, int Ticket)
    {
        public string Server => Client.Devices[Rng.Next(2)];

        public string Workstation => Client.Devices[2 + Rng.Next(4)];

        public string AnyDevice => Client.Devices[Rng.Next(Client.Devices.Count)];

        public string Sender => $"s-{Client.Id}-{1 + Rng.Next(4)}";

        public string Vendor => Rng.Pick(NoiseVendors);
    }

    private sealed record Scenario(int Weight, Func<Ctx, CorpusEvent> Build);

    private static CorpusEvent Alert(Ctx c, string subject, int hint, Level label, string? device, double age = 0) =>
        new(c.At, Source.Datto, Kind.Alert, c.Client.Id, device, subject, "datto-alert", $"a-{c.Seq}", hint, null, age, label);

    private static CorpusEvent Ticket(Ctx c, string subject, int hint, Level label, double age = 0) =>
        new(c.At, Source.ConnectWise, Kind.Ticket, c.Client.Id, null, subject, "cw-ticket", $"t-{c.Ticket}-{c.Seq}", hint, null, age, label);

    private static CorpusEvent Mail(Ctx c, string subject, Level label, string? sender = null, double age = 0) =>
        new(c.At, Source.Mail, Kind.Message, c.Client.Id, null, subject, "graph-msg", $"m-{c.Seq}", 0, sender ?? c.Sender, age, label);

    private static List<Scenario> Scenarios() =>
    [
        // Datto alerts (about 20% of volume)
        new(30, c => Alert(c, $"[Datto] Device offline: {c.Server}", 90, Level.Red, c.Server)),
        new(20, c => Alert(c, $"[Datto] Critical: Disk C: {95 + c.Rng.Next(5)}% full on {c.Server}", 90, Level.Red, c.Server)),
        new(10, c => Alert(c, $"[Datto] Antivirus threat detected on {c.Workstation}", 90, Level.Red, c.Workstation)),
        new(20, c => Alert(c, $"[Datto] Backup job failed on {c.Server}", 70, Level.Amber, c.Server)),
        new(40, c => Alert(c, $"[Datto] Warning: Disk C: {82 + c.Rng.Next(8)}% full on {c.AnyDevice}", 40, Level.Amber, c.AnyDevice)),
        new(80, c => Alert(c, $"[Datto] Patch policy: {1 + c.Rng.Next(9)} updates pending on {c.Workstation}", 20, Level.Info, c.Workstation)),
        new(120, c => Alert(c, $"[Datto] Device offline: {c.Workstation}", 40, Level.Info, c.Workstation)),
        new(140, c => Alert(c, $"[Datto] Resolved: {c.Rng.Pick(new[] { "Device offline", "Disk usage warning", "Service stopped" })} on {c.AnyDevice}", 0, Level.Noise, c.AnyDevice)),
        new(100, c => Alert(c, $"[Datto] Monitor: High CPU on {c.Workstation} (resolved in {2 + c.Rng.Next(8)} min)", 20, Level.Noise, c.Workstation)),
        new(15, c => Alert(c, $"[Datto] Device offline: {c.Client.Id.ToUpperInvariant()}-LABBOX", 40, Level.Red, null)),

        // ConnectWise tickets (about 20%)
        new(30, c => Ticket(c, $"Ticket #{c.Ticket} [P1] {c.Rng.Pick(new[] { "Email down for the whole office", "Cannot take card payments", "Phones not ringing" })}", 90, Level.Red)),
        new(80, c => Ticket(c, $"Ticket #{c.Ticket} [P2] {c.Rng.Pick(new[] { "Shared drive not accessible for two users", "Printer offline in front office", "VPN drops every hour" })}", 70, Level.Amber)),
        new(100, c => Ticket(c, $"Ticket #{c.Ticket} [P3] {c.Rng.Pick(new[] { "New hire setup", "Replace old monitor", "Install CAD plug-in" })}", 40, Level.Info)),
        new(60, c => Ticket(c, $"Ticket #{c.Ticket} [P4] {c.Rng.Pick(new[] { "Question about invoice layout", "Move desk phone", "Cleanup old shared folders" })}", 10, Level.Info)),
        new(120, c => Ticket(c, $"Ticket #{c.Ticket} closed: {c.Rng.Pick(new[] { "Mailbox quota raised", "Scanner reinstalled", "Wi-Fi password reset done" })}", 0, Level.Noise)),
        new(80, c => Ticket(c, $"Ticket #{c.Ticket} updated: client replied", 40, Level.Amber)),
        new(50, c => Ticket(c, $"Ticket #{c.Ticket} time entry missing", 0, Level.Noise)),
        new(50, c => Ticket(c, $"Ticket #{c.Ticket} [P3] {c.Rng.Pick(new[] { "Laptop running slow", "Add shared mailbox", "Outlook keeps asking to sign in" })}", 40, Level.Amber, 26 + c.Rng.Next(30))),
        new(30, c => Ticket(c, $"Ticket #{c.Ticket} [P2] {c.Rng.Pick(new[] { "Accounting software error on save", "Remote desktop refuses connection" })}", 70, Level.Red, 26 + c.Rng.Next(30))),

        // Mail (about 60%)
        new(300, c => Mail(c, c.Rng.Pick(new[] { $"{c.Vendor} newsletter: November roundup", $"{c.Vendor} monthly digest", $"Webinar invite: {c.Vendor} security basics", $"Unsubscribe options for {c.Vendor} updates" }), Level.Noise, $"s-vendor-{c.Rng.Next(6)}")),
        new(140, c => Mail(c, c.Rng.Pick(new[] { "Last chance: 50% off this week", "Limited time offer on toner", "Sale ends Friday: laptops" }), Level.Noise, $"s-vendor-{c.Rng.Next(6)}")),
        new(40, c => Mail(c, "URGENT: last chance to save 40% on licenses", Level.Noise, $"s-vendor-{c.Rng.Next(6)}")),
        new(120, c => Mail(c, c.Rng.Pick(new[] { "Automatic reply: Out of the office until Monday", "Out of office: back on the 3rd", "Delivery Status Notification (Delay)", "Undeliverable: Re: quote draft" }), Level.Noise)),
        new(100, c => Mail(c, c.Rng.Pick(new[] { $"Invoice {1000 + c.Rng.Next(9000)} from {c.Vendor}", $"Statement available for {c.Vendor}", $"Receipt for your {c.Vendor} payment" }), Level.Noise, $"s-vendor-{c.Rng.Next(6)}")),
        new(40, c => Mail(c, $"Action required: renew your {c.Vendor} license", Level.Noise, $"s-vendor-{c.Rng.Next(6)}")),
        new(250, c => Mail(c, c.Rng.Pick(new[] { "Thanks!", "Re: schedule for Thursday", "FYI: office closed Monday", "Thank you for the quick fix", "Fwd: floor plan for new space" }), Level.Info)),
        new(220, c => Mail(c, c.Rng.Pick(new[] { "Request: add new user for Monday start", "Please add jordan to the shared mailbox", "Quote for 3 new laptops", "New hire starting next week, need accounts", "Printer in the back office is jamming" }), Level.Amber)),
        new(70, c => Mail(c, c.Rng.Pick(new[] { "URGENT: cannot log in to anything", "Everything is down, whole office stopped", "We think we've been hacked", "Ransomware message on a screen", "Emergency: no internet, customers waiting", "Cannot access files, nothing is working" }), Level.Red)),
        new(60, c => Mail(c, c.Rng.Pick(new[] { "Quick question", "Re: schedule", "Thanks, one more thing" }), Level.Amber, c.Client.VipSenders[0])),
        new(20, c => Mail(c, c.Rng.Pick(new[] { "URGENT: can you call me", "Need help asap with the server" }), Level.Red, c.Client.VipSenders[0])),
        new(40, c => Mail(c, $"Problem with {c.Client.Keywords[0]} this morning", Level.Amber)),
        new(40, c => Mail(c, "Did you see my last message?", Level.Amber, age: 26 + c.Rng.Next(20))),
        new(30, c => Mail(c, "Following up on yesterday", Level.Info)),
        new(15, c => Mail(c, "Can we talk today?", Level.Red)),
        new(15, c => Mail(c, "Hey, got a minute?", Level.Amber)),
    ];
}

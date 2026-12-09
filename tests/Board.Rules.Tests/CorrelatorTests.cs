using Board.Core.Events;
using Board.Rules.Correlation;
using Board.Rules.Loading;
using Board.Rules.Model;
using Board.Rules.Scoring;

namespace Board.Rules.Tests;

public class CorrelatorTests
{
    private static readonly RuleEngine Engine = new(RuleSetLoader.LoadDirectory(RepoPaths.DefaultRules));
    private static readonly ClientContext Ctx = TestEvents.Context(devices: ["SRV-C101", "PC-C101"]);

    private static ClassifiedEvent Item(Event ev) => new(ev, Engine.Classify(ev, Ctx, ev.At));

    private static ClientContext? Lookup(string? id) => id == "c1" ? Ctx : null;

    [Fact]
    public void Alert_ticket_and_mail_on_the_same_device_collapse_into_one_thread()
    {
        var alert = Item(TestEvents.Make(Source.Datto, Kind.Alert, "[Datto] Device offline: SRV-C101", 90, device: "SRV-C101", at: TestEvents.T0));
        var ticket = Item(TestEvents.Make(Source.ConnectWise, Kind.Ticket, "Ticket #1 [P1] SRV-C101 not responding", 90, device: "srv-c101", at: TestEvents.T0.AddMinutes(5)));
        var mail = Item(TestEvents.Make(Source.Mail, Kind.Message, "SRV-C101 is down, nobody can reach files", at: TestEvents.T0.AddMinutes(15)));

        var threads = new Correlator().Correlate([mail, ticket, alert], Lookup);

        var thread = Assert.Single(threads);
        Assert.Equal(3, thread.Items.Count);
        Assert.Equal("SRV-C101", thread.DeviceKey);
        Assert.Equal(Level.Red, thread.Level);
        Assert.Equal([Source.Mail, Source.Datto, Source.ConnectWise], thread.Sources);
        Assert.False(string.IsNullOrWhiteSpace(thread.Reason));
        Assert.Equal(alert.Event.Id, thread.Items[0].Event.Id);
    }

    [Fact]
    public void Different_clients_devices_or_gaps_beyond_the_window_stay_apart()
    {
        var a = Item(TestEvents.Make(Source.Datto, Kind.Alert, "[Datto] Device offline: SRV-C101", 90, device: "SRV-C101"));
        var otherDevice = Item(TestEvents.Make(Source.Datto, Kind.Alert, "[Datto] Device offline: PC-C101", 40, device: "PC-C101", at: TestEvents.T0.AddMinutes(1)));
        var otherClient = Item(TestEvents.Make(Source.Datto, Kind.Alert, "[Datto] Device offline: SRV-C101", 90, client: "c2", device: "SRV-C101", at: TestEvents.T0.AddMinutes(1)));
        var late = Item(TestEvents.Make(Source.Datto, Kind.Alert, "[Datto] Device offline: SRV-C101", 90, device: "SRV-C101", at: TestEvents.T0.AddHours(3)));

        var threads = new Correlator(TimeSpan.FromHours(2)).Correlate([a, otherDevice, otherClient, late], Lookup);

        Assert.Equal(4, threads.Count);
    }

    [Fact]
    public void Window_chains_so_a_long_running_incident_stays_one_thread()
    {
        var items = Enumerable.Range(0, 5)
            .Select(i => Item(TestEvents.Make(Source.Datto, Kind.Alert, "[Datto] Device offline: SRV-C101", 90, device: "SRV-C101", at: TestEvents.T0.AddMinutes(90 * i))))
            .ToList();
        Assert.Single(new Correlator(TimeSpan.FromHours(2)).Correlate(items, Lookup));
    }

    [Fact]
    public void Events_without_client_or_device_are_never_merged()
    {
        var m1 = Item(TestEvents.Make(Source.Mail, Kind.Message, "Thanks!", at: TestEvents.T0));
        var m2 = Item(TestEvents.Make(Source.Mail, Kind.Message, "Thanks!", at: TestEvents.T0.AddMinutes(1)));
        var noClient = Item(TestEvents.Make(Source.Mail, Kind.Message, "SRV-C101 is down", client: null, at: TestEvents.T0.AddMinutes(2)));
        Assert.Equal(3, new Correlator().Correlate([m1, m2, noClient], Lookup).Count);
    }

    [Fact]
    public void Correlation_is_deterministic_regardless_of_input_order()
    {
        var items = Enumerable.Range(0, 6)
            .Select(i => Item(TestEvents.Make(Source.Datto, Kind.Alert, "[Datto] Device offline: SRV-C101", 90, device: "SRV-C101", at: TestEvents.T0.AddMinutes(i * 200), id: $"e{i}")))
            .ToList();
        var forward = new Correlator().Correlate(items, Lookup).Select(t => t.ThreadId);
        var backward = new Correlator().Correlate(Enumerable.Reverse(items), Lookup).Select(t => t.ThreadId);
        Assert.Equal(forward, backward);
    }

    [Fact]
    public void Window_must_be_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Correlator(TimeSpan.Zero));
    }
}

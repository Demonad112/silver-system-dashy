using Board.Core.Events;
using Board.Rules.Loading;
using Board.Rules.Model;
using Board.Rules.Scoring;

namespace Board.Rules.Tests;

public class RuleEngineTests
{
    private static readonly RuleEngine Engine = new(RuleSetLoader.LoadDirectory(RepoPaths.DefaultRules));

    public static TheoryData<Source, Kind, string, int, Level, string> Cases => new()
    {
        { Source.Datto, Kind.Alert, "[Datto] Device offline: SRV-ALD01", 90, Level.Red, "datto.priority-critical,datto.server-offline" },
        { Source.Datto, Kind.Alert, "[Datto] Device offline: PC-ALD02", 40, Level.Info, "datto.priority-moderate" },
        { Source.Datto, Kind.Alert, "[Datto] Warning: Disk C: 85% full on PC-ALD01", 40, Level.Amber, "datto.priority-moderate,datto.disk-warning" },
        { Source.Datto, Kind.Alert, "[Datto] Backup job failed on SRV-ALD01", 70, Level.Amber, "datto.priority-high,datto.backup-failed" },
        { Source.Datto, Kind.Alert, "[Datto] Resolved: Device offline on PC-ALD01", 0, Level.Noise, "datto.resolved" },
        { Source.Datto, Kind.Alert, "[Datto] Monitor: High CPU on PC-ALD01 (resolved in 5 min)", 20, Level.Noise, "datto.priority-low,datto.self-clearing" },
        { Source.ConnectWise, Kind.Ticket, "Ticket #10001 [P1] Email down for the whole office", 90, Level.Red, "cw.priority-p1" },
        { Source.ConnectWise, Kind.Ticket, "Ticket #10002 [P2] Printer offline in front office", 70, Level.Amber, "cw.priority-p2" },
        { Source.ConnectWise, Kind.Ticket, "Ticket #10003 closed: Scanner reinstalled", 0, Level.Noise, "cw.closed" },
        { Source.ConnectWise, Kind.Ticket, "Ticket #10004 updated: client replied", 40, Level.Amber, "cw.priority-p3,cw.client-replied" },
        { Source.Mail, Kind.Message, "URGENT: cannot log in to anything", 0, Level.Red, "mail.urgent-wording,mail.outage" },
        { Source.Mail, Kind.Message, "Ransomware message on a screen", 0, Level.Red, "mail.security" },
        { Source.Mail, Kind.Message, "Newsletter: monthly digest", 0, Level.Noise, "mail.bulk" },
        { Source.Mail, Kind.Message, "URGENT: last chance to save 40% on licenses", 0, Level.Noise, "mail.bulk,mail.urgent-wording" },
        { Source.Mail, Kind.Message, "Request: add new user for Monday start", 0, Level.Amber, "mail.request" },
        { Source.Mail, Kind.Message, "Thanks!", 0, Level.Info, "mail.chatter" },
        { Source.Mail, Kind.Message, "Lunch order", 0, Level.Noise, string.Empty },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Classifies_with_expected_level_and_rules(Source source, Kind kind, string subject, int hint, Level expected, string rules)
    {
        var ev = TestEvents.Make(source, kind, subject, hint);
        var result = Engine.Classify(ev, TestEvents.Context(), TestEvents.T0);
        Assert.Equal(expected, result.Level);
        var ids = result.Explanation.Hits.Select(h => h.RuleId);
        Assert.Equal(rules.Length == 0 ? [] : rules.Split(','), ids);
    }

    [Fact]
    public void Explanation_summary_is_human_readable_snapshot()
    {
        var ev = TestEvents.Make(Source.Datto, Kind.Alert, "[Datto] Device offline: SRV-ALD01", 90);
        var result = Engine.Classify(ev, TestEvents.Context(vip: true), TestEvents.T0);
        Assert.Equal(
            "Datto priority Critical (+60); Server or infrastructure device offline (+50); VIP client (+10)",
            result.Explanation.Summary);
        Assert.Equal(100, result.Score);
    }

    [Fact]
    public void No_match_explains_itself()
    {
        var result = Engine.Classify(TestEvents.Make(Source.Mail, Kind.Message, "Lunch order"), null, TestEvents.T0);
        Assert.Equal("No rule matched", result.Explanation.Summary);
    }

    [Fact]
    public void Vip_sender_lifts_a_chatty_mail_to_amber()
    {
        var ev = TestEvents.Make(Source.Mail, Kind.Message, "Quick question", sender: "s-c1-owner");
        var ctx = TestEvents.Context(vipSenders: ["s-c1-owner"]);
        Assert.Equal(Level.Amber, Engine.Classify(ev, ctx, TestEvents.T0).Level);
        Assert.Equal(Level.Info, Engine.Classify(ev, TestEvents.Context(), TestEvents.T0).Level);
    }

    [Fact]
    public void Client_keyword_and_device_names_use_client_context()
    {
        var kw = TestEvents.Make(Source.Mail, Kind.Message, "Problem with payroll this morning");
        Assert.Equal(Level.Amber, Engine.Classify(kw, TestEvents.Context(keywords: ["payroll"]), TestEvents.T0).Level);
        Assert.Equal(Level.Info, Engine.Classify(kw, TestEvents.Context(), TestEvents.T0).Level);

        var dev = TestEvents.Make(Source.Mail, Kind.Message, "SRV-X01 is down");
        Assert.Equal(Level.Red, Engine.Classify(dev, TestEvents.Context(devices: ["SRV-X01"]), TestEvents.T0).Level);
        Assert.Equal(Level.Amber, Engine.Classify(dev, TestEvents.Context(), TestEvents.T0).Level);
    }

    [Fact]
    public void Aging_raises_a_waiting_item_but_never_creates_urgency_from_nothing()
    {
        var p2 = TestEvents.Make(Source.ConnectWise, Kind.Ticket, "Ticket #1 [P2] Drive unavailable", 70);
        Assert.Equal(Level.Amber, Engine.Classify(p2, TestEvents.Context(), TestEvents.T0).Level);
        Assert.Equal(Level.Red, Engine.Classify(p2, TestEvents.Context(), TestEvents.T0.AddHours(30)).Level);

        var nothing = TestEvents.Make(Source.Mail, Kind.Message, "Lunch order");
        Assert.Equal(Level.Noise, Engine.Classify(nothing, TestEvents.Context(), TestEvents.T0.AddHours(90)).Level);
    }

    [Fact]
    public void Score_is_clamped_and_every_red_has_a_rule_id_and_reason()
    {
        var ev = TestEvents.Make(Source.Mail, Kind.Message, "URGENT: hacked, everything is down, ransomware");
        var result = Engine.Classify(ev, TestEvents.Context(), TestEvents.T0);
        Assert.Equal(Level.Red, result.Level);
        Assert.Equal(100, result.Score);
        Assert.All(result.Explanation.Hits, h =>
        {
            Assert.False(string.IsNullOrWhiteSpace(h.RuleId));
            Assert.False(string.IsNullOrWhiteSpace(h.Reason));
        });
        Assert.Contains(result.Explanation.Hits, h => h.Points > 0);
        Assert.Equal(Engine.RuleSet.RuleHash, result.RuleHash);
    }

    [Fact]
    public void Observer_sees_every_classification()
    {
        var seen = new List<string>();
        var engine = new RuleEngine(Engine.RuleSet, new Recorder(seen));
        var ev = TestEvents.Make(Source.Mail, Kind.Message, "Thanks!");
        _ = engine.Classify(ev, null, TestEvents.T0);
        Assert.Equal([ev.Id], seen);
    }

    private sealed class Recorder(List<string> seen) : IClassificationObserver
    {
        public void OnClassified(Event ev, Classification classification) => seen.Add(ev.Id);
    }
}

using Board.Web.Model;

namespace Board.Web.Tests;

public class StateTests
{
    [Theory]
    [InlineData(4, "Waiting on ISP", true)]
    [InlineData(1, "abc", true)]
    [InlineData(4, "ab", false)]
    [InlineData(4, "   ", false)]
    [InlineData(4, null, false)]
    [InlineData(5, "Waiting on ISP", false)]
    [InlineData(0, "Waiting on ISP", false)]
    public void Snooze_requires_allowed_hours_and_reason(int hours, string? reason, bool ok)
    {
        if (ok)
        {
            var s = SnoozeStore.Create("ald", hours, reason, TestData.AsOf);
            Assert.Equal(TestData.AsOf.AddHours(hours), s.Until);
            Assert.Equal(reason!.Trim(), s.Reason);
        }
        else
        {
            Assert.Throws<BoardInputException>(() => SnoozeStore.Create("ald", hours, reason, TestData.AsOf));
        }
    }

    [Fact]
    public void Snooze_reason_is_capped()
    {
        Assert.Throws<BoardInputException>(() => SnoozeStore.Create("ald", 1, new string('x', SnoozeStore.MaxReasonLength + 1), TestData.AsOf));
    }

    [Fact]
    public void Active_snoozes_exclude_expired_and_cleared()
    {
        var store = new SnoozeStore();
        store.Set(SnoozeStore.Create("ald", 1, "short one", TestData.AsOf));
        store.Set(SnoozeStore.Create("bir", 24, "long one", TestData.AsOf));

        Assert.Equal(["bir"], store.Active(TestData.AsOf.AddHours(2)).Keys);
        Assert.True(store.Clear("bir"));
        Assert.Empty(store.Active(TestData.AsOf.AddHours(2)));
    }

    [Theory]
    [InlineData("Called owner, will reboot tonight", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void Note_text_is_validated(string text, bool ok)
    {
        if (ok)
        {
            Assert.Equal(text, NoteStore.Create("ald", text, TestData.AsOf).Text);
        }
        else
        {
            Assert.Throws<BoardInputException>(() => NoteStore.Create("ald", text, TestData.AsOf));
        }
    }

    [Fact]
    public void Notes_are_newest_first_per_client()
    {
        var store = new NoteStore();
        store.Add(NoteStore.Create("ald", "first", TestData.AsOf));
        store.Add(NoteStore.Create("ald", "second", TestData.AsOf.AddMinutes(5)));
        store.Add(NoteStore.Create("bir", "other", TestData.AsOf));

        Assert.Equal(["second", "first"], store.For("ald").Select(n => n.Text));
        Assert.Empty(store.For("zzz"));
        Assert.Throws<BoardInputException>(() => NoteStore.Create("ald", new string('x', NoteStore.MaxLength + 1), TestData.AsOf));
    }

    [Fact]
    public void Lock_state_toggles()
    {
        var l = new LockState();
        Assert.False(l.IsLocked);
        l.Lock();
        Assert.True(l.IsLocked);
        l.Unlock();
        Assert.False(l.IsLocked);
    }
}

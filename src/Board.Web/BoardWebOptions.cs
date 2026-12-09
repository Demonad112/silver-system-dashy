using Board.Web.Model;

namespace Board.Web;

/// <summary>Display options for the board UI.</summary>
public sealed class BoardWebOptions
{
    /// <summary>How far back "needs me today" looks.</summary>
    public TimeSpan Window { get; set; } = Ranker.DefaultWindow;

    /// <summary>Time zone used to display times. Defaults to the machine's local zone.</summary>
    public TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.Local;

    /// <summary>Most rows shown in the unified timeline.</summary>
    public int TimelineLimit { get; set; } = 500;

    /// <summary>How far back the client vault timeline reaches.</summary>
    public TimeSpan VaultWindow { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Where the lock page posts to unlock. B04's host uses <c>/_board/unlock</c>.</summary>
    public string UnlockPath { get; set; } = "/unlock";

    /// <summary>Most rows shown on a client vault page.</summary>
    public int VaultLimit { get; set; } = 300;

    /// <summary>How far back the "Unmatched mail" count and list reach (same window as the live board, B06d).</summary>
    public TimeSpan UnmatchedWindow { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Most rows shown on the unmatched-mail list.</summary>
    public int UnmatchedLimit { get; set; } = 200;

    /// <summary>How far back the calls page reaches (B07).</summary>
    public TimeSpan CallsWindow { get; set; } = TimeSpan.FromDays(14);

    /// <summary>Most rows shown on the calls page.</summary>
    public int CallsLimit { get; set; } = 200;
}

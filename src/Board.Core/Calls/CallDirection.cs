namespace Board.Core.Calls;

/// <summary>
/// What happened on a call. Values follow the SMS Backup &amp; Restore <c>type</c> codes (1-7, B07); anything else is
/// <see cref="Other"/>.
/// </summary>
public enum CallDirection
{
    Other = 0,
    Incoming = 1,
    Outgoing = 2,
    Missed = 3,
    Voicemail = 4,
    Rejected = 5,
    Blocked = 6,
}

/// <summary>Where a stored call came from.</summary>
public enum CallOrigin
{
    /// <summary>Imported from a phone call-log export (SMS Backup &amp; Restore XML).</summary>
    Xml = 0,

    /// <summary>Logged by hand with the quick-log form.</summary>
    Manual = 1,
}

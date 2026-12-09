using Board.Core.Events;

namespace Board.Collectors.Mail;

/// <summary>Turns message metadata into a content-free <see cref="Event"/>. Both Graph and .eml modes go through here.</summary>
public sealed class MailEventFactory
{
    /// <summary>Pointer scheme: the RFC 5322 Message-ID, identical in Graph and .eml modes.</summary>
    public const string PointerScheme = "mail-msgid";

    /// <summary>Subjects longer than this are cut (the store encrypts the subject; it is a title, not content).</summary>
    public const int MaxSubjectLength = 300;

    private readonly SenderMatcher _matcher;
    private readonly SenderHasher _hasher;

    public MailEventFactory(SenderMatcher matcher, SenderHasher hasher)
    {
        _matcher = matcher;
        _hasher = hasher;
    }

    public Event Create(MailMessageMeta meta) => CreateWithMatch(meta).Event;

    /// <summary>Builds the event and reports how the sender matched (for run statistics).</summary>
    public (Event Event, MatchKind Match) CreateWithMatch(MailMessageMeta meta)
    {
        ArgumentNullException.ThrowIfNull(meta);
        var pointer = new Pointer(PointerScheme, meta.InternetMessageId);
        var match = _matcher.Match(meta.FromAddress);
        var subject = meta.Subject.ReplaceLineEndings(" ").Trim();
        if (subject.Length > MaxSubjectLength)
        {
            subject = subject[..MaxSubjectLength];
        }

        var ev = new Event(
            pointer.EventId(Source.Mail),
            meta.ReceivedAt.ToUniversalTime(),
            Source.Mail,
            Kind.Message,
            match.ClientId,
            null,
            subject,
            pointer,
            _hasher.Hash(meta.FromAddress),
            0);
        return (ev, match.Kind);
    }
}

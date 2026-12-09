namespace Board.Collectors.Mail;

/// <summary>
/// The only facts the mail collector reads from a message. There is deliberately no body, preview or attachment member:
/// Graph is asked for these fields alone (<c>$select</c>) and <c>.eml</c> files are read up to the end of the header block.
/// </summary>
/// <param name="InternetMessageId">RFC 5322 Message-ID in angle brackets; the pointer id in both modes.</param>
/// <param name="FromAddress">Lower-case sender address, or null when it could not be parsed.</param>
/// <param name="Subject">Decoded subject ("" when missing).</param>
/// <param name="ReceivedAt">When the collector mailbox received the message.</param>
public sealed record MailMessageMeta(string InternetMessageId, string? FromAddress, string Subject, DateTimeOffset ReceivedAt);

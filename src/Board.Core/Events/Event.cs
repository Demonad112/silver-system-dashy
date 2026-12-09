namespace Board.Core.Events;

/// <summary>
/// A normalised, content-free signal. HARD RULE: no body or attachment members exist on this type;
/// a reflection test enforces it. Subject is the only free text and is stored encrypted.
/// </summary>
/// <param name="Id">Stable id, unique per (Source, Pointer); idempotent re-ingest keeps one row.</param>
/// <param name="At">When the event happened at the source.</param>
/// <param name="Source">Originating system.</param>
/// <param name="Kind">Event kind.</param>
/// <param name="ClientId">Client key from config, null when unmatched.</param>
/// <param name="DeviceKey">Optional device key used for correlation.</param>
/// <param name="Subject">Short subject/title text; stored as ciphertext.</param>
/// <param name="Pointer">Back-reference to the source item.</param>
/// <param name="SenderHash">Optional salted hash of sender/caller (D9); never a raw address or number.</param>
/// <param name="UrgencyHint">Collector-supplied hint 0..100, 0 when none.</param>
public sealed record Event(
    string Id,
    DateTimeOffset At,
    Source Source,
    Kind Kind,
    string? ClientId,
    string? DeviceKey,
    string Subject,
    Pointer Pointer,
    string? SenderHash = null,
    int UrgencyHint = 0);

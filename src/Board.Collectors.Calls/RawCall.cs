using Board.Core.Calls;

namespace Board.Collectors.Calls;

/// <summary>One call as read from an export, before hashing. The raw number lives in memory only.</summary>
public sealed record RawCall(string? Number, DateTimeOffset At, int DurationSeconds, CallDirection Direction);

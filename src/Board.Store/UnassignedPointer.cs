using Board.Core.Events;

namespace Board.Store;

/// <summary>An event with no matched client: id, time and pointer only, never the subject (B06d).</summary>
public sealed record UnassignedPointer(string EventId, DateTimeOffset At, Pointer Pointer);

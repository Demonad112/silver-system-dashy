using Board.Core.Events;
using Board.Rules.Model;

namespace Board.Rules.Replay;

/// <summary>One labeled synthetic event. <c>AgeHours</c> is how old the item is when evaluated.</summary>
public sealed record CorpusEvent(
    DateTimeOffset At,
    Source Source,
    Kind Kind,
    string? Client,
    string? Device,
    string Subject,
    string Scheme,
    string Ref,
    int Hint,
    string? Sender,
    double AgeHours,
    Level Label)
{
    public Event ToEvent()
    {
        var pointer = new Pointer(Scheme, Ref);
        return new Event(pointer.EventId(Source), At, Source, Kind, Client, Device, Subject, pointer, Sender, Hint);
    }
}

/// <summary>Synthetic client facts used by replay (the corpus never touches real client config).</summary>
public sealed record CorpusClient(
    string Id,
    string Name,
    bool Vip,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> VipSenders,
    IReadOnlyList<string> Devices)
{
    public ClientContext ToContext() => new(
        Id,
        Vip,
        Keywords,
        new HashSet<string>(VipSenders, StringComparer.Ordinal),
        Devices);
}

/// <summary>Generator provenance, written beside the corpus.</summary>
public sealed record CorpusManifest(string Generator, int Version, long Seed, int Days, int EventCount, string Start);

public sealed record Corpus(
    CorpusManifest Manifest,
    IReadOnlyList<CorpusClient> Clients,
    IReadOnlyList<CorpusEvent> Events);

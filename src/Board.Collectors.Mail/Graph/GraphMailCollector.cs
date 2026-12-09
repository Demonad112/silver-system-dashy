using Board.Core.Events;
using Board.Platform.Collectors;

namespace Board.Collectors.Mail.Graph;

/// <summary>
/// Collector for the Graph collector mailbox (D2): delta query on one folder, pointer events only.
/// First run reads <see cref="MailSettings.InitialWindow"/> back; later runs follow the committed delta cursor.
/// </summary>
public sealed class GraphMailCollector : ICollector
{
    public const string CollectorName = "mail-graph";

    private readonly GraphMailReader _reader;
    private readonly DeltaCursor _cursor;
    private readonly MailEventFactory _factory;
    private readonly TimeSpan _initialWindow;

    public GraphMailCollector(GraphMailReader reader, DeltaCursor cursor, MailEventFactory factory, TimeSpan initialWindow)
    {
        _reader = reader;
        _cursor = cursor;
        _factory = factory;
        _initialWindow = initialWindow;
    }

    public string Name => CollectorName;

    public bool RequiresApi => false;

    public MailRunStats LastRun { get; private set; } = MailRunStats.Empty;

    public async Task<IReadOnlyList<Event>> CollectAsync(CollectorContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var current = await _cursor.CurrentAsync(ct).ConfigureAwait(false);
        DeltaRound round;
        try
        {
            round = await _reader.ReadAsync(current is null ? _reader.InitialUri(context.Now - _initialWindow) : new Uri(current), ct).ConfigureAwait(false);
        }
        catch (GraphSyncResetException) when (current is not null)
        {
            await _cursor.ResetAsync(ct).ConfigureAwait(false);
            round = await _reader.ReadAsync(_reader.InitialUri(context.Now - _initialWindow), ct).ConfigureAwait(false);
        }

        var (events, stats) = MailRunStats.Build(_factory, round.Messages, round.Skipped);
        await _cursor.StageAsync(round.Cursor, events.Count > 0 ? events[^1].Id : null, ct).ConfigureAwait(false);
        LastRun = stats;
        return events;
    }

    /// <summary>Dry run: reads the initial window without reading or moving the cursor.</summary>
    public async Task<(IReadOnlyList<Event> Events, MailRunStats Stats)> PreviewAsync(DateTimeOffset now, CancellationToken ct)
    {
        var round = await _reader.ReadAsync(_reader.InitialUri(now - _initialWindow), ct).ConfigureAwait(false);
        return MailRunStats.Build(_factory, round.Messages, round.Skipped);
    }
}

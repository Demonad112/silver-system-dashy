using Board.Core.Events;
using Board.Platform.Collectors;

namespace Board.Collectors.Mail.Eml;

/// <summary>
/// D2 fallback: reads <c>*.eml</c> files dropped into a watch folder (top level only), headers only, and produces the
/// same events Graph mode would for the same messages. Files are left in place: the folder is the source system, the
/// board never copies bodies out of it. Unparseable files are counted and skipped, not fatal.
/// </summary>
public sealed class EmlFolderCollector : ICollector
{
    public const string CollectorName = "mail-eml";

    private readonly string _folder;
    private readonly MailEventFactory _factory;
    private readonly TimeSpan _window;
    private readonly EmlIndex _index;
    private readonly Func<string, CancellationToken, Task<bool>> _isPersisted;
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private (List<string> Keys, string LastEventId)? _pending;

    public EmlFolderCollector(string folder, MailEventFactory factory, TimeSpan window, EmlIndex index, Func<string, CancellationToken, Task<bool>> isPersisted)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _folder = folder;
        _factory = factory;
        _window = window;
        _index = index;
        _isPersisted = isPersisted;
    }

    public string Name => CollectorName;

    public bool RequiresApi => false;

    public MailRunStats LastRun { get; private set; } = MailRunStats.Empty;

    public async Task<IReadOnlyList<Event>> CollectAsync(CollectorContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_pending is { } p)
        {
            _pending = null;
            if (await _isPersisted(p.LastEventId, ct).ConfigureAwait(false))
            {
                _seen.UnionWith(p.Keys);
            }
        }

        var (events, stats, keys) = Scan(context.Now, _seen, ct);
        if (events.Count > 0)
        {
            _pending = (keys, events[^1].Id);
        }
        else
        {
            _seen.UnionWith(keys);
        }

        LastRun = stats;
        return events;
    }

    /// <summary>Dry run: parses every file in the window, ignoring what earlier runs saw.</summary>
    public (IReadOnlyList<Event> Events, MailRunStats Stats) Preview(DateTimeOffset now, CancellationToken ct)
    {
        var (events, stats, _) = Scan(now, new HashSet<string>(StringComparer.Ordinal), ct);
        return (events, stats);
    }

    private (IReadOnlyList<Event> Events, MailRunStats Stats, List<string> Keys) Scan(DateTimeOffset now, HashSet<string> seen, CancellationToken ct)
    {
        if (!Directory.Exists(_folder))
        {
            throw new DirectoryNotFoundException("The .eml watch folder does not exist (see mail.yaml eml.folder).");
        }

        var since = now - _window;
        var messages = new List<MailMessageMeta>();
        var keys = new List<string>();
        var skipped = 0;
        foreach (var path in Directory.EnumerateFiles(_folder, "*.eml", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var info = new FileInfo(path);
            var key = $"{info.Name}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            if (seen.Contains(key))
            {
                continue;
            }

            MailMessageMeta meta;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
                meta = EmlHeaderReader.Read(stream);
            }
            catch (InvalidDataException)
            {
                skipped++;
                keys.Add(key);
                continue;
            }
            catch (IOException)
            {
                skipped++; // probably still being written: retry next run
                continue;
            }

            _index.Record(meta.InternetMessageId, path);
            keys.Add(key);
            if (meta.ReceivedAt >= since)
            {
                messages.Add(meta);
            }
        }

        var (events, stats) = MailRunStats.Build(_factory, messages, skipped);
        return (events, stats, keys);
    }
}

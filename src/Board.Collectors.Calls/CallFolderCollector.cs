using Board.Core.Events;
using Board.Platform.Collectors;
using Board.Store;

namespace Board.Collectors.Calls;

/// <summary>Counts for one import run (no numbers, names or times).</summary>
public sealed record CallRunStats(int Files, int Calls, int Matched, int SkippedFiles, int SkippedElements)
{
    public static CallRunStats Empty { get; } = new(0, 0, 0, 0, 0);
}

/// <summary>
/// Watches a folder for SMS Backup &amp; Restore call-log XML (top level, <c>*.xml</c>) and imports calls from the last
/// <c>window_days</c>. Files are left in place (the folder is the phone's, D107 rule). Each backup repeats the whole
/// log, so overlapping files are expected: event ids are deterministic and call rows are insert-or-ignore, so a
/// re-import adds nothing (D133). A file is marked seen only once the events it produced are in the store (D106 rule).
/// </summary>
public sealed class CallFolderCollector : ICollector
{
    public const string CollectorName = "calls-xml";

    private readonly string _folder;
    private readonly CallEventFactory _factory;
    private readonly TimeSpan _window;
    private readonly Func<IReadOnlyList<StoredCall>, CancellationToken, Task> _recordCalls;
    private readonly Func<string, CancellationToken, Task<bool>> _isPersisted;
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private (List<string> Keys, string LastEventId)? _pending;

    public CallFolderCollector(
        string folder,
        CallEventFactory factory,
        TimeSpan window,
        Func<IReadOnlyList<StoredCall>, CancellationToken, Task> recordCalls,
        Func<string, CancellationToken, Task<bool>> isPersisted)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _folder = folder;
        _factory = factory;
        _window = window;
        _recordCalls = recordCalls;
        _isPersisted = isPersisted;
    }

    public string Name => CollectorName;

    public bool RequiresApi => false;

    public CallRunStats LastRun { get; private set; } = CallRunStats.Empty;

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

        var (events, calls, stats, keys) = Scan(context.Now, _seen, ct);

        // Call rows first: they are insert-or-ignore and keyed by event id, so a failed event persist leaves nothing
        // the next run cannot repeat.
        await _recordCalls(calls, ct).ConfigureAwait(false);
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

    /// <summary>Dry run: reads every file in the window, ignoring what earlier runs saw. Nothing is stored.</summary>
    public (IReadOnlyList<Event> Events, CallRunStats Stats) Preview(DateTimeOffset now, CancellationToken ct)
    {
        var (events, _, stats, _) = Scan(now, new HashSet<string>(StringComparer.Ordinal), ct);
        return (events, stats);
    }

    private (List<Event> Events, List<StoredCall> Calls, CallRunStats Stats, List<string> Keys) Scan(DateTimeOffset now, HashSet<string> seen, CancellationToken ct)
    {
        if (!Directory.Exists(_folder))
        {
            throw new DirectoryNotFoundException("The call-log watch folder does not exist (see calls.yaml folder).");
        }

        var since = now - _window;
        var byId = new Dictionary<string, (Event Event, StoredCall Call)>(StringComparer.Ordinal);
        var keys = new List<string>();
        int files = 0, skippedFiles = 0, skippedElements = 0;
        foreach (var path in Directory.EnumerateFiles(_folder, "*.xml", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var info = new FileInfo(path);
            var key = $"{info.Name}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            if (seen.Contains(key))
            {
                continue;
            }

            CallLogRead read;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
                read = SmsBackupXmlReader.Read(stream);
            }
            catch (InvalidDataException)
            {
                skippedFiles++;
                keys.Add(key); // a rewrite changes size or time and is read again
                continue;
            }
            catch (IOException)
            {
                skippedFiles++; // probably still being written (sync in progress): retry next run
                continue;
            }

            files++;
            keys.Add(key);
            skippedElements += read.SkippedElements;
            foreach (var raw in read.Calls.Where(c => c.At >= since && c.At <= now.AddDays(1)))
            {
                var made = _factory.FromImport(raw);
                byId.TryAdd(made.Event.Id, made);
            }
        }

        var ordered = byId.Values.OrderBy(x => x.Event.At).ThenBy(x => x.Event.Id, StringComparer.Ordinal).ToList();
        var stats = new CallRunStats(files, ordered.Count, ordered.Count(x => x.Event.ClientId is not null), skippedFiles, skippedElements);
        return (ordered.Select(x => x.Event).ToList(), ordered.Select(x => x.Call).ToList(), stats, keys);
    }
}

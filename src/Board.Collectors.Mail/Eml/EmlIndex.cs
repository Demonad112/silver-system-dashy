using System.Collections.Concurrent;

namespace Board.Collectors.Mail.Eml;

/// <summary>Message-ID to file path for the watch folder, so the body fetcher can find a message on demand.</summary>
public sealed class EmlIndex
{
    private readonly ConcurrentDictionary<string, string> _paths = new(StringComparer.Ordinal);

    public void Record(string messageId, string path) => _paths[messageId] = path;

    public string? Find(string messageId) => _paths.TryGetValue(messageId, out var p) ? p : null;
}

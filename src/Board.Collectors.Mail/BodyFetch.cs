using System.Text;
using System.Text.Json;
using Board.Audit;
using Board.Collectors.Mail.Eml;
using Board.Collectors.Mail.Graph;
using Board.Core.Events;

namespace Board.Collectors.Mail;

/// <summary>
/// On-demand message body for the UI. Returns an in-memory stream that the caller disposes; nothing is written to
/// disk, the store or the audit log. Null when the message cannot be found.
/// </summary>
public interface IBodyFetcher
{
    public Task<Stream?> OpenAsync(Pointer pointer, CancellationToken ct);
}

/// <summary>Audits every body view before fetching (fail closed): action <c>view</c>, subject <c>mail.body</c>, the event id only.</summary>
public sealed class AuditedBodyFetcher : IBodyFetcher
{
    private readonly IBodyFetcher _inner;
    private readonly IAuditLog _audit;

    public AuditedBodyFetcher(IBodyFetcher inner, IAuditLog audit)
    {
        _inner = inner;
        _audit = audit;
    }

    public async Task<Stream?> OpenAsync(Pointer pointer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pointer);
        if (pointer.Scheme != MailEventFactory.PointerScheme)
        {
            throw new ArgumentException($"Not a mail pointer (scheme {pointer.Scheme}).", nameof(pointer));
        }

        await _audit.AppendAsync(new AuditRecord("view", "mail.body", $"event={pointer.EventId(Source.Mail)}"), ct).ConfigureAwait(false);
        return await _inner.OpenAsync(pointer, ct).ConfigureAwait(false);
    }
}

/// <summary>Graph mode: looks the message up by Message-ID and asks for the plain-text body only (interactive retry policy).</summary>
public sealed class GraphBodyFetcher : IBodyFetcher
{
    private readonly GraphTransport _transport;
    private readonly GraphSettings _settings;

    public GraphBodyFetcher(GraphTransport transport, GraphSettings settings)
    {
        _transport = transport;
        _settings = settings;
    }

    public async Task<Stream?> OpenAsync(Pointer pointer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pointer);
        var filter = $"internetMessageId eq '{pointer.Id.Replace("'", "''", StringComparison.Ordinal)}'";
        var uri = new Uri(
            $"{GraphTransport.GraphRoot}v1.0/users/{Uri.EscapeDataString(_settings.Mailbox)}/messages" +
            $"?$filter={Uri.EscapeDataString(filter)}&$select=body&$top=1");
        // The owner is waiting on this: fail fast on throttling instead of sharing the collector's retry budget.
        using var doc = await _transport.GetJsonAsync(uri, ["outlook.body-content-type=\"text\""], GraphRetryOptions.Interactive, ct).ConfigureAwait(false);
        if (doc.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (item.TryGetProperty("body", out var body) && body.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                {
                    return new MemoryStream(Encoding.UTF8.GetBytes(content.GetString() ?? string.Empty), writable: false);
                }
            }
        }

        return null;
    }
}

/// <summary>.eml mode: reads the part after the header block from the watch folder (raw MIME, capped at 10 MB).</summary>
public sealed class EmlBodyFetcher : IBodyFetcher
{
    public const int MaxBodyBytes = 10 * 1024 * 1024;

    private readonly string _folder;
    private readonly EmlIndex _index;

    public EmlBodyFetcher(string folder, EmlIndex index)
    {
        _folder = folder;
        _index = index;
    }

    public async Task<Stream?> OpenAsync(Pointer pointer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pointer);
        var path = _index.Find(pointer.Id) ?? Rescan(pointer.Id);
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
        await using (file.ConfigureAwait(false))
        {
            var meta = EmlHeaderReader.ToMeta(EmlHeaderReader.ReadHeaderBlock(file));
            if (meta.InternetMessageId != pointer.Id)
            {
                return null;
            }

            var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await file.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxBodyBytes)
                {
                    throw new InvalidDataException("Message body exceeds the 10 MB view limit.");
                }

                buffer.Write(chunk, 0, read);
            }

            return new MemoryStream(buffer.ToArray(), writable: false);
        }
    }

    private string? Rescan(string messageId)
    {
        if (!Directory.Exists(_folder))
        {
            return null;
        }

        foreach (var path in Directory.EnumerateFiles(_folder, "*.eml", SearchOption.TopDirectoryOnly))
        {
            try
            {
                using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
                var id = EmlHeaderReader.Read(s).InternetMessageId;
                _index.Record(id, path);
                if (id == messageId)
                {
                    return path;
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                // unreadable files are skipped, the collector reports them
            }
        }

        return null;
    }
}

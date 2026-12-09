using System.Globalization;
using System.Text.Json;

namespace Board.Collectors.Mail.Graph;

/// <summary>One delta round: the messages seen and the cursor (deltaLink, or nextLink when the page cap stopped early).</summary>
public sealed record DeltaRound(IReadOnlyList<MailMessageMeta> Messages, string Cursor, int Skipped, int Pages);

/// <summary>
/// Reads one mail folder with Graph delta queries. Only <see cref="SelectFields"/> are requested: no body, no preview,
/// no attachments. Anything else in the response (a misbehaving proxy, a future API) is ignored, never copied.
/// </summary>
public sealed class GraphMailReader
{
    public const string SelectFields = "id,internetMessageId,subject,from,receivedDateTime";
    public const string PageSizePreference = "odata.maxpagesize=50";

    private readonly GraphTransport _transport;
    private readonly GraphSettings _settings;

    public GraphMailReader(GraphTransport transport, GraphSettings settings, int maxPages = 200)
    {
        _transport = transport;
        _settings = settings;
        MaxPages = maxPages;
    }

    public int MaxPages { get; }

    /// <summary>The first delta URL: messages received since <paramref name="since"/> in the configured folder.</summary>
    public Uri InitialUri(DateTimeOffset since) => new(
        $"{GraphTransport.GraphRoot}v1.0/users/{Uri.EscapeDataString(_settings.Mailbox)}/mailFolders/{Uri.EscapeDataString(_settings.Folder)}/messages/delta" +
        $"?$select={SelectFields}&$filter={Uri.EscapeDataString($"receivedDateTime ge {GraphTransport.FormatIso(since)}")}");

    /// <summary>Follows nextLinks from <paramref name="start"/> until a deltaLink (or the page cap).</summary>
    public async Task<DeltaRound> ReadAsync(Uri start, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(start);
        var messages = new List<MailMessageMeta>();
        var skipped = 0;
        var uri = start;
        for (var page = 1; ; page++)
        {
            using var doc = await _transport.GetJsonAsync(uri, [PageSizePreference], ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Delta response is not a JSON object.");
            }

            if (root.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    if (TryParse(item) is { } meta)
                    {
                        messages.Add(meta);
                    }
                    else
                    {
                        skipped++;
                    }
                }
            }

            var next = Link(root, "@odata.nextLink");
            var delta = Link(root, "@odata.deltaLink");
            if (delta is not null)
            {
                return new DeltaRound(messages, delta, skipped, page);
            }

            if (next is null)
            {
                throw new InvalidDataException("Delta response had neither nextLink nor deltaLink.");
            }

            if (page >= MaxPages)
            {
                return new DeltaRound(messages, next, skipped, page);
            }

            uri = new Uri(next);
        }
    }

    /// <summary>Parses one message item; null for removed items or items missing the fields a pointer needs.</summary>
    internal static MailMessageMeta? TryParse(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || item.TryGetProperty("@removed", out _))
        {
            return null;
        }

        var messageId = Eml.EmlHeaderReader.NormalizeMessageId(Str(item, "internetMessageId"));
        var receivedRaw = Str(item, "receivedDateTime");
        if (messageId is null || receivedRaw is null ||
            !DateTimeOffset.TryParse(receivedRaw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var received))
        {
            return null;
        }

        string? address = null;
        if (item.TryGetProperty("from", out var from) && from.ValueKind == JsonValueKind.Object &&
            from.TryGetProperty("emailAddress", out var ea) && ea.ValueKind == JsonValueKind.Object)
        {
            address = Eml.EmlHeaderReader.ParseAddress(Str(ea, "address"));
        }

        return new MailMessageMeta(messageId, address, Str(item, "subject") ?? string.Empty, received.ToUniversalTime());
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? Link(JsonElement root, string name)
    {
        var link = Str(root, name);
        if (link is null)
        {
            return null;
        }

        if (!link.StartsWith(GraphTransport.GraphRoot, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"{name} points outside https://graph.microsoft.com/.");
        }

        return link;
    }
}

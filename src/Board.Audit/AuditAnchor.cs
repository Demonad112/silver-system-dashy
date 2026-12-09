using System.Text.Json;
using System.Text.Json.Serialization;

namespace Board.Audit;

/// <summary>Exported chain head, kept outside the machine (USB, cloud drive) to detect rollback.</summary>
public sealed record AuditAnchor(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("count")] long Count,
    [property: JsonPropertyName("hash")] string Hash,
    [property: JsonPropertyName("timestamp")] DateTimeOffset Timestamp)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static AuditAnchor Parse(string json)
    {
        var anchor = JsonSerializer.Deserialize<AuditAnchor>(json, Options)
            ?? throw new FormatException("Anchor file is empty.");
        if (anchor.Version != 1 || anchor.Count < 0 || string.IsNullOrEmpty(anchor.Hash))
        {
            throw new FormatException("Anchor file is not a valid version 1 anchor.");
        }

        return anchor;
    }
}

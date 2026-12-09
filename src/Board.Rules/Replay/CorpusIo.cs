using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Board.Rules.Replay;

/// <summary>Reads and writes the corpus directory: manifest.json, clients.json, events.jsonl (LF, compact).</summary>
public static class CorpusIo
{
    public const string EventsFile = "events.jsonl";
    public const string ClientsFile = "clients.json";
    public const string ManifestFile = "manifest.json";

    private static readonly JsonSerializerOptions Compact = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly JsonSerializerOptions Pretty = new(Compact) { WriteIndented = true };

    public static void Write(string directory, Corpus corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);
        Directory.CreateDirectory(directory);
        var utf8 = new UTF8Encoding(false);
        File.WriteAllText(Path.Combine(directory, ManifestFile), Lf(JsonSerializer.Serialize(corpus.Manifest, Pretty)) + "\n", utf8);
        File.WriteAllText(Path.Combine(directory, ClientsFile), Lf(JsonSerializer.Serialize(corpus.Clients, Pretty)) + "\n", utf8);
        var sb = new StringBuilder();
        foreach (var e in corpus.Events)
        {
            sb.Append(JsonSerializer.Serialize(e, Compact)).Append('\n');
        }

        File.WriteAllText(Path.Combine(directory, EventsFile), sb.ToString(), utf8);
    }

    /// <summary>Indented JSON uses the platform newline; the committed corpus is always LF.</summary>
    private static string Lf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    public static Corpus Read(string directory)
    {
        foreach (var f in new[] { ManifestFile, ClientsFile, EventsFile })
        {
            if (!File.Exists(Path.Combine(directory, f)))
            {
                throw new FileNotFoundException($"Corpus file missing: {Path.Combine(directory, f)}");
            }
        }

        var manifest = JsonSerializer.Deserialize<CorpusManifest>(File.ReadAllText(Path.Combine(directory, ManifestFile)), Compact)
            ?? throw new InvalidDataException("manifest.json is empty.");
        var clients = JsonSerializer.Deserialize<List<CorpusClient>>(File.ReadAllText(Path.Combine(directory, ClientsFile)), Compact)
            ?? throw new InvalidDataException("clients.json is empty.");
        var events = new List<CorpusEvent>();
        var lineNo = 0;
        foreach (var line in File.ReadLines(Path.Combine(directory, EventsFile)))
        {
            lineNo++;
            if (line.Length == 0)
            {
                continue;
            }

            try
            {
                events.Add(JsonSerializer.Deserialize<CorpusEvent>(line, Compact)
                    ?? throw new InvalidDataException("null event"));
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"events.jsonl line {lineNo}: {ex.Message}", ex);
            }
        }

        return new Corpus(manifest, clients, events);
    }
}

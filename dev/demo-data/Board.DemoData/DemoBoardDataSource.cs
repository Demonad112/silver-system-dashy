using Board.Audit;
using Board.Rules.Correlation;
using Board.Rules.Loading;
using Board.Rules.Scoring;
using Board.Web.Model;

namespace Board.DemoData;

/// <summary>
/// Board data from the synthetic generator, classified with the real rule set and correlator.
/// One audit entry per load records the batch classification (synthetic data only; real ingest
/// audits each classification through <see cref="IClassificationObserver"/>).
/// </summary>
public sealed class DemoBoardDataSource(string rulesDirectory, IAuditLog audit, int clientCount = DemoDataGenerator.DefaultClients, int days = DemoDataGenerator.DefaultDays) : IBoardDataSource
{
    public const string Label = "Demo data (synthetic)";

    public async Task<BoardData> LoadAsync(DateTimeOffset asOf, CancellationToken ct)
    {
        var ruleSet = RuleSetLoader.LoadDirectory(rulesDirectory);
        var engine = new RuleEngine(ruleSet);
        var set = DemoDataGenerator.Generate(asOf, clientCount, days);
        var contexts = set.Clients.ToDictionary(c => c.Id, c => c.ToContext(), StringComparer.Ordinal);
        var classified = set.Events
            .Select(e => new ClassifiedEvent(e, engine.Classify(e, e.ClientId is not null && contexts.TryGetValue(e.ClientId, out var cx) ? cx : null, asOf)))
            .ToList();
        var threads = new Correlator().Correlate(classified, id => id is not null && contexts.TryGetValue(id, out var cx) ? cx : null);
        await audit.AppendAsync(
            new AuditRecord("classify", "demo:batch", $"events={classified.Count};threads={threads.Count};rule_hash={ruleSet.RuleHash}"),
            ct).ConfigureAwait(false);
        var clients = set.Clients.Select(c => new BoardClient(c.Id, c.Name, c.Vip)).ToList();
        return new BoardData(clients, classified, threads, ruleSet.RuleHash, asOf, Label);
    }
}

/// <summary>Exposure budget for demo mode: every network path is off (SPEC s7 paths listed).</summary>
public sealed class DemoExposureBudget : IExposureBudgetSource
{
    private static readonly IReadOnlyList<ExposurePath> Paths =
    [
        new("Microsoft 365 (mail)", false, "Demo mode: collector not running"),
        new("Datto RMM API", false, "Demo mode: collector not running"),
        new("ConnectWise API", false, "Demo mode: collector not running"),
        new("Weather/news widgets", false, "Off by default"),
        new("Mobile, sync, live phone", false, "Extension seams only"),
    ];

    public IReadOnlyList<ExposurePath> Current() => Paths;
}

/// <summary>Finds the rules directory: explicit path, next to the executable, or up from the working directory.</summary>
public static class RulesLocator
{
    public static string Find(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return Directory.Exists(explicitPath)
                ? explicitPath
                : throw new DirectoryNotFoundException($"Rules directory not found: {explicitPath}");
        }

        var beside = Path.Combine(AppContext.BaseDirectory, "rules", "default");
        if (Directory.Exists(beside))
        {
            return beside;
        }

        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "rules", "default");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("Could not find rules/default. Pass --rules <dir>.");
    }
}

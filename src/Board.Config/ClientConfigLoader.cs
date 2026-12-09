using Board.Core.Clients;

namespace Board.Config;

/// <summary>Loads every <c>*.yaml</c> in a directory (files starting with <c>_</c> are templates and skipped).</summary>
public static class ClientConfigLoader
{
    public static async Task<LoadResult> LoadDirectoryAsync(string directory, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var configs = new List<ClientConfig>();
        var issues = new List<FileIssue>();
        if (!Directory.Exists(directory))
        {
            return new LoadResult(configs, issues);
        }

        var files = Directory.EnumerateFiles(directory, "*.yaml")
            .Where(f => !Path.GetFileName(f).StartsWith('_'))
            .OrderBy(f => f, StringComparer.Ordinal);
        foreach (var file in files)
        {
            var text = await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
            var result = ClientConfigValidator.Validate(text);
            if (result.IsValid)
            {
                configs.Add(result.Config!);
            }
            else
            {
                issues.AddRange(result.Issues.Select(i => new FileIssue(Path.GetFileName(file), i)));
            }
        }

        foreach (var dup in configs.GroupBy(c => c.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            issues.Add(new FileIssue("(directory)", new ConfigIssue("id", $"Duplicate client id '{dup.Key}'.")));
        }

        return new LoadResult(configs, issues);
    }

    public static IReadOnlyList<ClientRecord> ToRecords(IReadOnlyList<ClientConfig> configs) =>
        configs.Select(c => c.ToRecord()).ToList();
}

public sealed record FileIssue(string File, ConfigIssue Issue);

public sealed record LoadResult(IReadOnlyList<ClientConfig> Configs, IReadOnlyList<FileIssue> Issues)
{
    public bool IsValid => Issues.Count == 0;
}

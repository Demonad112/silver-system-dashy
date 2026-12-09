using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Board.Core.Events;
using Board.Rules.Model;
using Board.Rules.Scoring;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Board.Rules.Loading;

/// <summary>
/// Parses YAML rule files into a <see cref="RuleSet"/>. Files are applied in ordinal file-name order,
/// rules in file order; unknown fields, duplicate ids and bad regexes fail loudly.
/// </summary>
public static class RuleSetLoader
{
    private static readonly JsonSerializerOptions CanonicalJson = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    public static RuleSet LoadDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Directory.Exists(directory))
        {
            throw new RuleLoadException($"Rules directory not found: {directory}");
        }

        var files = Directory.EnumerateFiles(directory, "*.yaml")
            .Select(f => (Name: Path.GetFileName(f), Text: File.ReadAllText(f)))
            .ToList();
        return Parse(files);
    }

    public static RuleSet Parse(IEnumerable<(string Name, string Text)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .Build();

        Thresholds? thresholds = null;
        var rules = new List<Rule>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (name, text) in files.OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            RuleFileDto dto;
            try
            {
                dto = deserializer.Deserialize<RuleFileDto?>(text) ?? new RuleFileDto();
            }
            catch (YamlException ex)
            {
                throw new RuleLoadException($"{name}: invalid YAML: {ex.Message}", ex);
            }

            if (dto.Thresholds is not null)
            {
                if (thresholds is not null)
                {
                    throw new RuleLoadException($"{name}: thresholds already defined in an earlier file.");
                }

                thresholds = BuildThresholds(name, dto.Thresholds);
            }

            foreach (var r in dto.Rules ?? [])
            {
                var rule = BuildRule(name, r);
                if (!seen.Add(rule.Id))
                {
                    throw new RuleLoadException($"{name}: duplicate rule id '{rule.Id}'.");
                }

                rules.Add(rule);
            }
        }

        var effective = thresholds ?? Thresholds.Default;
        return new RuleSet(effective, rules, ComputeHash(effective, rules));
    }

    /// <summary>Hash over the parsed model, so comments, whitespace and key order never change it.</summary>
    internal static string ComputeHash(Thresholds thresholds, IReadOnlyList<Rule> rules)
    {
        var json = JsonSerializer.Serialize(new { thresholds, rules }, CanonicalJson);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
    }

    private static Thresholds BuildThresholds(string file, ThresholdsDto t)
    {
        var d = Thresholds.Default;
        var result = new Thresholds(t.Red ?? d.Red, t.Amber ?? d.Amber, t.Info ?? d.Info);
        if (!(result.Info > 0 && result.Info < result.Amber && result.Amber < result.Red && result.Red <= 100))
        {
            throw new RuleLoadException($"{file}: thresholds must satisfy 0 < info < amber < red <= 100.");
        }

        return result;
    }

    private static Rule BuildRule(string file, RuleDto r)
    {
        if (string.IsNullOrWhiteSpace(r.Id))
        {
            throw new RuleLoadException($"{file}: a rule has no id.");
        }

        var where = $"{file}: rule '{r.Id}'";
        if (string.IsNullOrWhiteSpace(r.Reason))
        {
            throw new RuleLoadException($"{where} needs a human-readable reason.");
        }

        if (r.Score is null)
        {
            throw new RuleLoadException($"{where} needs a score.");
        }

        if (r.When is null)
        {
            throw new RuleLoadException($"{where} needs a 'when' block.");
        }

        var c = r.When;
        var condition = new RuleCondition(
            ParseEnums<Source>(where, "sources", c.Sources),
            ParseEnums<Kind>(where, "kinds", c.Kinds),
            ValidateRegexes(where, "subject_all", c.SubjectAll),
            ValidateRegexes(where, "subject_any", c.SubjectAny),
            ValidateRegexes(where, "subject_none", c.SubjectNone),
            c.MinUrgencyHint,
            c.MaxUrgencyHint,
            c.ClientVip,
            c.SenderVip,
            c.ClientKeyword,
            c.SubjectNamesDevice,
            c.MinAgeHours,
            c.MinScoreSoFar);

        if (IsEmpty(condition))
        {
            throw new RuleLoadException($"{where} has an empty 'when' block; it would match everything.");
        }

        return new Rule(r.Id.Trim(), (r.Description ?? string.Empty).Trim(), condition, r.Score.Value, r.Reason.Trim());
    }

    private static bool IsEmpty(RuleCondition c) =>
        c.Sources.Count == 0 && c.Kinds.Count == 0 && c.SubjectAll.Count == 0 && c.SubjectAny.Count == 0 &&
        c.SubjectNone.Count == 0 && c.MinUrgencyHint is null && c.MaxUrgencyHint is null && c.ClientVip is null &&
        c.SenderVip is null && c.ClientKeyword is null && c.SubjectNamesDevice is null && c.MinAgeHours is null &&
        c.MinScoreSoFar is null;

    private static List<T> ParseEnums<T>(string where, string field, List<string>? values)
        where T : struct, Enum
    {
        var result = new List<T>();
        foreach (var v in values ?? [])
        {
            if (!Enum.TryParse<T>(v.Replace("-", string.Empty, StringComparison.Ordinal), true, out var parsed))
            {
                throw new RuleLoadException($"{where}: unknown {field} value '{v}'.");
            }

            result.Add(parsed);
        }

        return result;
    }

    private static List<string> ValidateRegexes(string where, string field, List<string>? patterns)
    {
        var result = new List<string>();
        foreach (var p in patterns ?? [])
        {
            try
            {
                _ = new Regex(p, RuleMatcher.RegexOptionsFor, RuleMatcher.RegexTimeout);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                throw new RuleLoadException($"{where}: {field} pattern '{p}' is not a valid regex: {ex.Message}", ex);
            }

            result.Add(p);
        }

        return result;
    }
}

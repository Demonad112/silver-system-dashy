using YamlDotNet.Serialization;

namespace Board.Rules.Loading;

internal sealed class RuleFileDto
{
    [YamlMember(Alias = "thresholds")]
    public ThresholdsDto? Thresholds { get; set; }

    [YamlMember(Alias = "rules")]
    public List<RuleDto>? Rules { get; set; }
}

internal sealed class ThresholdsDto
{
    [YamlMember(Alias = "red")]
    public int? Red { get; set; }

    [YamlMember(Alias = "amber")]
    public int? Amber { get; set; }

    [YamlMember(Alias = "info")]
    public int? Info { get; set; }
}

internal sealed class RuleDto
{
    [YamlMember(Alias = "id")]
    public string? Id { get; set; }

    [YamlMember(Alias = "description")]
    public string? Description { get; set; }

    [YamlMember(Alias = "when")]
    public ConditionDto? When { get; set; }

    [YamlMember(Alias = "score")]
    public int? Score { get; set; }

    [YamlMember(Alias = "reason")]
    public string? Reason { get; set; }
}

internal sealed class ConditionDto
{
    [YamlMember(Alias = "sources")]
    public List<string>? Sources { get; set; }

    [YamlMember(Alias = "kinds")]
    public List<string>? Kinds { get; set; }

    [YamlMember(Alias = "subject_all")]
    public List<string>? SubjectAll { get; set; }

    [YamlMember(Alias = "subject_any")]
    public List<string>? SubjectAny { get; set; }

    [YamlMember(Alias = "subject_none")]
    public List<string>? SubjectNone { get; set; }

    [YamlMember(Alias = "min_urgency_hint")]
    public int? MinUrgencyHint { get; set; }

    [YamlMember(Alias = "max_urgency_hint")]
    public int? MaxUrgencyHint { get; set; }

    [YamlMember(Alias = "client_vip")]
    public bool? ClientVip { get; set; }

    [YamlMember(Alias = "sender_vip")]
    public bool? SenderVip { get; set; }

    [YamlMember(Alias = "client_keyword")]
    public bool? ClientKeyword { get; set; }

    [YamlMember(Alias = "subject_names_device")]
    public bool? SubjectNamesDevice { get; set; }

    [YamlMember(Alias = "min_age_hours")]
    public double? MinAgeHours { get; set; }

    [YamlMember(Alias = "min_score_so_far")]
    public int? MinScoreSoFar { get; set; }
}

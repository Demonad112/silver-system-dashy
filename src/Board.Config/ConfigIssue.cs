namespace Board.Config;

/// <summary>One validation problem. <see cref="Path"/> is the YAML key path (never the offending value).</summary>
public sealed record ConfigIssue(string Path, string Message);

/// <summary>Outcome of validating YAML: either a config or a list of issues.</summary>
public sealed record ConfigResult(ClientConfig? Config, IReadOnlyList<ConfigIssue> Issues)
{
    public bool IsValid => Config is not null && Issues.Count == 0;
}

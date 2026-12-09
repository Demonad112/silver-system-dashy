using Board.Platform.Egress;

namespace Board.Platform.Exposure;

/// <summary>One enabled way data can leave or enter the machine.</summary>
public sealed record ExposedPath(string Kind, string Name, string Detail)
{
    public const string EgressKind = "egress";
    public const string ListenerKind = "listener";
    public const string CollectorKind = "collector";
}

/// <summary>What the UI's exposure budget panel shows. Empty egress list = nothing leaves the machine.</summary>
public sealed record ExposureReport(IReadOnlyList<ExposedPath> Paths)
{
    public int EgressCount => Paths.Count(p => p.Kind == ExposedPath.EgressKind);
}

/// <summary>Reads the live policy, listeners and collectors and reports every enabled path.</summary>
public sealed class ExposureBudget
{
    private readonly NetworkPolicy _policy;
    private readonly Func<IReadOnlyList<string>> _listeners;
    private readonly Func<IReadOnlyList<string>> _collectors;

    public ExposureBudget(NetworkPolicy policy, Func<IReadOnlyList<string>> listeners, Func<IReadOnlyList<string>> collectors)
    {
        _policy = policy;
        _listeners = listeners;
        _collectors = collectors;
    }

    public ExposureReport Snapshot()
    {
        var paths = new List<ExposedPath>();
        foreach (var d in _policy.Enabled)
        {
            paths.Add(new ExposedPath(ExposedPath.EgressKind, d.Name, $"{string.Join(", ", d.Hosts)}: {d.Purpose}"));
        }

        foreach (var l in _listeners())
        {
            paths.Add(new ExposedPath(ExposedPath.ListenerKind, l, "loopback only"));
        }

        foreach (var c in _collectors())
        {
            paths.Add(new ExposedPath(ExposedPath.CollectorKind, c, "enabled collector"));
        }

        return new ExposureReport(paths);
    }
}

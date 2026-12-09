namespace Board.Platform.Hosting;

/// <summary>Records every listener the process opens so the exposure budget can show it.</summary>
public sealed class ListenerRegistry
{
    private readonly List<string> _listeners = [];
    private readonly Lock _gate = new();

    public void Add(string listener)
    {
        lock (_gate)
        {
            _listeners.Add(listener);
        }
    }

    public IReadOnlyList<string> Snapshot()
    {
        lock (_gate)
        {
            return _listeners.ToList();
        }
    }
}

namespace Board.Platform.Hosting;

/// <summary>Anything holding decrypted data in memory registers here so lock/panic can wipe it.</summary>
public interface IClearableCache
{
    public void Clear();
}

/// <summary>Lock/unlock state. <see cref="Lock"/> is the panic key: it clears every registered in-memory cache.</summary>
public sealed class SessionLock
{
    private readonly IReadOnlyList<IClearableCache> _caches;
    private int _locked;

    public SessionLock(IEnumerable<IClearableCache> caches) => _caches = caches.ToList();

    public bool IsLocked => Volatile.Read(ref _locked) == 1;

    /// <summary>Locks and clears caches. Every cache is attempted even if one throws; failures are rethrown together after locking.</summary>
    public void Lock()
    {
        Volatile.Write(ref _locked, 1);
        var errors = new List<Exception>();
        foreach (var cache in _caches)
        {
            try
            {
                cache.Clear();
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }

        if (errors.Count > 0)
        {
            throw new AggregateException("One or more caches failed to clear; the session is locked anyway.", errors);
        }
    }

    public void Unlock() => Volatile.Write(ref _locked, 0);
}

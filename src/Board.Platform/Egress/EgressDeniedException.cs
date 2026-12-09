namespace Board.Platform.Egress;

/// <summary>A request was refused by <see cref="EgressGuard"/>. The request was never sent.</summary>
public sealed class EgressDeniedException : Exception
{
    public EgressDeniedException(string destination, string host, string reason)
        : base($"Egress denied: destination '{destination}', host '{host}': {reason}")
    {
        Destination = destination;
        Host = host;
        Reason = reason;
    }

    public string Destination { get; }

    public string Host { get; }

    public string Reason { get; }
}

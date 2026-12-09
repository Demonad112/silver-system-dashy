namespace Board.Core.Events;

/// <summary>Where an event originated.</summary>
public enum Source
{
    Mail = 0,
    Datto = 1,
    ConnectWise = 2,
    Call = 3,
    Manual = 4,
}

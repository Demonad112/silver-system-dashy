namespace Board.Rules.Model;

/// <summary>Attention level of one event or thread. Order matters: higher is more urgent.</summary>
public enum Level
{
    Noise = 0,
    Info = 1,
    Amber = 2,
    Red = 3,
}

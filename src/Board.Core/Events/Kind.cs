namespace Board.Core.Events;

/// <summary>What sort of thing happened.</summary>
public enum Kind
{
    Message = 0,
    Alert = 1,
    Ticket = 2,
    Call = 3,
    Note = 4,
}

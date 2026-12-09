namespace Board.Rules.Loading;

/// <summary>Raised when rule files are malformed. Messages name the file and the rule.</summary>
public sealed class RuleLoadException : Exception
{
    public RuleLoadException(string message)
        : base(message)
    {
    }

    public RuleLoadException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

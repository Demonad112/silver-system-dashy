using Microsoft.Extensions.Logging;

namespace Board.Platform.Secrets;

/// <summary>Decorator that logs access by name only. Values and exception messages from the inner store are never logged.</summary>
public sealed partial class LoggingSecretStore : ISecretStore
{
    private readonly ISecretStore _inner;
    private readonly ILogger _logger;

    public LoggingSecretStore(ISecretStore inner, ILogger logger)
    {
        _inner = inner;
        _logger = logger;
    }

    public string? Get(string name)
    {
        try
        {
            var value = _inner.Get(name);
            LogRead(name, value is not null);
            return value;
        }
        catch (Exception ex)
        {
            LogFailure("read", name, ex.GetType().Name);
            throw;
        }
    }

    public void Set(string name, string value)
    {
        try
        {
            _inner.Set(name, value);
            LogWrite(name);
        }
        catch (Exception ex)
        {
            LogFailure("write", name, ex.GetType().Name);
            throw;
        }
    }

    public bool Delete(string name)
    {
        try
        {
            var existed = _inner.Delete(name);
            LogDelete(name, existed);
            return existed;
        }
        catch (Exception ex)
        {
            LogFailure("delete", name, ex.GetType().Name);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Secret read: name={Name} found={Found}")]
    private partial void LogRead(string name, bool found);

    [LoggerMessage(Level = LogLevel.Information, Message = "Secret written: name={Name}")]
    private partial void LogWrite(string name);

    [LoggerMessage(Level = LogLevel.Information, Message = "Secret deleted: name={Name} existed={Existed}")]
    private partial void LogDelete(string name, bool existed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Secret {Operation} failed: name={Name} error={ErrorType}")]
    private partial void LogFailure(string operation, string name, string errorType);
}

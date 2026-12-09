using Board.Core.Security;
using Board.Platform.Secrets;
using Microsoft.Extensions.Logging;

namespace Board.Platform.Tests;

public sealed class SecretStoreTests
{
    private const string Probe = "probe-value-0001-zq";

    [Fact]
    public void InMemory_round_trips_overwrites_and_deletes()
    {
        var store = new InMemorySecretStore();
        Assert.Null(store.Get("graph-client"));
        store.Set("graph-client", Probe);
        Assert.Equal(Probe, store.Get("graph-client"));
        store.Set("graph-client", "second");
        Assert.Equal("second", store.Get("graph-client"));
        Assert.True(store.Delete("graph-client"));
        Assert.False(store.Delete("graph-client"));
        Assert.Null(store.Get("graph-client"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("UPPER")]
    [InlineData("has space")]
    [InlineData("-leading")]
    [InlineData("slash/name")]
    public void Invalid_names_are_rejected(string name)
    {
        var store = new InMemorySecretStore();
        Assert.Throws<ArgumentException>(() => store.Get(name));
        Assert.Throws<ArgumentException>(() => store.Set(name, "v"));
    }

    [Fact]
    public void Empty_values_are_rejected() => Assert.Throws<ArgumentException>(() => new InMemorySecretStore().Set("name", string.Empty));

    [Fact]
    public void Key_provider_creates_once_and_returns_the_same_key()
    {
        var store = new InMemorySecretStore();
        var first = new SecretKeyProvider(store, "store-key").GetOrCreateKey();
        var second = new SecretKeyProvider(store, "store-key").GetOrCreateKey();
        Assert.Equal(IKeyProvider.KeyLength, first.Length);
        Assert.Equal(first, second);
        Assert.NotEqual(first, new SecretKeyProvider(store, "other-key").GetOrCreateKey());
    }

    [Theory]
    [InlineData("not base64!!")]
    [InlineData("c2hvcnQ=")]
    public void Key_provider_refuses_to_replace_a_corrupt_key(string stored)
    {
        var store = new InMemorySecretStore();
        store.Set("store-key", stored);
        var ex = Assert.Throws<InvalidOperationException>(() => new SecretKeyProvider(store, "store-key").GetOrCreateKey());
        Assert.DoesNotContain(stored, ex.Message, StringComparison.Ordinal);
        Assert.Equal(stored, store.Get("store-key"));
    }

    [Fact]
    public void Logging_decorator_never_logs_values_or_inner_exception_messages()
    {
        var logs = new CapturingLogger();
        var inner = new InMemorySecretStore();
        var store = new LoggingSecretStore(inner, logs);
        store.Set("cw-private", Probe);
        Assert.Equal(Probe, store.Get("cw-private"));
        Assert.Null(store.Get("missing"));
        Assert.True(store.Delete("cw-private"));
        Assert.Throws<ArgumentException>(() => store.Set("BAD NAME", Probe));
        _ = new SecretKeyProvider(store, "store-key").GetOrCreateKey();

        var throwing = new LoggingSecretStore(new ThrowingStore(Probe), logs);
        Assert.Throws<InvalidOperationException>(() => throwing.Get("anything"));
        Assert.Throws<InvalidOperationException>(() => throwing.Set("anything", Probe));

        Assert.NotEmpty(logs.Messages);
        Assert.All(logs.Messages, m => Assert.DoesNotContain(Probe, m, StringComparison.Ordinal));
        Assert.DoesNotContain(Probe, inner.ToString(), StringComparison.Ordinal);
        Assert.Contains(logs.Messages, m => m.Contains("cw-private", StringComparison.Ordinal));
    }

    [Fact]
    public void Credential_manager_target_names_are_prefixed()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal("Board/graph-client", CredentialManagerSecretStore.TargetName("graph-client"));
    }

    [Fact]
    public void Credential_manager_round_trips_on_windows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var store = new CredentialManagerSecretStore();
        var name = "b04-test-" + Guid.NewGuid().ToString("N")[..12];
        try
        {
            Assert.Null(store.Get(name));
            store.Set(name, Probe);
            Assert.Equal(Probe, store.Get(name));
            store.Set(name, "replaced");
            Assert.Equal("replaced", store.Get(name));
            Assert.True(store.Delete(name));
            Assert.Null(store.Get(name));
            Assert.False(store.Delete(name));
        }
        finally
        {
            store.Delete(name);
        }
    }

    private sealed class ThrowingStore(string leak) : ISecretStore
    {
        public string? Get(string name) => throw new InvalidOperationException("boom " + leak);

        public void Set(string name, string value) => throw new InvalidOperationException("boom " + leak);

        public bool Delete(string name) => throw new InvalidOperationException("boom " + leak);
    }
}

internal sealed class CapturingLogger : ILogger
{
    public List<string> Messages { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Messages.Add(formatter(state, exception));
        if (exception is not null)
        {
            Messages.Add(exception.ToString());
        }
    }
}

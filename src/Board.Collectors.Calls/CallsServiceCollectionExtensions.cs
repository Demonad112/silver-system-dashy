using Board.Config;
using Board.Platform.Collectors;
using Board.Platform.Hosting;
using Board.Platform.Secrets;
using Board.Platform.Startup;
using Board.Store;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Collectors.Calls;

public static class CallsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the calls module from <c>config/calls.yaml</c>: <see cref="NumberHasher"/>, <see cref="NumberMatcher"/>,
    /// <see cref="CallEventFactory"/>, the settings, a <c>calls-config</c> startup check, and the folder importer when
    /// <c>mode: folder</c>. The quick-log form and hotkey are wired by <c>Board.Shell</c> from these services.
    /// </summary>
    public static IServiceCollection AddBoardCalls(this IServiceCollection services, BoardRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        return services.AddBoardCalls(CallsSettings.Load(runtime.Paths.ConfigDirectory), runtime.ClientConfig.Configs);
    }

    public static IServiceCollection AddBoardCalls(this IServiceCollection services, CallsSettingsLoad load, IReadOnlyList<ClientConfig> clients)
    {
        ArgumentNullException.ThrowIfNull(load);
        var settings = load.Settings;
        var matcher = new NumberMatcher(clients, settings.DefaultCountryCode);
        services.AddSingleton(load);
        services.AddSingleton(settings);
        services.AddSingleton(matcher);
        services.AddSingleton(sp => new NumberHasher(sp.GetRequiredService<ISecretStore>()));
        services.AddSingleton(sp => new CallEventFactory(sp.GetRequiredService<NumberHasher>(), matcher, settings.DefaultCountryCode));
        services.AddSingleton<IStartupCheck>(new CallsConfigCheck(load, matcher));

        if (settings.Mode == CallsMode.Folder && settings.Folder is { } folder)
        {
            services.AddSingleton(sp =>
            {
                var store = sp.GetRequiredService<BoardStore>();
                return new CallFolderCollector(
                    folder,
                    sp.GetRequiredService<CallEventFactory>(),
                    settings.Window,
                    async (calls, ct) => await store.Calls.RecordAsync(calls, ct).ConfigureAwait(false),
                    async (id, ct) => await store.Events.GetAsync(id, ct).ConfigureAwait(false) is not null);
            });
            services.AddSingleton(sp => new CollectorRegistration(sp.GetRequiredService<CallFolderCollector>(), settings.Interval));
        }

        return services;
    }
}

/// <summary>Startup state of the calls module: invalid config, shared or unparseable client phone numbers.</summary>
public sealed class CallsConfigCheck : IStartupCheck
{
    public const string CheckId = "calls-config";

    private readonly CallsSettingsLoad _load;
    private readonly NumberMatcher _matcher;

    public CallsConfigCheck(CallsSettingsLoad load, NumberMatcher matcher)
    {
        _load = load;
        _matcher = matcher;
    }

    public Task<StartupCheckResult> RunAsync(CancellationToken ct)
    {
        if (!_load.IsValid)
        {
            return Task.FromResult(new StartupCheckResult(CheckId, CheckSeverity.Warning, _load.Describe() + " (call import is off until fixed; run board-cli doctor calls)"));
        }

        var problems = new List<string>();
        if (_matcher.SharedCount > 0)
        {
            problems.Add($"{_matcher.SharedCount} phone number(s) are listed by more than one client and match nobody");
        }

        if (_matcher.InvalidCount > 0)
        {
            problems.Add($"{_matcher.InvalidCount} client phone number(s) are not valid with country code {_load.Settings.DefaultCountryCode}");
        }

        return Task.FromResult(problems.Count == 0
            ? new StartupCheckResult(CheckId, CheckSeverity.Ok, _load.FileFound ? _load.Describe() : "calls: no calls.yaml, import off, quick-log on")
            : new StartupCheckResult(CheckId, CheckSeverity.Warning, "calls: " + string.Join("; ", problems)));
    }
}

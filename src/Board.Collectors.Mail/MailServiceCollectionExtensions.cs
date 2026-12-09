using Board.Audit;
using Board.Collectors.Mail.Eml;
using Board.Collectors.Mail.Graph;
using Board.Config;
using Board.Platform.Collectors;
using Board.Platform.Egress;
using Board.Platform.Hosting;
using Board.Platform.Secrets;
using Board.Platform.Startup;
using Board.Store;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Collectors.Mail;

public static class MailServiceCollectionExtensions
{
    /// <summary>
    /// Registers the mail module from <c>config/mail.yaml</c>: the collector for the configured mode (none when off or
    /// invalid), <see cref="IBodyFetcher"/> (audited), <see cref="SenderHasher"/>, <see cref="SenderMatcher"/> and a
    /// startup check that reports the mail configuration state.
    /// </summary>
    public static IServiceCollection AddBoardMail(this IServiceCollection services, BoardRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        return services.AddBoardMail(MailSettings.Load(runtime.Paths.ConfigDirectory), runtime.ClientConfig.Configs);
    }

    public static IServiceCollection AddBoardMail(this IServiceCollection services, MailSettingsLoad load, IReadOnlyList<ClientConfig> clients)
    {
        ArgumentNullException.ThrowIfNull(load);
        var settings = load.Settings;
        services.AddSingleton(load);
        services.AddSingleton(settings);
        services.AddSingleton(sp => new SenderHasher(sp.GetRequiredService<ISecretStore>()));
        services.AddSingleton(new SenderMatcher(clients));
        services.AddSingleton(sp => new MailEventFactory(sp.GetRequiredService<SenderMatcher>(), sp.GetRequiredService<SenderHasher>()));
        services.AddSingleton<IStartupCheck>(new MailConfigCheck(load));

        Func<string, CancellationToken, Task<bool>> IsPersisted(IServiceProvider sp)
        {
            var events = sp.GetRequiredService<BoardStore>().Events;
            return async (id, ct) => await events.GetAsync(id, ct).ConfigureAwait(false) is not null;
        }

        switch (settings.Mode)
        {
            case MailMode.Graph when settings.Graph is { } graph:
                services.AddSingleton(sp =>
                {
                    var client = sp.GetRequiredService<EgressClientFactory>().CreateClient(MailDestinations.Graph);
                    var clock = sp.GetRequiredService<TimeProvider>();
                    return new GraphTransport(
                        client.SendAsync,
                        graph,
                        sp.GetRequiredService<ISecretStore>(),
                        clock,
                        (d, ct) => Task.Delay(d, clock, ct));
                });
                services.AddSingleton(sp => new GraphMailCollector(
                    new GraphMailReader(sp.GetRequiredService<GraphTransport>(), graph),
                    new DeltaCursor(new StoreMailState(sp.GetRequiredService<BoardStore>().State), IsPersisted(sp)),
                    sp.GetRequiredService<MailEventFactory>(),
                    settings.InitialWindow));
                services.AddSingleton(sp => new CollectorRegistration(sp.GetRequiredService<GraphMailCollector>(), settings.Interval));
                services.AddSingleton<IBodyFetcher>(sp => new AuditedBodyFetcher(
                    new GraphBodyFetcher(sp.GetRequiredService<GraphTransport>(), graph),
                    sp.GetRequiredService<IAuditLog>()));
                break;
            case MailMode.Eml when settings.EmlFolder is { } folder:
                services.AddSingleton<EmlIndex>();
                services.AddSingleton(sp => new EmlFolderCollector(
                    folder,
                    sp.GetRequiredService<MailEventFactory>(),
                    settings.InitialWindow,
                    sp.GetRequiredService<EmlIndex>(),
                    IsPersisted(sp)));
                services.AddSingleton(sp => new CollectorRegistration(sp.GetRequiredService<EmlFolderCollector>(), settings.Interval));
                services.AddSingleton<IBodyFetcher>(sp => new AuditedBodyFetcher(
                    new EmlBodyFetcher(folder, sp.GetRequiredService<EmlIndex>()),
                    sp.GetRequiredService<IAuditLog>()));
                break;
            default:
                break;
        }

        return services;
    }
}

/// <summary>Destination names from <c>config/network.yaml</c> used by this module.</summary>
public static class MailDestinations
{
    public const string Graph = "m365-graph";
}

/// <summary>Startup warning when <c>mail.yaml</c> is invalid (the collector is then off, never half-configured).</summary>
public sealed class MailConfigCheck : IStartupCheck
{
    public const string CheckId = "mail-config";

    private readonly MailSettingsLoad _load;

    public MailConfigCheck(MailSettingsLoad load) => _load = load;

    public Task<StartupCheckResult> RunAsync(CancellationToken ct) => Task.FromResult(
        _load.IsValid
            ? new StartupCheckResult(CheckId, CheckSeverity.Ok, _load.FileFound ? _load.Describe() : "mail: no mail.yaml, mail collection is off")
            : new StartupCheckResult(CheckId, CheckSeverity.Warning, _load.Describe() + " (mail collection is off until fixed; run board-cli doctor mail)"));
}

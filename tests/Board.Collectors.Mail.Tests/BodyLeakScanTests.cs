using System.Text;
using Board.Collectors.Mail.Graph;
using Board.Core.Events;
using Board.Platform.Collectors;
using Board.Platform.Hosting;
using Board.Platform.Secrets;
using Microsoft.Extensions.DependencyInjection;

namespace Board.Collectors.Mail.Tests;

/// <summary>
/// Strict-tier body scan (plan B05 acceptance): run each mode end to end into a real encrypted store and audit log,
/// view a body, then look for any fixture body text in every file on disk and in every decrypted row and audit entry.
/// </summary>
public sealed class BodyLeakScanTests
{
    private static readonly string[] RawAddresses = ["dana@alder-roofing.example", "ops@mx.birch-plumbing.example", "owner.alder@freemail.example", "front@shared-office.example"];

    private static async Task<(TempDir Dir, BoardRuntime Runtime, InMemorySecretStore Secrets)> OpenAsync(string mailYaml, FakeClock clock)
    {
        var dir = new TempDir();
        var config = Path.Combine(dir.Path, "config");
        Directory.CreateDirectory(Path.Combine(config, "clients"));
        foreach (var f in Directory.GetFiles(Repo.Mail("config", "clients")))
        {
            File.Copy(f, Path.Combine(config, "clients", Path.GetFileName(f)));
        }

        await File.WriteAllTextAsync(Path.Combine(config, MailSettings.FileName), mailYaml);
        var secrets = Fixtures.Secrets();
        var runtime = await BoardRuntime.OpenAsync(new BoardPaths(Path.Combine(dir.Path, "data"), config), secrets, clock, CancellationToken.None);
        return (dir, runtime, secrets);
    }

    [Fact]
    public async Task Eml_mode_through_the_real_host_leaves_no_body_text_anywhere()
    {
        var clock = new FakeClock();
        var yaml = $"version: 1\nmode: eml\neml:\n  folder: '{Repo.Mail("eml")}'\n";
        var (dir, runtime, _) = await OpenAsync(yaml, clock);
        using (dir)
        using (runtime)
        {
            var services = new ServiceCollection();
            services.AddBoardPlatform(runtime, clock);
            services.AddBoardMail(runtime);
            await using var provider = services.BuildServiceProvider();

            Assert.Equal(1, await provider.GetRequiredService<CollectorHost>().TickAsync(CancellationToken.None));
            Assert.Null(Assert.Single(provider.GetRequiredService<CollectorHost>().Status()).LastError);
            Assert.Equal(6, await runtime.Store.Events.CountAsync(CancellationToken.None));

            var body = await ReadAll(await provider.GetRequiredService<IBodyFetcher>().OpenAsync(new Pointer(MailEventFactory.PointerScheme, "<m002.synthetic@mx.birch-plumbing.example>"), CancellationToken.None));
            Assert.Contains("zx-body-canary-02", body, StringComparison.Ordinal); // positive control: the scan would see it

            await AssertNoLeakAsync(runtime, dir.Path);
        }
    }

    [Fact]
    public async Task Graph_mode_ignores_unrequested_body_fields_and_leaves_no_body_text_anywhere()
    {
        var clock = new FakeClock();
        var yaml = "version: 1\nmode: graph\ngraph:\n  tenant_id: 00000000-0000-0000-0000-000000000001\n  client_id: 00000000-0000-0000-0000-000000000002\n  mailbox: collector@msp.example\n";
        var (dir, runtime, secrets) = await OpenAsync(yaml, clock);
        using (dir)
        using (runtime)
        {
            var graph = new FakeGraph().EnqueueFile("delta-page1.json").EnqueueFile("delta-page2.json").EnqueueFile("delta-incremental.json").EnqueueFile("body-m001.json");
            var transport = Fixtures.Transport(graph, secrets, clock);
            var factory = new MailEventFactory(new SenderMatcher(runtime.ClientConfig.Configs), new SenderHasher(secrets));
            var collector = new GraphMailCollector(
                new GraphMailReader(transport, Fixtures.Graph),
                new DeltaCursor(new StoreMailState(runtime.Store.State), async (id, ct) => await runtime.Store.Events.GetAsync(id, ct) is not null),
                factory,
                TimeSpan.FromDays(30));
            var host = new CollectorHost(
                [new CollectorRegistration(collector, TimeSpan.FromMinutes(5))],
                runtime.Store.Clients.ListAsync,
                new StoreEventSink(runtime.Store.Events),
                runtime.Audit,
                clock,
                new CollectorHostOptions { JitterFraction = 0 });

            await host.TickAsync(CancellationToken.None);
            clock.Advance(TimeSpan.FromMinutes(5));
            await host.TickAsync(CancellationToken.None);
            Assert.Equal(7, await runtime.Store.Events.CountAsync(CancellationToken.None));
            Assert.EndsWith("$deltatoken=synthetic-delta-1", await runtime.Store.State.GetAsync(DeltaCursor.Key, CancellationToken.None), StringComparison.Ordinal);

            var body = await ReadAll(await new AuditedBodyFetcher(new GraphBodyFetcher(transport, Fixtures.Graph), runtime.Audit)
                .OpenAsync(new Pointer(MailEventFactory.PointerScheme, "<m001.synthetic@alder-roofing.example>"), CancellationToken.None));
            Assert.Contains("zx-body-canary-01", body, StringComparison.Ordinal);

            await AssertNoLeakAsync(runtime, dir.Path);
            var audit = await runtime.Audit.ReadAsync(0, 10_000, CancellationToken.None);
            Assert.Contains(audit, e => e.Action == "ingest" && e.Subject == GraphMailCollector.CollectorName && e.Detail == "events=6");
            Assert.Contains(audit, e => e.Action == "view" && e.Subject == "mail.body");
        }
    }

    private static async Task AssertNoLeakAsync(BoardRuntime runtime, string root)
    {
        // 1. every byte on disk (store, audit, WAL/SHM, config), as UTF-8 and UTF-16
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var bytes = await File.ReadAllBytesAsync(file);
            var texts = new[] { Encoding.UTF8.GetString(bytes), Encoding.Unicode.GetString(bytes), Encoding.Latin1.GetString(bytes) };
            foreach (var canary in Fixtures.BodyCanaries)
            {
                Assert.False(texts.Any(t => t.Contains(canary, StringComparison.Ordinal)), $"{canary} found in {file}");
            }
        }

        // 2. every decrypted row: all tables raw, plus decrypted subjects
        var dump = new StringBuilder();
        await using (var conn = await runtime.Store.Factory.OpenAsync(CancellationToken.None))
        {
            var tables = new List<string>();
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
                await using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    tables.Add(r.GetString(0));
                }
            }

            foreach (var t in tables)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT * FROM \"{t}\";";
                await using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    for (var i = 0; i < r.FieldCount; i++)
                    {
                        var v = r.GetValue(i);
                        dump.Append(t).Append('.').Append(r.GetName(i)).Append('=').Append(v is byte[] b ? Encoding.UTF8.GetString(b) : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                    }
                }
            }
        }

        var subjects = new List<string>();
        foreach (var client in new string?[] { "alder-roofing", "birch-plumbing", "cedar-electric" })
        {
            subjects.AddRange((await runtime.Store.Events.ListByClientAsync(client!, DateTimeOffset.MinValue, CancellationToken.None)).Select(e => e.Subject + "|" + e.SenderHash + "|" + e.Pointer.Id));
        }

        foreach (var entry in await runtime.Audit.ReadAsync(0, 10_000, CancellationToken.None))
        {
            dump.Append(entry).Append('\n');
        }

        var all = dump + string.Join('\n', subjects);
        Assert.Contains("Server down - nobody can log in", all, StringComparison.Ordinal); // positive control: decryption worked
        foreach (var canary in Fixtures.BodyCanaries)
        {
            Assert.DoesNotContain(canary, all, StringComparison.Ordinal);
        }

        foreach (var address in RawAddresses)
        {
            Assert.DoesNotContain(address, all, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("returned although not selected", all, StringComparison.Ordinal);
    }

    private static async Task<string> ReadAll(Stream? s)
    {
        Assert.NotNull(s);
        using var reader = new StreamReader(s!);
        return await reader.ReadToEndAsync();
    }
}

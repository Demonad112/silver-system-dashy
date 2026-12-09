using System.Diagnostics;
using Board.Core.Events;
using Xunit.Abstractions;

namespace Board.Store.Tests;

/// <summary>
/// 75 clients x 30 days x 500 events/day (1.125M rows). Tagged Benchmark and excluded from CI
/// (`--filter "Category!=Benchmark"`); run locally with `--filter "Category=Benchmark"`.
/// </summary>
[Trait("Category", "Benchmark")]
public class RankedInputsBenchmarkTests(ITestOutputHelper output)
{
    [Fact]
    public async Task RankedInputs_Over75ClientsX30DaysX500PerDay_Under200ms()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(3), CancellationToken.None);
        var start = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        var rng = new Random(42);

        // Bulk-load directly to keep setup fast; the repository path is covered by other tests.
        await using (var conn = await store.Factory.OpenAsync(CancellationToken.None))
        await using (var tx = conn.BeginTransaction())
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO events (id, occurred_at, source, kind, client_id, device_key, subject_ct, pointer_scheme, pointer_id, sender_hash, urgency_hint, ingested_at) VALUES ($id, $at, 'Mail', $kind, $c, NULL, x'00', 's', $id, NULL, $u, 0);";
            var id = cmd.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);
            var at = cmd.Parameters.Add("$at", Microsoft.Data.Sqlite.SqliteType.Integer);
            var kind = cmd.Parameters.Add("$kind", Microsoft.Data.Sqlite.SqliteType.Text);
            var c = cmd.Parameters.Add("$c", Microsoft.Data.Sqlite.SqliteType.Text);
            var u = cmd.Parameters.Add("$u", Microsoft.Data.Sqlite.SqliteType.Integer);
            var n = 0;
            for (var client = 0; client < 75; client++)
            {
                for (var day = 0; day < 30; day++)
                {
                    for (var i = 0; i < 500; i++)
                    {
                        id.Value = n++.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        at.Value = start.AddDays(day).AddSeconds(i * 100).ToUnixTimeMilliseconds();
                        kind.Value = (i % 10 == 0 ? Kind.Alert : Kind.Message).ToString();
                        c.Value = "client-" + client;
                        u.Value = rng.Next(0, 100);
                        await cmd.ExecuteNonQueryAsync();
                    }
                }
            }

            await tx.CommitAsync();
        }

        await store.Events.RebuildRollupAsync(CancellationToken.None);

        // Warm the page cache once, then measure.
        await store.Events.RankedInputsAsync(start, CancellationToken.None);
        var sw = Stopwatch.StartNew();
        var ranked = await store.Events.RankedInputsAsync(start, CancellationToken.None);
        sw.Stop();

        output.WriteLine($"ranked inputs: {ranked.Count} clients in {sw.ElapsedMilliseconds} ms");
        Assert.Equal(75, ranked.Count);
        Assert.True(sw.ElapsedMilliseconds < 200, $"took {sw.ElapsedMilliseconds} ms");
    }
}

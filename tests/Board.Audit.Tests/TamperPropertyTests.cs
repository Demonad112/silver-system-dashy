using FsCheck;
using FsCheck.Fluent;

namespace Board.Audit.Tests;

/// <summary>
/// FsCheck-generated random chains (length, position, column) per tamper class: verify must fail at exactly the first affected entry.
/// Cases are drawn from FsCheck 3 generators (Fluent API) and asserted in async facts, so each tamper class runs a fixed number of cases.
/// </summary>
public class TamperPropertyTests
{
    private const int Cases = 25;

    [Fact]
    public async Task Edit_of_any_single_entry_is_detected_at_that_entry()
    {
        foreach (var (a, b, c) in Draw())
        {
            await RunAsync(a, async (t, log, n) =>
            {
                var k = b % n;
                var column = new[] { "action", "subject", "detail", "user_id", "at_utc" }[c % 5];
                await t.TamperAsync($"UPDATE audit_entry SET {column} = 'tampered' WHERE idx = {k};");
                var status = await log.VerifyAsync(CancellationToken.None);
                AssertFailedAt(status, k, $"edit {column} n={n}");
            });
        }
    }

    [Fact]
    public async Task Deletion_of_any_single_entry_is_detected_at_that_entry()
    {
        foreach (var (a, b, _) in Draw())
        {
            await RunAsync(a, async (t, log, n) =>
            {
                var k = b % n;
                await t.TamperAsync($"DELETE FROM audit_entry WHERE idx = {k};");
                var status = await log.VerifyAsync(CancellationToken.None);
                AssertFailedAt(status, k, $"delete n={n}");
            });
        }
    }

    [Fact]
    public async Task Reordering_two_entries_is_detected_at_the_earlier_one()
    {
        foreach (var (a, b, c) in Draw())
        {
            await RunAsync(a, async (t, log, n) =>
            {
                var i = b % (n - 1);
                var j = i + 1 + (c % (n - 1 - i));
                var rows = await t.RawRowsAsync();
                static string Set(string[] x) =>
                    $"at_utc='{x[0]}', user_id='{x[1]}', action='{x[2]}', subject='{x[3]}', detail='{x[4]}', prev_hash='{x[5]}', hash='{x[6]}'";
                await t.TamperAsync(
                    $"UPDATE audit_entry SET {Set(rows[j].Cols)} WHERE idx = {i};",
                    $"UPDATE audit_entry SET {Set(rows[i].Cols)} WHERE idx = {j};");
                var status = await log.VerifyAsync(CancellationToken.None);
                AssertFailedAt(status, i, $"swap {i}<->{j} n={n}");
            });
        }
    }

    [Fact]
    public async Task Truncation_of_the_tail_is_detected_at_the_first_missing_entry()
    {
        foreach (var (a, b, _) in Draw())
        {
            await RunAsync(a, async (t, log, n) =>
            {
                var cut = 1 + (b % n);
                await t.TamperAsync($"DELETE FROM audit_entry WHERE idx >= {n - cut};");
                var status = await log.VerifyAsync(CancellationToken.None);
                AssertFailedAt(status, n - cut, $"truncate {cut} n={n}");
            });
        }
    }

    [Fact]
    public async Task Untouched_random_chains_always_verify()
    {
        foreach (var (a, _, _) in Draw())
        {
            await RunAsync(a, async (_, log, n) =>
            {
                var status = await log.VerifyAsync(CancellationToken.None);
                Assert.True(status.IsOk, status.Reason);
                Assert.Equal(n, status.EntryCount);
            });
        }
    }

    private static IEnumerable<(byte A, byte B, byte C)> Draw() =>
        Gen.Sample(Gen.Three(ArbMap.Default.GeneratorFor<byte>()), numberOfSamples: Cases, size: 100).Select(t => (t.Item1, t.Item2, t.Item3));

    private static void AssertFailedAt(AuditStatus status, long expected, string label)
    {
        Assert.False(status.IsOk, label);
        Assert.True(status.FirstBadIndex == expected, $"{label}: expected {expected}, got {status.FirstBadIndex} ({status.Reason})");
    }

    private static async Task RunAsync(byte lengthSeed, Func<TempAudit, AuditLog, int, Task> body)
    {
        var n = 2 + (lengthSeed % 24);
        using var t = new TempAudit();
        using var log = await t.OpenWithEntriesAsync(n);
        await body(t, log, n);
    }
}

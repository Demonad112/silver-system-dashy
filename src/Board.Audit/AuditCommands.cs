using Board.Core.Security;
using Board.Store;

namespace Board.Audit;

/// <summary>
/// <c>audit verify [--db path] [--anchor file]</c> and <c>audit anchor --out file [--db path]</c>.
/// Exit codes: 0 ok, 1 chain failed verification, 2 usage or I/O error.
/// </summary>
public static class AuditCommands
{
    public const string Usage = "usage: audit verify [--db <path>] [--anchor <file>] | audit anchor --out <file> [--db <path>]";

    /// <param name="args">Arguments after the <c>audit</c> verb.</param>
    public static async Task<int> RunAsync(string[] args, AuditCliEnvironment env, TextWriter output, TextWriter error, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(env);
        if (args.Length == 0 || args[0] is not ("verify" or "anchor"))
        {
            await error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        var verb = args[0];
        var options = ParseOptions(args.AsSpan(1).ToArray());
        if (options is null)
        {
            await error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        var db = options.GetValueOrDefault("--db") ?? env.DefaultDbPath;
        var anchorFile = options.GetValueOrDefault("--anchor");
        var outFile = options.GetValueOrDefault("--out");
        if ((verb == "anchor" && outFile is null) || (verb == "verify" && outFile is not null))
        {
            await error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        if (!File.Exists(db))
        {
            // verify/anchor are read-only: never create an empty log (and keys) where none exists.
            await error.WriteLineAsync($"audit {verb} failed: no audit database at {db}").ConfigureAwait(false);
            return 2;
        }

        try
        {
            using var log = await AuditLog.OpenAsync(db, env.DbKeyFor(db), env.HmacKeyFor(db), env.Clock, ct).ConfigureAwait(false);
            if (verb == "anchor")
            {
                var anchor = await log.ExportAnchorAsync(outFile!, ct).ConfigureAwait(false);
                await output.WriteLineAsync($"anchor written: count={anchor.Count} hash={anchor.Hash} timestamp={anchor.Timestamp:O}").ConfigureAwait(false);
                return 0;
            }

            var status = anchorFile is null
                ? await log.VerifyAsync(ct).ConfigureAwait(false)
                : await log.VerifyAgainstAnchorAsync(anchorFile, ct).ConfigureAwait(false);
            if (status.IsOk)
            {
                await output.WriteLineAsync($"OK: {status.EntryCount} entries verified.").ConfigureAwait(false);
                return 0;
            }

            await output.WriteLineAsync($"FAILED at entry {status.FirstBadIndex}: {status.Reason}").ConfigureAwait(false);
            return 1;
        }
        catch (Exception ex) when (ex is IOException or AuditWriteException or FormatException or StoreAccessException or KeyUnavailableException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            await error.WriteLineAsync($"audit {verb} failed: {ex.Message}").ConfigureAwait(false);
            return 2;
        }
    }

    private static Dictionary<string, string>? ParseOptions(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (args[i] is not ("--db" or "--anchor" or "--out") || i + 1 >= args.Length)
            {
                return null;
            }

            map[args[i]] = args[i + 1];
        }

        return map;
    }
}

using System.Globalization;
using System.Security;
using System.Text;
using Board.Core.Calls;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace Board.Collectors.Calls.Tests;

/// <summary>
/// Plan acceptance "XML importer is idempotent (re-import = no dupes)" as a property: for any set of calls, written
/// in any of the ways a phone writes numbers, with duplicates and in any order, importing produces exactly one event id
/// per distinct (number, start, direction), and importing again yields the same ids.
/// </summary>
public class IdempotencyPropertyTests
{
    private static readonly string[] Formats = ["{0}{1}{2}", "({0}) {1}-{2}", "+1{0}{1}{2}", "1-{0}-{1}-{2}", "{0}.{1}.{2}"];

    private static Gen<(int Line, int Start, int Type, int Duration)> CallGen =>
        from line in Gen.Choose(100, 199)
        from start in Gen.Choose(0, 5000)
        from type in Gen.Choose(1, 7)
        from duration in Gen.Choose(0, 4000)
        select (line, start, type, duration);

    private static Arbitrary<(List<(int Line, int Start, int Type, int Duration)> Calls, int Seed)> Batches =>
        Arb.From(
            from calls in Gen.ListOf(CallGen).Select(l => l.ToList())
            from seed in Gen.Choose(0, int.MaxValue - 1)
            select (calls, seed));

    [Property(MaxTest = 60)]
    public Property Reimport_yields_one_event_per_distinct_call() => Prop.ForAll(Batches, batch =>
    {
        var factory = Fixtures.Factory(new Board.Platform.Secrets.InMemorySecretStore());
        var rng = new Random(batch.Seed);
        var baseMs = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        // Same calls twice (a second backup repeats the log), each written in a random number format, shuffled.
        var written = batch.Calls.Concat(batch.Calls)
            .Select(c => (c, Format: Formats[rng.Next(Formats.Length)]))
            .OrderBy(_ => rng.Next())
            .ToList();
        var xml = new StringBuilder("<calls count=\"x\">");
        foreach (var (c, format) in written)
        {
            var number = string.Format(CultureInfo.InvariantCulture, format, "403", "555", "0" + c.Line.ToString(CultureInfo.InvariantCulture));
            xml.Append(CultureInfo.InvariantCulture, $"<call number=\"{SecurityElement.Escape(number)}\" date=\"{baseMs + (c.Start * 60_000L)}\" duration=\"{c.Duration}\" type=\"{c.Type}\" contact_name=\"x\" extra_{rng.Next(3)}=\"y\" />");
        }

        xml.Append("</calls>");
        IReadOnlyList<string> Import()
        {
            using var s = new MemoryStream(Encoding.UTF8.GetBytes(xml.ToString()));
            return SmsBackupXmlReader.Read(s).Calls.Select(c => factory.FromImport(c).Event.Id).ToList();
        }

        var first = Import();
        var second = Import();
        var distinct = batch.Calls.Select(c => (c.Line, c.Start, Direction: c.Type is >= 1 and <= 6 ? c.Type : 0)).Distinct().Count();
        return first.Count == written.Count
            && first.Distinct().Count() == distinct
            && first.ToHashSet().SetEquals(second);
    });
}

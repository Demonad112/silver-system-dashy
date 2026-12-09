using System.Globalization;
using System.Text;
using Board.Core.Events;
using Board.Rules.Model;

namespace Board.Web.Rendering;

/// <summary>
/// Minimal HTML writer. Every dynamic value goes through <see cref="Text"/> or <see cref="Attr"/>,
/// which HTML-encode it; only literal markup written in this assembly uses <see cref="Raw"/>.
/// Output uses LF line endings so snapshots match on every OS.
/// </summary>
internal sealed class Html
{
    private readonly StringBuilder sb = new();

    public Html Raw(string markup)
    {
        sb.Append(markup);
        return this;
    }

    public Html Line(string markup)
    {
        sb.Append(markup).Append('\n');
        return this;
    }

    public Html Text(string? value)
    {
        sb.Append(Enc(value));
        return this;
    }

    public Html Attr(string name, string? value)
    {
        sb.Append(' ').Append(name).Append("=\"").Append(Enc(value)).Append('"');
        return this;
    }

    public override string ToString() => sb.ToString();

    /// <summary>Encodes the five HTML-significant characters. Pages are UTF-8, so nothing else needs escaping.</summary>
    public static string Enc(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length + 16);
        foreach (var ch in value)
        {
            _ = ch switch
            {
                '&' => sb.Append("&amp;"),
                '<' => sb.Append("&lt;"),
                '>' => sb.Append("&gt;"),
                '"' => sb.Append("&quot;"),
                '\'' => sb.Append("&#39;"),
                _ => sb.Append(ch),
            };
        }

        return sb.ToString();
    }

    public static string UrlSegment(string value) => Uri.EscapeDataString(value);

    /// <summary>Level badge: text label + shape glyph, so red/amber never rely on colour alone.</summary>
    public static string Badge(Level level) => level switch
    {
        Level.Red => "<span class=\"lvl lvl-red\"><span aria-hidden=\"true\">▲</span> RED</span>",
        Level.Amber => "<span class=\"lvl lvl-amber\"><span aria-hidden=\"true\">◆</span> AMBER</span>",
        Level.Info => "<span class=\"lvl lvl-info\"><span aria-hidden=\"true\">●</span> INFO</span>",
        _ => "<span class=\"lvl lvl-noise\"><span aria-hidden=\"true\">○</span> QUIET</span>",
    };

    public static string SourceLabel(Source source) => source switch
    {
        Source.Mail => "Mail",
        Source.Datto => "Datto",
        Source.ConnectWise => "ConnectWise",
        Source.Call => "Call",
        _ => "Manual",
    };

    public static string Time(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture);

    public static string IsoTime(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}

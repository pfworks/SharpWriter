using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using SharpWriter.Model;

namespace pathfinder;

/// <summary>
/// Foundry's descriptions, which are HTML with its "enrichers" in them, as the
/// words a book would print: paragraphs of spans, bold and italic where the
/// HTML had them. A link to another entry becomes its label; a damage roll its
/// dice and type ("2d6 fire"); a check its DC ("DC 20 basic Reflex"); an area
/// its size ("30-foot emanation"); an inline roll its dice; an action glyph
/// the letters #Writer uses (◆ ◇ ⤾).
/// </summary>
internal static class Html
{
    // ---- enrichers ------------------------------------------------------

    /// <summary>The enrichers in a description replaced by their words.</summary>
    public static string Enrich(string html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var text = ActionGlyphs.Replace(html, m => Glyph(m.Groups[1].Value));
        text = InlineRolls.Replace(text, m => m.Groups[3].Success ? m.Groups[3].Value : RollText(m.Groups[1].Value));

        var sb = new StringBuilder();
        var at = 0;
        while (at < text.Length)
        {
            var start = text.IndexOf('@', at);
            if (start < 0) { sb.Append(text, at, text.Length - at); break; }
            var name = Regex.Match(text[(start + 1)..], @"^([A-Za-z]+)\[");
            if (!name.Success) { sb.Append(text, at, start - at + 1); at = start + 1; continue; }

            // The bracketed argument, brackets inside it balanced; then an optional {label}.
            var open = start + 1 + name.Groups[1].Length;
            var depth = 0;
            var close = -1;
            for (var k = open; k < text.Length; k++)
            {
                if (text[k] == '[') depth++;
                else if (text[k] == ']' && --depth == 0) { close = k; break; }
            }
            if (close < 0) { sb.Append(text, at, text.Length - at); break; }
            var argument = text[(open + 1)..close];
            string? label = null;
            var end = close + 1;
            if (end < text.Length && text[end] == '{')
            {
                var shut = text.IndexOf('}', end);
                if (shut > 0) { label = text[(end + 1)..shut]; end = shut + 1; }
            }

            sb.Append(text, at, start - at);
            sb.Append(EnricherText(name.Groups[1].Value, argument, label));
            at = end;
        }
        return sb.ToString();
    }

    private static readonly Regex ActionGlyphs = new(@"<span class=""action-glyph"">\s*([^<]*?)\s*</span>", RegexOptions.Compiled);
    private static readonly Regex InlineRolls = new(@"\[\[/(?:r|br|gmr|roll|publicroll)\s+(.*?)\]\](\{([^}]*)\})?", RegexOptions.Compiled);

    /// <summary>A glyph's letter or number as #Writer's action symbols.</summary>
    public static string Glyph(string code) => code.Trim().ToUpperInvariant() switch
    {
        "1" or "A" => StatBlockContent.ActionGlyph(1),
        "2" or "D" => StatBlockContent.ActionGlyph(2),
        "3" or "T" => StatBlockContent.ActionGlyph(3),
        "R" => StatBlockContent.ActionGlyph(-1),
        "F" => StatBlockContent.ActionGlyph(0),
        _ => code,
    };

    private static string RollText(string formula)
    {
        var hash = formula.IndexOf('#');
        if (hash >= 0) formula = formula[..hash];
        return DamageText(formula.Trim().Trim('{', '}'));
    }

    private static string EnricherText(string name, string argument, string? label)
    {
        if (label != null && name is not ("Localize" or "Embed")) return label;
        switch (name)
        {
            case "UUID":
            case "Compendium":
            {
                // The last part of a link to an entry is its name, unless it is an id.
                var last = argument.Split('.').Last();
                return Regex.IsMatch(last, @"^[A-Za-z0-9]{16}$") && last.Any(char.IsDigit) ? "" : last.Replace('-', ' ');
            }
            case "Damage":
                return DamageText(argument.Split('|')[0]);
            case "Check":
                return CheckText(argument);
            case "Template":
                return TemplateText(argument);
            case "Localize":
            case "Embed":
                return "";
            default:
                return label ?? "";
        }
    }

    /// <summary>"(2d6+4)[fire],1d6[persistent,acid]" as "2d6+4 fire plus 1d6 persistent acid".</summary>
    public static string DamageText(string formula)
    {
        var parts = new List<string>();
        var depth = 0;
        var from = 0;
        for (var k = 0; k <= formula.Length; k++)
        {
            if (k == formula.Length || (formula[k] == ',' && depth == 0))
            {
                parts.Add(formula[from..k]);
                from = k + 1;
                continue;
            }
            if (formula[k] is '[' or '(' or '{') depth++;
            else if (formula[k] is ']' or ')' or '}') depth--;
        }
        return string.Join(" plus ", parts.Select(OneDamage).Where(p => p.Length > 0));

        static string OneDamage(string part)
        {
            var m = Regex.Match(part.Trim(), @"^(.*?)\[([^\[\]]*)\]$");
            var (dice, types) = m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : (part, "");
            dice = dice.Trim().TrimStart('(').TrimEnd(')').Replace("(", "").Replace(")", "").Replace("[", "").Replace("]", "").Replace("{", "").Replace("}", "");
            var words = string.Join(" ", types.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0));
            return (dice + (words.Length > 0 ? " " + words : "")).Trim();
        }
    }

    /// <summary>"reflex|dc:20|basic", "type:reflex|dc:20|basic:true" as "DC 20 basic Reflex".</summary>
    private static string CheckText(string argument)
    {
        var parts = argument.Split('|').Select(p => p.Trim()).ToList();
        string? type = null, dc = null;
        var basic = false;
        foreach (var part in parts)
        {
            var colon = part.IndexOf(':');
            var (key, value) = colon < 0 ? (part, "") : (part[..colon], part[(colon + 1)..]);
            if (colon < 0 && type == null && key != "basic") type = key;
            else if (key == "type") type = value;
            else if (key == "dc") dc = value;
            else if (key == "basic") basic = value is "" or "true";
        }
        var name = Title((type ?? "").Replace('-', ' '));
        if (name == "Flat") name = "flat check";
        var dcText = dc != null && Regex.IsMatch(dc, @"^\d+$") ? $"DC {dc} " : "";
        return (dcText + (basic ? "basic " : "") + name).Trim();
    }

    /// <summary>"emanation|distance:30", "type:burst|distance:20" as "30-foot emanation".</summary>
    private static string TemplateText(string argument)
    {
        string? type = null, distance = null;
        foreach (var part in argument.Split('|').Select(p => p.Trim()))
        {
            var colon = part.IndexOf(':');
            if (colon < 0) type ??= part;
            else if (part[..colon] == "type") type = part[(colon + 1)..];
            else if (part[..colon] == "distance") distance = part[(colon + 1)..];
        }
        return distance != null ? $"{distance}-foot {type}" : type ?? "";
    }

    public static string Title(string text) =>
        string.Join(" ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));

    // ---- HTML -----------------------------------------------------------

    private static readonly Regex Tag = new(@"<(/?)([a-zA-Z0-9]+)([^>]*)>", RegexOptions.Compiled);

    /// <summary>
    /// The HTML's paragraphs, enriched first, each its spans: a block element
    /// starts one, a list item gets a bullet, table cells are joined by bars.
    /// </summary>
    public static List<List<StatSpan>> Read(string html) => ParagraphsOf(Enrich(html ?? ""));

    private static List<List<StatSpan>> ParagraphsOf(string enriched)
    {
        var paragraphs = new List<List<StatSpan>>();
        var current = new List<StatSpan>();
        var (bold, italic) = (0, 0);
        var cellsInRow = 0;

        void Flush()
        {
            var trimmed = Trim(current);
            if (trimmed.Count > 0) paragraphs.Add(trimmed);
            current = new List<StatSpan>();
        }
        void Text(string raw)
        {
            var text = Regex.Replace(WebUtility.HtmlDecode(raw), @"\s+", " ");
            if (text.Length == 0) return;
            if (current.Count > 0 && current[^1].Bold == bold > 0 && current[^1].Italic == italic > 0)
                current[^1] = current[^1] with { Text = current[^1].Text + text };
            else current.Add(new StatSpan(text, bold > 0, italic > 0));
        }

        var at = 0;
        foreach (Match m in Tag.Matches(enriched))
        {
            Text(enriched[at..m.Index]);
            at = m.Index + m.Length;
            var closing = m.Groups[1].Value == "/";
            switch (m.Groups[2].Value.ToLowerInvariant())
            {
                case "strong" or "b": bold = Math.Max(0, bold + (closing ? -1 : 1)); break;
                case "em" or "i": italic = Math.Max(0, italic + (closing ? -1 : 1)); break;
                case "p" or "div" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "ul" or "ol" or "table" or "blockquote" or "section" or "hr" or "br":
                    Flush();
                    break;
                case "li":
                    Flush();
                    if (!closing) current.Add(new StatSpan("• "));
                    break;
                case "tr":
                    Flush();
                    cellsInRow = 0;
                    break;
                case "td" or "th":
                    if (!closing && cellsInRow++ > 0) Text(" | ");
                    break;
            }
        }
        Text(enriched[at..]);
        Flush();
        return paragraphs;
    }

    /// <summary>All of a description on one line: its paragraphs joined by spaces.</summary>
    public static List<StatSpan> Inline(string html)
    {
        var spans = new List<StatSpan>();
        foreach (var paragraph in Read(html))
        {
            if (spans.Count > 0) spans.Add(new StatSpan(" "));
            spans.AddRange(paragraph);
        }
        return Merge(spans);
    }

    /// <summary>Spans with the space at each end of the paragraph taken off, and empty ones gone.</summary>
    private static List<StatSpan> Trim(List<StatSpan> spans)
    {
        var list = spans.Where(s => s.Text.Length > 0).ToList();
        while (list.Count > 0 && list[0].Text.Trim().Length == 0) list.RemoveAt(0);
        while (list.Count > 0 && list[^1].Text.Trim().Length == 0) list.RemoveAt(list.Count - 1);
        if (list.Count == 0) return list;
        list[0] = list[0] with { Text = list[0].Text.TrimStart() };
        list[^1] = list[^1] with { Text = list[^1].Text.TrimEnd() };
        return Merge(list);
    }

    /// <summary>Neighbouring spans of one look run together.</summary>
    public static List<StatSpan> Merge(IEnumerable<StatSpan> spans)
    {
        var list = new List<StatSpan>();
        foreach (var span in spans)
        {
            if (span.Text.Length == 0) continue;
            if (list.Count > 0 && list[^1].Bold == span.Bold && list[^1].Italic == span.Italic)
                list[^1] = list[^1] with { Text = Regex.Replace(list[^1].Text + span.Text, @" {2,}", " ") };
            else list.Add(span);
        }
        return list;
    }
}

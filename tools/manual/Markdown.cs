using System.Text;
using System.Text.RegularExpressions;

namespace manual;

/// <summary>
/// The manual's source, read as blocks. A small dialect of Markdown:
/// <list type="bullet">
/// <item><c># Chapter</c>, <c>## Section</c>, <c>### Topic</c>; <c>{#id}</c> at the end names one for <c>@ref(id)</c>.</item>
/// <item>Paragraphs; <c>- </c> bullets and <c>1. </c> numbers, two spaces in a level; <c>| tables |</c>.</item>
/// <item><c>![Caption](shot:name)</c> a screenshot, <c>![Caption](shot:name 60%)</c> narrower.</item>
/// <item><c>&gt; Tip:</c> lines make a boxed note; <c>```</c> fences a block of code.</item>
/// <item><c>@name argument</c> on a line of its own: a table made from the app (see <see cref="ManualPdf"/>).</item>
/// </list>
/// Inline: <c>**bold**</c>, <c>*italic*</c>, <c>`code`</c>, <c>[[Ctrl+S]]</c> a key, <c>@ref(id)</c> a cross-reference.
/// </summary>
static class Markdown
{
    public abstract record Block;
    public sealed record Heading(int Level, string Text, string Id) : Block;
    public sealed record Para(string Text) : Block;
    public sealed record ListBlock(bool Ordered, IReadOnlyList<(int Depth, string Text)> Items) : Block;
    public sealed record Table(IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows) : Block;
    public sealed record Image(string Shot, string Caption, float WidthShare) : Block;
    public sealed record Callout(string Text) : Block;
    public sealed record Code(string Text) : Block;
    public sealed record Directive(string Name, string Argument) : Block;

    static readonly Regex HeadingLine = new(@"^(#{1,3})\s+(.*?)(?:\s*\{#([\w-]+)\})?\s*$");
    static readonly Regex ImageLine = new(@"^!\[(.*)\]\(shot:([\w-]+)(?:\s+(\d+)%)?\)\s*$");
    static readonly Regex Bullet = new(@"^(\s*)-\s+(.*)$");
    static readonly Regex Number = new(@"^(\s*)\d+\.\s+(.*)$");

    public static List<Block> Parse(string source)
    {
        var lines = source.Replace("\r\n", "\n").Split('\n');
        var blocks = new List<Block>();
        var paragraph = new StringBuilder();
        // Explicit {#ids} are reserved first, so a heading slugged automatically
        // never takes one that @ref points at further on.
        var ids = new HashSet<string>();
        var reserved = Regex.Matches(source, @"\{#([\w-]+)\}\s*$", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToHashSet();

        void Flush()
        {
            if (paragraph.Length == 0) return;
            blocks.Add(new Para(paragraph.ToString().Trim()));
            paragraph.Clear();
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (trimmed.Length == 0 || trimmed.StartsWith("<!--")) { Flush(); if (trimmed.StartsWith("<!--")) while (!lines[i].Contains("-->")) i++; continue; }

            if (HeadingLine.Match(line) is { Success: true } h)
            {
                Flush();
                var text = h.Groups[2].Value;
                var id = h.Groups[3].Success ? h.Groups[3].Value : Slug(text);

                // Ids must be unique, or a link lands on the wrong heading:
                // "Editing" in an appendix is not the Editing chapter.
                var unique = id;
                if (h.Groups[3].Success) ids.Add(unique);
                else for (var n = 2; reserved.Contains(unique) || !ids.Add(unique); n++) unique = $"{id}-{n}";
                blocks.Add(new Heading(h.Groups[1].Length, text, unique));
                continue;
            }

            if (ImageLine.Match(trimmed) is { Success: true } img)
            {
                Flush();
                var share = img.Groups[3].Success ? int.Parse(img.Groups[3].Value) / 100f : 1f;
                blocks.Add(new Image(img.Groups[2].Value, img.Groups[1].Value, share));
                continue;
            }

            if (trimmed.StartsWith("```"))
            {
                Flush();
                var code = new StringBuilder();
                for (i++; i < lines.Length && !lines[i].Trim().StartsWith("```"); i++) code.AppendLine(lines[i]);
                blocks.Add(new Code(code.ToString().TrimEnd()));
                continue;
            }

            if (trimmed.StartsWith(">"))
            {
                Flush();
                var text = new StringBuilder();
                for (; i < lines.Length && lines[i].Trim().StartsWith(">"); i++)
                    text.Append(' ').Append(lines[i].Trim()[1..].Trim());
                i--;
                blocks.Add(new Callout(text.ToString().Trim()));
                continue;
            }

            if (trimmed.StartsWith("|"))
            {
                Flush();
                var rows = new List<IReadOnlyList<string>>();
                for (; i < lines.Length && lines[i].Trim().StartsWith("|"); i++)
                {
                    var cells = SplitRow(lines[i].Trim());
                    if (cells.All(c => Regex.IsMatch(c, @"^:?-{2,}:?$"))) continue;   // the |---| line
                    rows.Add(cells);
                }
                i--;
                blocks.Add(new Table(rows[0], rows.Skip(1).ToList()));
                continue;
            }

            if (Bullet.IsMatch(line) || Number.IsMatch(line))
            {
                Flush();
                var ordered = !Bullet.IsMatch(line);
                var items = new List<(int, string)>();
                for (; i < lines.Length; i++)
                {
                    var m = Bullet.Match(lines[i]);
                    if (!m.Success) m = Number.Match(lines[i]);
                    if (m.Success) { items.Add((m.Groups[1].Value.Length / 2, m.Groups[2].Value.Trim())); continue; }

                    // A line indented under an item carries it on.
                    if (lines[i].StartsWith("  ") && lines[i].Trim().Length > 0 && items.Count > 0)
                    {
                        var (depth, text) = items[^1];
                        items[^1] = (depth, text + " " + lines[i].Trim());
                        continue;
                    }
                    break;
                }
                i--;
                blocks.Add(new ListBlock(ordered, items));
                continue;
            }

            if (trimmed.StartsWith("@") && !trimmed.StartsWith("@ref("))
            {
                Flush();
                var space = trimmed.IndexOf(' ');
                blocks.Add(space < 0 ? new Directive(trimmed[1..], "") : new Directive(trimmed[1..space], trimmed[(space + 1)..].Trim()));
                continue;
            }

            paragraph.Append(' ').Append(trimmed);
        }

        Flush();
        return blocks;
    }

    static List<string> SplitRow(string row)
    {
        // Split on | not inside `code` (a regex's | must survive).
        var cells = new List<string>();
        var cell = new StringBuilder();
        var inCode = false;
        foreach (var c in row.Trim('|'))
        {
            if (c == '`') inCode = !inCode;
            if (c == '|' && !inCode) { cells.Add(cell.ToString().Trim()); cell.Clear(); continue; }
            cell.Append(c);
        }
        cells.Add(cell.ToString().Trim());
        return cells;
    }

    public static string Slug(string text) =>
        Regex.Replace(Regex.Replace(text.ToLowerInvariant(), @"[^a-z0-9]+", "-"), "^-|-$", "");
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SharpWriter.Model;

namespace SharpWriter.Import;

/// <summary>
/// Markdown read into a document: CommonMark's blocks and inlines, with
/// GitHub's tables, strikethrough and footnotes, maths in dollars, and YAML
/// front matter as the properties. Headings are Heading 1 to 3 (a lone # over
/// ## headings is the Title, as #Writer writes one); quotes are the Quote
/// style; code is in a fixed-width font; links keep their text; pictures are
/// read from beside the file. HTML is dropped but for &lt;u&gt;, &lt;sup&gt;, &lt;sub&gt; and &lt;br&gt;.
/// </summary>
public static class MarkdownImporter
{
    public const string CodeFont = MarkdownWriter.CodeFont;

    /// <summary>Whether a file name is Markdown's.</summary>
    public static bool IsMarkdownPath(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown" or ".mdown" or ".mkd";

    public static TextDocument Read(string text, string? directory = null, PageSetup? page = null, CharacterFormat? body = null) =>
        new Reader(text.Replace("\r\n", "\n").Replace('\r', '\n'), directory, body ?? CharacterFormat.Default).Read(page);

    // ========================================
    // BLOCKS
    // ========================================

    private enum Kind { Paragraph, Heading, Quote, Item, Code, Math, Table }

    private sealed record Block(Kind Kind, string Text, int Level = 0, ListKind List = ListKind.None, List<string[]>? Rows = null);

    private sealed class Reader
    {
        private readonly string[] _lines;
        private readonly string? _directory;
        private readonly CharacterFormat _body;
        private readonly StyleSheet _styles;
        private readonly Dictionary<string, string> _footnotes = new(StringComparer.OrdinalIgnoreCase);
        private DocumentProperties _properties = DocumentProperties.Empty;

        public Reader(string text, string? directory, CharacterFormat body)
        {
            _lines = text.Split('\n');
            _directory = directory;
            _body = body;
            _styles = StyleSheet.CreateDefault(body);
        }

        private static readonly Regex Atx = new(@"^ {0,3}(#{1,6})(?:[ \t]+(.*?))?(?:[ \t]+#+)?[ \t]*$");
        private static readonly Regex Thematic = new(@"^ {0,3}([-*_])(?:[ \t]*\1){2,}[ \t]*$");
        private static readonly Regex ListItem = new(@"^( *)([-*+]|\d{1,9}[.)])(?:[ \t]+(.*))?$");
        private static readonly Regex Fence = new(@"^ {0,3}(`{3,}|~{3,})");
        private static readonly Regex TableDelimiter = new(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$");
        private static readonly Regex Footnote = new(@"^\[\^([^\]]+)\]:\s*(.*)$");

        public TextDocument Read(PageSetup? page)
        {
            var blocks = Blocks();

            // A single # over ## headings is the title, as #Writer writes one.
            var headings = blocks.Where(b => b.Kind == Kind.Heading).ToList();
            var titled = headings.Count(h => h.Level == 1) == 1 && headings[0].Level == 1 && headings.Skip(1).Any(h => h.Level >= 2);

            var paragraphs = new List<Paragraph>();
            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                switch (block.Kind)
                {
                    case Kind.Heading:
                        var level = titled ? block.Level - 1 : block.Level;
                        paragraphs.Add(Styled(level <= 0 ? "Title" : "Heading " + Math.Min(9, level), block.Text));
                        break;
                    case Kind.Quote:
                        paragraphs.Add(Styled("Quote", block.Text));
                        break;
                    case Kind.Item:
                        paragraphs.Add(Styled(StyleSheet.NormalStyle, block.Text, f => f with { List = block.List, ListLevel = Math.Min(8, block.Level) }));
                        break;
                    case Kind.Code:
                        var code = _body with { FontFamily = CodeFont };
                        paragraphs.Add(new Paragraph(block.Text.Length == 0 ? new List<Run>() : new List<Run> { new(block.Text.Replace('\n', TextDocument.LineBreak), code) },
                                                     StyleSheet.ApplyTo(ParagraphFormat.Default, _styles.Get(StyleSheet.NormalStyle))));
                        break;
                    case Kind.Math:
                        paragraphs.Add(new Paragraph(new List<Run> { Run.ForEquation(new EquationContent { Latex = block.Text.Trim(), Display = true }, _body) },
                                                     ParagraphFormat.Default with { Alignment = ParagraphAlignment.Center }));
                        break;
                    case Kind.Table:
                        Table(block.Rows!, paragraphs, last: i == blocks.Count - 1);
                        break;
                    default:
                        paragraphs.Add(Styled(StyleSheet.NormalStyle, block.Text));
                        break;
                }
            }

            var document = new TextDocument(paragraphs.Count == 0 ? new[] { new Paragraph("", _body) } : paragraphs) { Styles = _styles, Properties = _properties };
            if (page != null) document.PageSetup = page;
            Hyperlinks.ResolvePlaces(document);   // [text](#anchor): to the heading the anchor is
            return document;
        }

        private Paragraph Styled(string style, string text, Func<ParagraphFormat, ParagraphFormat>? format = null)
        {
            var definition = _styles.Get(style);
            var paragraphFormat = StyleSheet.ApplyTo(ParagraphFormat.Default, definition);
            return new Paragraph(Inline(text, definition.Character), format?.Invoke(paragraphFormat) ?? paragraphFormat);
        }

        /// <summary>The blocks, in order; front matter read into the properties, footnote definitions set aside.</summary>
        private List<Block> Blocks()
        {
            var blocks = new List<Block>();
            var paragraph = new List<string>();
            var listIndents = new List<int>();
            var i = 0;

            void EndParagraph()
            {
                if (paragraph.Count > 0) blocks.Add(new Block(Kind.Paragraph, Join(paragraph)));
                paragraph.Clear();
            }

            if (_lines.Length > 0 && _lines[0].Trim() == "---")
            {
                var end = Array.FindIndex(_lines, 1, l => l.Trim() is "---" or "...");
                if (end > 0)
                {
                    FrontMatter(_lines[1..end]);
                    i = end + 1;
                }
            }

            for (; i < _lines.Length; i++)
            {
                var line = _lines[i];
                if (line.Trim().Length == 0)
                {
                    EndParagraph();
                    continue;
                }

                // A fence: everything to its close is code, as it is.
                if (Fence.Match(line) is { Success: true } fence)
                {
                    EndParagraph();
                    var marker = fence.Groups[1].Value;
                    var code = new List<string>();
                    for (i++; i < _lines.Length && !_lines[i].TrimStart().StartsWith(marker[..3]); i++) code.Add(_lines[i]);
                    blocks.Add(new Block(Kind.Code, string.Join("\n", code)));
                    continue;
                }

                // Display maths, between $$ lines (or on one).
                if (line.Trim().StartsWith("$$"))
                {
                    EndParagraph();
                    var rest = line.Trim()[2..];
                    if (rest.EndsWith("$$") && rest.Length >= 2) { blocks.Add(new Block(Kind.Math, rest[..^2])); continue; }
                    var maths = new List<string> { rest };
                    for (i++; i < _lines.Length && !_lines[i].TrimEnd().EndsWith("$$"); i++) maths.Add(_lines[i]);
                    if (i < _lines.Length) maths.Add(_lines[i].TrimEnd()[..^2]);
                    blocks.Add(new Block(Kind.Math, string.Join("\n", maths).Trim()));
                    continue;
                }

                if (Atx.Match(line) is { Success: true } atx)
                {
                    EndParagraph();
                    listIndents.Clear();
                    blocks.Add(new Block(Kind.Heading, atx.Groups[2].Value.Trim(), atx.Groups[1].Length));
                    continue;
                }

                // A setext heading: the paragraph above a line of = or -.
                if (paragraph.Count > 0 && Regex.IsMatch(line, @"^ {0,3}(=+|-+)[ \t]*$"))
                {
                    blocks.Add(new Block(Kind.Heading, Join(paragraph), line.Trim()[0] == '=' ? 1 : 2));
                    paragraph.Clear();
                    continue;
                }

                if (Thematic.IsMatch(line))
                {
                    EndParagraph();
                    listIndents.Clear();
                    continue;
                }

                if (Footnote.Match(line) is { Success: true } note)
                {
                    EndParagraph();
                    var definition = new List<string> { note.Groups[2].Value };
                    while (i + 1 < _lines.Length && (_lines[i + 1].StartsWith("    ") || _lines[i + 1].Trim().Length == 0 && i + 2 < _lines.Length && _lines[i + 2].StartsWith("    ")))
                    {
                        i++;
                        definition.Add(_lines[i].Trim().Length == 0 ? "" : _lines[i][4..]);
                    }
                    _footnotes[note.Groups[1].Value] = string.Join("\n", definition);
                    continue;
                }

                if (Regex.Match(line, @"^ {0,3}>[ ]?(.*)$") is { Success: true } quote)
                {
                    EndParagraph();
                    var quoted = new List<string> { quote.Groups[1].Value };
                    while (i + 1 < _lines.Length && Regex.Match(_lines[i + 1], @"^ {0,3}>[ ]?(.*)$") is { Success: true } more)
                    {
                        i++;
                        if (more.Groups[1].Value.Trim().Length == 0) { blocks.Add(new Block(Kind.Quote, Join(quoted))); quoted.Clear(); }
                        else quoted.Add(more.Groups[1].Value.TrimStart('>', ' '));
                    }
                    if (quoted.Count > 0) blocks.Add(new Block(Kind.Quote, Join(quoted)));
                    continue;
                }

                // A table: a row of pipes, then a row of dashes.
                if (line.Contains('|') && i + 1 < _lines.Length && TableDelimiter.IsMatch(_lines[i + 1]) && _lines[i + 1].Contains('-'))
                {
                    EndParagraph();
                    var rows = new List<string[]> { Cells(line) };
                    for (i += 2; i < _lines.Length && _lines[i].Trim().Length > 0 && _lines[i].Contains('|'); i++) rows.Add(Cells(_lines[i]));
                    i--;
                    blocks.Add(new Block(Kind.Table, "", Rows: rows));
                    continue;
                }

                if (ListItem.Match(line) is { Success: true } item && (paragraph.Count == 0 || listIndents.Count > 0 || item.Groups[1].Length == 0))
                {
                    EndParagraph();
                    var indent = item.Groups[1].Length;

                    // An indented item with no list above it in sight: its depth from its indent, four spaces a level, as #Writer writes one.
                    if (listIndents.Count == 0) for (var v = 0; v < indent / 4; v++) listIndents.Add(v * 4);
                    while (listIndents.Count > 0 && listIndents[^1] >= indent) listIndents.RemoveAt(listIndents.Count - 1);
                    var level = listIndents.Count;
                    listIndents.Add(indent);
                    var kind = char.IsDigit(item.Groups[2].Value[0]) ? ListKind.Number : ListKind.Bullet;
                    var content = new List<string> { item.Groups[3].Value };

                    // Lines that carry on the item: indented, and not an item of their own.
                    while (i + 1 < _lines.Length && _lines[i + 1].Trim().Length > 0 && _lines[i + 1].StartsWith(" ") &&
                           !ListItem.IsMatch(_lines[i + 1]) && !Fence.IsMatch(_lines[i + 1]))
                    {
                        i++;
                        content.Add(_lines[i].Trim());
                    }
                    blocks.Add(new Block(Kind.Item, Join(content), level, kind));
                    continue;
                }

                // Indented code, where it cannot be a paragraph's next line.
                if (paragraph.Count == 0 && line.StartsWith("    ") && listIndents.Count == 0)
                {
                    var code = new List<string> { line[4..] };
                    while (i + 1 < _lines.Length && (_lines[i + 1].StartsWith("    ") || _lines[i + 1].Trim().Length == 0 && i + 2 < _lines.Length && _lines[i + 2].StartsWith("    ")))
                    {
                        i++;
                        code.Add(_lines[i].Length >= 4 ? _lines[i][4..] : "");
                    }
                    blocks.Add(new Block(Kind.Code, string.Join("\n", code).TrimEnd('\n')));
                    continue;
                }

                if (paragraph.Count == 0 && listIndents.Count > 0 && !line.StartsWith(" ")) listIndents.Clear();
                paragraph.Add(line);
            }
            EndParagraph();
            return blocks;
        }

        /// <summary>A paragraph's lines as one: a hard break where a line ends in two spaces or a backslash.</summary>
        private static string Join(List<string> lines)
        {
            var sb = new StringBuilder();
            for (var k = 0; k < lines.Count; k++)
            {
                var line = lines[k];
                var last = k == lines.Count - 1;
                if (!last && line.EndsWith("  ")) sb.Append(line.TrimEnd()).Append(TextDocument.LineBreak);
                else if (!last && line.EndsWith('\\') && !line.EndsWith("\\\\")) sb.Append(line[..^1]).Append(TextDocument.LineBreak);
                else sb.Append(k == 0 ? line.TrimStart() : line.Trim()).Append(last ? "" : " ");
            }
            return sb.ToString().Trim(' ');
        }

        /// <summary>A table row's cells: split at pipes that are not escaped, the outer ones dropped.</summary>
        private static string[] Cells(string line)
        {
            var cells = new List<string>();
            var cell = new StringBuilder();
            var trimmed = line.Trim();
            if (trimmed.StartsWith('|')) trimmed = trimmed[1..];
            if (trimmed.EndsWith('|') && !trimmed.EndsWith("\\|")) trimmed = trimmed[..^1];
            for (var k = 0; k < trimmed.Length; k++)
            {
                if (trimmed[k] == '\\' && k + 1 < trimmed.Length && trimmed[k + 1] == '|') { cell.Append('|'); k++; }
                else if (trimmed[k] == '|') { cells.Add(cell.ToString().Trim()); cell.Clear(); }
                else cell.Append(trimmed[k]);
            }
            cells.Add(cell.ToString().Trim());
            return cells.ToArray();
        }

        private void Table(List<string[]> rows, List<Paragraph> paragraphs, bool last)
        {
            var columns = rows.Max(r => r.Length);
            var existing = new TextDocument(paragraphs.Count == 0 ? new[] { Paragraph.Empty } : paragraphs);
            var fragment = TableOperations.BuildTable(TableOperations.NextTableId(existing), rows.Count, columns, _body, new TableFormat { HeaderRows = 1 });
            var cells = fragment.Paragraphs.ToList();
            for (var r = 0; r < rows.Count; r++)
                for (var c = 0; c < columns; c++)
                {
                    var index = 1 + r * columns + c;
                    var text = c < rows[r].Length ? rows[r][c] : "";
                    var letters = r == 0 ? _body with { Bold = true } : _body;
                    cells[index] = new Paragraph(Inline(text.Replace("<br>", TextDocument.LineBreak.ToString()), letters), cells[index].Format);
                }
            paragraphs.AddRange(cells.Skip(1).Take(rows.Count * columns));
            if (last) paragraphs.Add(cells[^1]);
        }

        private void FrontMatter(string[] lines)
        {
            foreach (var line in lines)
            {
                var colon = line.IndexOf(':');
                if (colon <= 0) continue;
                var key = line[..colon].Trim().ToLowerInvariant();
                var value = line[(colon + 1)..].Trim();
                if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
                    value = value[1..^1].Replace("\\n", "\n").Replace("\\\"", "\"").Replace("\\\\", "\\");
                else if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'') value = value[1..^1].Replace("''", "'");
                else if (value.StartsWith('[') && value.EndsWith(']')) value = string.Join(", ", value[1..^1].Split(',').Select(v => v.Trim().Trim('"', '\'')));
                _properties = key switch
                {
                    "title" => _properties with { Title = value },
                    "author" => _properties with { Author = value },
                    "subject" => _properties with { Subject = value },
                    "keywords" => _properties with { Keywords = value },
                    "description" => _properties with { Description = value },
                    "date" when DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => _properties with { Created = date },
                    _ => _properties,
                };
            }
        }

        // ========================================
        // INLINES
        // ========================================

        private abstract record Token;
        private sealed record TextToken(string Text) : Token;
        private sealed record DelimiterToken(char Char, int Count, bool CanOpen, bool CanClose) : Token
        {
            public int Left { get; set; } = Count;
        }
        private sealed record ObjectToken(Func<CharacterFormat, Run> Make) : Token;
        private sealed record StyleToken(string Style, bool On) : Token;   // code, underline: on and off as written
        private sealed record LinkToken(string? Address) : Token;         // a link begins (its address) or ends (null)

        /// <summary>A paragraph's runs from its Markdown: emphasis, code, maths, links, pictures, notes, &lt;u&gt;.</summary>
        private List<Run> Inline(string text, CharacterFormat letters)
        {
            var tokens = Tokens(text);
            var pairs = MatchEmphasis(tokens);

            var runs = new List<Run>();
            var sb = new StringBuilder();
            CharacterFormat? current = null;
            int bold = 0, italic = 0, strike = 0;
            bool underline = false, code = false;
            var position = VerticalPosition.Normal;
            string? link = null;
            CharacterFormat Format() => (code ? letters with { FontFamily = CodeFont } : letters) with
            {
                Bold = letters.Bold || bold > 0, Italic = letters.Italic || italic > 0, Strikethrough = strike > 0, Underline = underline, Link = link,
                Position = position,
            };
            void Add(string s)
            {
                var f = Format();
                if (current != null && current != f) Flush();
                current = f;
                sb.Append(s);
            }
            void Flush()
            {
                if (sb.Length > 0 && current != null) runs.Add(new Run(sb.ToString(), current));
                sb.Clear();
            }

            for (var k = 0; k < tokens.Count; k++)
            {
                switch (tokens[k])
                {
                    case TextToken t: Add(t.Text); break;
                    case StyleToken { Style: "u" } u: Flush(); underline = u.On; break;
                    case StyleToken { Style: "sup" } u: Flush(); position = u.On ? VerticalPosition.Superscript : VerticalPosition.Normal; break;
                    case StyleToken { Style: "sub" } u: Flush(); position = u.On ? VerticalPosition.Subscript : VerticalPosition.Normal; break;
                    case StyleToken { Style: "code" } c: Flush(); code = c.On; break;
                    case LinkToken l: Flush(); link = l.Address; break;
                    case ObjectToken o: Flush(); runs.Add(o.Make(Format())); break;
                    case DelimiterToken d:
                        foreach (var pair in pairs.Where(p => p.Closer == k)) { Flush(); Toggle(pair.Kind, -1); }
                        if (d.Left > 0) Add(new string(d.Char, d.Left));
                        foreach (var pair in pairs.Where(p => p.Opener == k)) { Flush(); Toggle(pair.Kind, +1); }
                        break;
                }
            }
            Flush();
            return runs;

            void Toggle(string kind, int by)
            {
                if (kind == "strong") bold += by;
                else if (kind == "em") italic += by;
                else strike += by;
            }
        }

        /// <summary>Emphasis matched as CommonMark matches it, simplified: each closer with the nearest opener of its kind.</summary>
        private static List<(int Opener, int Closer, string Kind)> MatchEmphasis(List<Token> tokens)
        {
            var result = new List<(int, int, string)>();
            var openers = new List<int>();
            for (var k = 0; k < tokens.Count; k++)
            {
                if (tokens[k] is not DelimiterToken d) continue;
                while (d.CanClose && d.Left > 0)
                {
                    var found = -1;
                    for (var o = openers.Count - 1; o >= 0; o--)
                        if (tokens[openers[o]] is DelimiterToken { Left: > 0 } open && open.Char == d.Char && (d.Char != '~' || open.Left >= 2 && d.Left >= 2))
                        { found = o; break; }
                    if (found < 0) break;
                    var opener = (DelimiterToken)tokens[openers[found]];
                    var use = d.Char == '~' ? 2 : opener.Left >= 2 && d.Left >= 2 ? 2 : 1;
                    result.Add((openers[found], k, d.Char == '~' ? "strike" : use == 2 ? "strong" : "em"));
                    opener.Left -= use;
                    d.Left -= use;
                    openers.RemoveRange(found + 1, openers.Count - found - 1);
                    if (opener.Left == 0) openers.RemoveAt(found);
                }
                if (d.CanOpen && d.Left > 0) openers.Add(k);
            }
            return result;
        }

        private List<Token> Tokens(string s)
        {
            var tokens = new List<Token>();
            var text = new StringBuilder();
            void Text() { if (text.Length > 0) tokens.Add(new TextToken(text.ToString())); text.Clear(); }

            for (var k = 0; k < s.Length; k++)
            {
                var c = s[k];
                if (c == '\\' && k + 1 < s.Length && char.IsPunctuation(s[k + 1]) || c == '\\' && k + 1 < s.Length && char.IsSymbol(s[k + 1]))
                {
                    text.Append(s[++k]);
                    continue;
                }

                // Code: as written, up to the same run of backticks.
                if (c == '`')
                {
                    var ticks = 1;
                    while (k + ticks < s.Length && s[k + ticks] == '`') ticks++;
                    var close = s.IndexOf(new string('`', ticks), k + ticks, StringComparison.Ordinal);
                    if (close > 0)
                    {
                        Text();
                        tokens.Add(new StyleToken("code", true));
                        var inner = s[(k + ticks)..close];
                        if (inner.Length > 2 && inner[0] == ' ' && inner[^1] == ' ') inner = inner[1..^1];
                        tokens.Add(new TextToken(inner));
                        tokens.Add(new StyleToken("code", false));
                        k = close + ticks - 1;
                        continue;
                    }
                }

                // Maths: $…$, not $ 5 and $ 6 (a space inside the dollars, or a digit after).
                if (c == '$' && k + 1 < s.Length && s[k + 1] != ' ' && s[k + 1] != '$')
                {
                    var close = k + 1;
                    while (true)
                    {
                        close = s.IndexOf('$', close);
                        if (close < 0 || s[close - 1] != '\\') break;
                        close++;
                    }
                    if (close > k + 1 && s[close - 1] != ' ' && (close + 1 >= s.Length || !char.IsDigit(s[close + 1])))
                    {
                        Text();
                        var latex = s[(k + 1)..close];
                        tokens.Add(new ObjectToken(f => Run.ForEquation(new EquationContent { Latex = latex }, f)));
                        k = close;
                        continue;
                    }
                }

                // A footnote's reference.
                if (c == '[' && k + 1 < s.Length && s[k + 1] == '^' && s.IndexOf(']', k) is var end && end > k + 2 && _footnotes.TryGetValue(s[(k + 2)..end], out var note))
                {
                    Text();
                    var paragraphs = note.Split("\n\n").Select(n => new Paragraph(Inline(n.Replace('\n', ' '), _body), ParagraphFormat.Default)).ToList();
                    tokens.Add(new ObjectToken(f => Run.ForNote(new NoteContent { Kind = NoteKind.Footnote, Paragraphs = paragraphs }, f)));
                    k = end;
                    continue;
                }

                // A picture, or a link: its text, linked to its address.
                if ((c == '!' && k + 1 < s.Length && s[k + 1] == '[') || c == '[')
                {
                    var picture = c == '!';
                    var open = picture ? k + 1 : k;
                    var close = Bracketed(s, open);
                    var paren = close > 0 && close + 1 < s.Length && s[close + 1] == '(' ? Parenthesised(s, close + 1) : -1;
                    if (paren > close)
                    {
                        Text();
                        var label = s[(open + 1)..close];
                        var target = s[(close + 2)..paren].Trim().Split(' ')[0].Trim('<', '>');
                        if (picture) tokens.Add(new ObjectToken(f => Picture(Uri.UnescapeDataString(target), label, f)));
                        else
                        {
                            tokens.Add(new LinkToken(target.Length > 0 ? target : null));
                            tokens.AddRange(Tokens(label));
                            tokens.Add(new LinkToken(null));
                        }
                        k = paren;
                        continue;
                    }
                }

                // A web address written bare, as GitHub links it: at a word's start, its trailing punctuation left out.
                if ((c is 'h' or 'w') && (k == 0 || char.IsWhiteSpace(s[k - 1]) || s[k - 1] is '(' or '*' or '_' or '~') &&
                    BareAddress.Match(s, k) is { Success: true } bare && Hyperlinks.TypedAt(bare.Value) is { Start: 0 } found)
                {
                    Text();
                    tokens.Add(new LinkToken(found.Address));
                    tokens.Add(new TextToken(bare.Value[..found.Length]));
                    tokens.Add(new LinkToken(null));
                    k += found.Length - 1;
                    continue;
                }

                // HTML: <u> and <br> kept, an address in brackets a link, other tags dropped.
                if (c == '<' && s.IndexOf('>', k) is var gt && gt > k)
                {
                    var tag = s[(k + 1)..gt].Trim().ToLowerInvariant();
                    if (tag is "u" or "/u" or "sup" or "/sup" or "sub" or "/sub")
                    {
                        Text();
                        tokens.Add(new StyleToken(tag.TrimStart('/'), !tag.StartsWith('/')));
                        k = gt;
                        continue;
                    }
                    if (tag is "br" or "br/" or "br /") { text.Append(TextDocument.LineBreak); k = gt; continue; }
                    if (Regex.IsMatch(tag, @"^([a-z][a-z0-9+.-]{1,31}:[^\s<>]+|[\w.+-]+@[\w-]+(\.[\w-]+)+)$"))
                    {
                        Text();
                        var written = s[(k + 1)..gt];
                        tokens.Add(new LinkToken(written.Contains(':') ? written : "mailto:" + written));
                        tokens.Add(new TextToken(written.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? written[7..] : written));
                        tokens.Add(new LinkToken(null));
                        k = gt;
                        continue;
                    }
                    if (Regex.IsMatch(tag, @"^/?[a-z][a-z0-9]*(\s[^<>]*)?/?$")) { k = gt; continue; }
                }

                // Emphasis: a run of * or _, or ~~, which may open or close as what is beside it allows.
                if (c is '*' or '_' or '~')
                {
                    var count = 1;
                    while (k + count < s.Length && s[k + count] == c) count++;
                    if (c == '~' && count < 2) { text.Append(c); continue; }
                    var before = k == 0 ? ' ' : s[k - 1];
                    var after = k + count >= s.Length ? ' ' : s[k + count];
                    var left = !char.IsWhiteSpace(after) && (!char.IsPunctuation(after) || char.IsWhiteSpace(before) || char.IsPunctuation(before));
                    var right = !char.IsWhiteSpace(before) && (!char.IsPunctuation(before) || char.IsWhiteSpace(after) || char.IsPunctuation(after));
                    var canOpen = c == '_' ? left && (!right || char.IsPunctuation(before)) : left;
                    var canClose = c == '_' ? right && (!left || char.IsPunctuation(after)) : right;
                    Text();
                    tokens.Add(new DelimiterToken(c, count, canOpen, canClose));
                    k += count - 1;
                    continue;
                }

                text.Append(c);
            }
            Text();
            return tokens;
        }

        private static readonly Regex BareAddress = new(@"\G(?:https?://|www\.)[^\s<]+", RegexOptions.Compiled);

        /// <summary>Where the ) closing the ( at <paramref name="open"/> is, brackets inside counted (an address may hold some); -1 when there is none.</summary>
        private static int Parenthesised(string s, int open)
        {
            var depth = 0;
            for (var k = open; k < s.Length; k++)
            {
                if (s[k] == '\\') { k++; continue; }
                if (s[k] == '(') depth++;
                else if (s[k] == ')' && --depth == 0) return k;
            }
            return -1;
        }

        /// <summary>Where the ] closing the [ at <paramref name="open"/> is, brackets inside counted; -1 when there is none.</summary>
        private static int Bracketed(string s, int open)
        {
            var depth = 0;
            for (var k = open; k < s.Length; k++)
            {
                if (s[k] == '\\') { k++; continue; }
                if (s[k] == '[') depth++;
                else if (s[k] == ']' && --depth == 0) return k;
            }
            return -1;
        }

        /// <summary>A picture from beside the Markdown file; its description in brackets when it is not there.</summary>
        private Run Picture(string target, string alt, CharacterFormat format)
        {
            var path = target.StartsWith("http", StringComparison.OrdinalIgnoreCase) || _directory == null ? null
                     : Path.IsPathRooted(target) ? target : Path.Combine(_directory, target.Replace('/', Path.DirectorySeparatorChar));
            byte[]? bytes = null;
            try { if (path != null && File.Exists(path)) bytes = File.ReadAllBytes(path); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            var kind = bytes == null ? null
                : bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50 ? "png"
                : bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? "jpeg"
                : bytes.Length > 3 && bytes[0] == 0x47 && bytes[1] == 0x49 ? "gif"
                : bytes.Length > 2 && bytes[0] == 0x42 && bytes[1] == 0x4D ? "bmp"
                : null;
            if (bytes == null || kind == null) return new Run("[" + (alt.Length > 0 ? alt : target) + "]", format);

            var (pixelWidth, pixelHeight) = ImageHeader.Size(bytes);
            var (width, height) = ImageContent.NaturalSize(Math.Max(1, pixelWidth), Math.Max(1, pixelHeight));
            return Run.ForImage(new ImageContent
            {
                Data = Convert.ToBase64String(bytes),
                Format = kind,
                PixelWidth = Math.Max(1, pixelWidth),
                PixelHeight = Math.Max(1, pixelHeight),
                Width = Math.Clamp(width, 4, 4000),
                Height = Math.Clamp(height, 4, 4000),
                AltText = alt,
            }, format);
        }
    }
}

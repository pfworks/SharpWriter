using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SharpWriter.Model;

/// <summary>Markdown written, and the pictures to save beside it: each a path relative to the Markdown file, and its bytes.</summary>
public sealed record MarkdownOutput(string Text, IReadOnlyList<(string Path, byte[] Bytes)> Pictures);

/// <summary>
/// A document as Markdown: CommonMark, with GitHub's tables, strikethrough,
/// footnotes and maths. What Markdown has a way to say is said — headings,
/// quotes, lists, bold, italic, strikethrough, underline (as HTML), line
/// breaks, tables, pictures, equations, footnotes and endnotes, a table of
/// contents as links — and the properties go in YAML front matter. Fonts,
/// colours, alignment, spacing and the page are not Markdown's and are left
/// out. Tracked changes and comments are the final text.
/// A Title paragraph is #, and the headings one deeper, so a reader can tell them apart.
/// </summary>
public static class MarkdownWriter
{
    /// <summary>The font code is in: `code` written from it, read into it. Not the editor's Consolas, or every word would be code.</summary>
    public const string CodeFont = "Courier New";

    public static MarkdownOutput Write(TextDocument source, string picturesFolder)
    {
        var document = Revisions.Resolved(source);
        var writer = new Writer(document, picturesFolder);
        return new MarkdownOutput(writer.Document(), writer.Pictures);
    }

    private sealed class Writer
    {
        private readonly TextDocument _document;
        private readonly string _folder;
        private readonly StringBuilder _out = new();
        private readonly List<string> _notes = new();
        private readonly int _shift;
        private readonly IReadOnlyList<string> _markers;
        public readonly List<(string Path, byte[] Bytes)> Pictures = new();

        public Writer(TextDocument document, string folder)
        {
            _document = document;
            _folder = folder.TrimEnd('/', '\\');
            _shift = document.Paragraphs.Any(p => !p.Format.InTable && p.Format.StyleName == "Title") ? 1 : 0;
            _markers = document.ListMarkers();
        }

        public string Document()
        {
            FrontMatter(_document.Properties);
            var tables = _document.Tables().Where(t => t.Depth == 0).ToDictionary(t => t.FirstParagraph);
            var inList = false;

            for (var i = 0; i < _document.Paragraphs.Count; i++)
            {
                if (tables.TryGetValue(i, out var table))
                {
                    EndBlock(ref inList);
                    Table(table);
                    i = table.LastParagraph;
                    continue;
                }

                var p = _document.Paragraphs[i];
                if (p.Runs.Count == 0 || p.Runs.All(r => r.Text.Length == 0)) { EndBlock(ref inList); continue; }

                // Objects that are blocks of their own.
                if (p.Runs.Count(r => r.Text.Trim().Length > 0) == 1 && p.Runs.First(r => r.Text.Trim().Length > 0) is var only)
                {
                    if (only.Toc is { } toc) { EndBlock(ref inList); Contents(toc); continue; }
                    if (only.Index is { } index) { EndBlock(ref inList); IndexBlock(index); continue; }
                    if (only.Equation is { Display: true } display) { EndBlock(ref inList); Block("$$\n" + display.Latex.Trim() + "\n$$"); continue; }
                }

                var format = p.Format;
                // (A numbered heading is a heading, with its number: below.)
                if (format.IsList && !format.ListFromStyle)
                {
                    if (!inList && _out.Length > 0) _out.Append('\n');
                    inList = true;
                    var indent = new string(' ', 4 * format.ListLevel);
                    // Markdown numbers only 1, 2, 3: a list's own number when it is one ("5." after a set value), else its marker as words.
                    var shown = _markers[i];
                    var marker = format.List != ListKind.Number ? "- "
                        : format.ListId == null ? "1. "
                        : System.Text.RegularExpressions.Regex.IsMatch(shown, @"^\d+\.$") ? shown + " "
                        : "- " + Escape(shown) + " ";
                    _out.Append(indent).Append(marker).Append(Inline(p, indent + "  ")).Append('\n');
                    continue;
                }

                EndBlock(ref inList);

                // A paragraph all in the code font is a fenced block, its lines as they are.
                if (p.Runs.Where(r => r.Text.Trim().Length > 0).All(r => r.Format.FontFamily == CodeFont && r.Image == null && r.Equation == null && r.Note == null && r.CrossRef == null))
                {
                    var code = string.Concat(p.Runs.Select(r => r.Text)).Replace(TextDocument.LineBreak, '\n');
                    var fence = code.Contains("```") ? "~~~" : "```";
                    Block(fence + "\n" + code + "\n" + fence);
                    continue;
                }

                var level = HeadingLevel(format.StyleName);
                var number = format.IsList && format.ListFromStyle && _markers[i].Length > 0 ? Escape(_markers[i]) + " " : "";   // a numbered heading's number
                if (level > 0) Block(new string('#', Math.Min(6, level)) + " " + number + Inline(p, "", heading: true));
                else if (format.StyleName == "Quote") Block("> " + Inline(p, "> "));
                else Block(Inline(p, ""));
            }

            if (_notes.Count > 0)
            {
                EndBlock(ref inList);
                for (var n = 0; n < _notes.Count; n++) Block($"[^{n + 1}]: {_notes[n]}");
            }
            return _out.ToString().TrimEnd('\n') + "\n";
        }

        private void EndBlock(ref bool inList)
        {
            if (!inList) return;
            inList = false;
        }

        /// <summary>A block, a blank line before it.</summary>
        private void Block(string text)
        {
            if (_out.Length > 0) _out.Append('\n');
            _out.Append(text).Append('\n');
        }

        // A heading by its style's outline level (a style of the user's own too), # to ######.
        private int HeadingLevel(string style) =>
            style == "Title" ? 1 : _document.Styles.Get(style).OutlineLevel is var level and > 0 ? Math.Min(6, level + _shift) : 0;

        private void FrontMatter(DocumentProperties p)
        {
            var lines = new List<string>();
            void Key(string name, string value) { if (value.Length > 0) lines.Add($"{name}: \"{value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n")}\""); }
            Key("title", p.Title);
            Key("author", p.Author);
            Key("subject", p.Subject);
            Key("keywords", p.Keywords);
            Key("description", p.Description);
            if (p.Created is { } c) lines.Add("date: " + c.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            if (lines.Count == 0) return;
            _out.Append("---\n").Append(string.Join("\n", lines)).Append("\n---\n");
        }

        // Each caption label's count so far: the writer goes through in order, as the editor counts.
        private readonly Dictionary<string, int> _sequences = new(StringComparer.OrdinalIgnoreCase);

        private string NextSequence(SequenceContent sequence)
        {
            var key = Captions.FieldLabel(sequence.Label);
            _sequences[key] = _sequences.TryGetValue(key, out var n) ? n + 1 : 1;
            return PageNumbering.Format(_sequences[key], sequence.Format);
        }

        /// <summary>A table of contents: the headings it lists, as links to them, nested; a table of figures, its captions.</summary>
        private void Contents(TocContent toc)
        {
            var lines = new List<string>();
            if (toc.Title.Length > 0) Block("**" + Escape(toc.Title) + "**");
            if (toc.Caption is { } label)
            {
                var figures = Captions.Of(_document.Paragraphs, label).Select(c => "- " + Escape(c.Text)).ToList();
                if (figures.Count > 0) Block(string.Join("\n", figures));
                return;
            }
            foreach (var p in _document.Paragraphs)
            {
                if (p.Format.InTable) continue;
                var level = p.Format.StyleName == "Title" ? 0 : _document.Styles.Get(p.Format.StyleName).OutlineLevel;
                if (level == 0 || level > toc.Levels || p.Text.Trim().Length == 0) continue;
                lines.Add(new string(' ', 4 * (level - 1)) + "- [" + Escape(p.Text.Trim()) + "](#" + Anchor(p.Text) + ")");
            }
            if (lines.Count > 0) Block(string.Join("\n", lines));
        }

        /// <summary>An index: its entries as a nested list, with no pages (Markdown has none); each letter heading in bold.</summary>
        private void IndexBlock(IndexContent index)
        {
            var lines = new List<string>();
            foreach (var (level, text) in Indexing.Plain(_document.Paragraphs, index))
            {
                if (level == 0)
                {
                    if (lines.Count > 0) Block(string.Join("\n", lines));
                    lines.Clear();
                    Block("**" + Escape(text) + "**");
                    continue;
                }
                lines.Add(new string(' ', 4 * (level - 1)) + "- " + Escape(text));
            }
            if (lines.Count > 0) Block(string.Join("\n", lines));
        }

        /// <summary>The anchor GitHub gives a heading: lower case, punctuation gone, spaces as hyphens.</summary>
        public static string Anchor(string heading) =>
            new string(heading.Trim().ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').ToArray()).Replace(' ', '-');

        private void Table(TableRegion table)
        {
            var rows = new List<string>();
            for (var r = 0; r < table.RowCount; r++)
            {
                var cells = new List<string>();
                for (var c = 0; c < table.ColumnCount; c++)
                {
                    var paragraphs = table.IsAnchor(r, c) ? table.Cell(r, c) : Array.Empty<int>();
                    // A list item in a cell is its marker and its text: Markdown has no list there.
                    var text = string.Join("<br>", paragraphs.Where(i => _document.Paragraphs[i].Text.Trim().Length > 0)
                                                             .Select(i => (_markers[i].Length > 0 ? _markers[i] + " " : "") + Inline(_document.Paragraphs[i], "", inTable: true)));
                    cells.Add(text.Length == 0 ? " " : text);
                }
                rows.Add("| " + string.Join(" | ", cells) + " |");
                if (r == 0) rows.Add("|" + string.Concat(Enumerable.Repeat(" --- |", table.ColumnCount)));
            }
            Block(string.Join("\n", rows));
        }

        // ---- inline --------------------------------------------------------

        private sealed record Span(string Text, bool Bold, bool Italic, bool Strike, bool Underline, bool Code, VerticalPosition Position = VerticalPosition.Normal);

        /// <summary>A paragraph's text, formatted; a line break carries on under <paramref name="continuation"/>.</summary>
        private string Inline(Paragraph p, string continuation, bool heading = false, bool inTable = false)
        {
            var sb = new StringBuilder();
            var spans = new List<Span>();
            void Flush()
            {
                sb.Append(Styled(Merge(spans).ToList(), heading, inTable, heading && _document.Styles.Get(p.Format.StyleName).Character.Italic));
                spans.Clear();
            }

            // A link: its text in brackets and its address after, or <address>
            // alone when that is its text.
            string? link = null;
            var linkAt = 0;
            void Link(string? address)
            {
                if (address == link) return;
                Flush();
                if (link != null)
                {
                    var shown = sb.ToString(linkAt, sb.Length - linkAt);
                    sb.Length = linkAt;
                    // <…> is CommonMark's autolink only for an address with a scheme (an e-mail address its own way).
                    var autolink = !link.Contains(' ') && !link.Contains('>') && !link.Contains('<') &&
                                   System.Text.RegularExpressions.Regex.IsMatch(link, @"^[a-zA-Z][a-zA-Z0-9+.-]{1,31}:");
                    sb.Append(autolink && Escape(Hyperlinks.DisplayText(link)) == shown
                        ? "<" + Hyperlinks.DisplayText(link) + ">"
                        : Hyperlinks.IsInternal(link)
                            ? "[" + shown + "](#" + Hyperlinks.Slug(Hyperlinks.HeadingName(link)) + ")"   // GitHub's anchor for the heading
                            : "[" + shown + "](" + link.Replace(" ", "%20").Replace("(", "%28").Replace(")", "%29") + ")");
                }
                link = address;
                linkAt = sb.Length;
            }

            foreach (var run in p.Runs)
            {
                Link(run.CrossRef?.Address ?? run.Format.Link);
                if (run.Image is { } picture) { Flush(); sb.Append(Picture(picture)); continue; }
                if (run.Equation is { } equation) { Flush(); sb.Append('$').Append(equation.Latex.Trim()).Append('$'); continue; }
                if (run.Note is { } note) { Flush(); sb.Append(Note(note)); continue; }
                if (run.StatBlock is { } statBlock)
                {
                    Flush();
                    sb.Append(string.Join(inTable ? "<br>" : "\\\n" + continuation, statBlock.PlainText().Split('\n').Select(Escape)));
                    continue;
                }
                if (run.IsBibliography)
                {
                    // A bibliography (Phase 58): an entry a paragraph, its titles in italics.
                    Flush();
                    sb.Append(string.Join(inTable ? "<br>" : "\n\n" + continuation, Citations.Entries(_document).Select(e => Citations.Markdown(e, Escape))));
                    continue;
                }
                if (run.Toc != null || run.Index != null || run.IsIndexMark) continue;
                if (run.Format.Hidden) continue;   // hidden text: Markdown has none, and it is not to be read
                var f = run.Format;
                spans.Add(new Span(run.CrossRef is { } reference ? CrossRefWords(p, reference) : run.Sequence is { } sequence ? NextSequence(sequence) : run.DateField is { } date ? DateFields.Shown(date, _document.Properties) : run.Citation is { } citation ? Citations.Shown(_document, citation) : run.Text, f.Bold, f.Italic, f.Strikethrough, f.Underline, f.FontFamily == CodeFont, f.Position));
            }
            Link(null);
            Flush();

            // Each line after a line break starts a line of the file too, so one
            // that would read as a list or a quote is escaped as the first is.
            var text = sb.ToString();
            if (inTable) return EscapeStart(text.Replace(TextDocument.LineBreak.ToString(), "<br>"));
            return string.Join("\\\n" + continuation, text.Split(TextDocument.LineBreak).Select(EscapeStart));
        }

        /// <summary>
        /// What a cross-reference says here: the heading's words, or which way
        /// it is. A page number means nothing in Markdown, so that is the
        /// heading's words too; the link goes to it either way.
        /// </summary>
        private string CrossRefWords(Paragraph p, CrossRefContent reference)
        {
            var index = 0;
            while (index < _document.Paragraphs.Count && !ReferenceEquals(_document.Paragraphs[index], p)) index++;
            return CrossReferences.Shown(_document, index, reference.Kind == CrossRefKind.Page ? reference with { Kind = CrossRefKind.Text } : reference, null);
        }

        /// <summary>Neighbouring runs of the same look as one, so emphasis is not opened and shut between them.</summary>
        private static IEnumerable<Span> Merge(List<Span> spans)
        {
            Span? current = null;
            foreach (var s in spans)
            {
                if (current != null && current with { Text = "" } == s with { Text = "" }) current = current with { Text = current.Text + s.Text };
                else
                {
                    if (current != null) yield return current;
                    current = s;
                }
            }
            if (current != null) yield return current;
        }

        /// <summary>
        /// Spans with their emphasis, written as changes between them: a marker
        /// opens where a span needs it and stays open over the spans after that
        /// share it, and closes (innermost first) where one does not — so bold
        /// around a word of code and a full stop is one **…** and not three.
        /// Spaces are kept outside the markers, where CommonMark wants them. A
        /// heading is bold already.
        /// </summary>
        private static string Styled(List<Span> spans, bool heading, bool inTable, bool italicHeading = false)
        {
            var sb = new StringBuilder();
            var open = new List<string>();
            var pending = "";   // a span's trailing spaces, written once it is known what closes after it

            static string Close(string marker) => marker.StartsWith('<') ? "</" + marker[1..] : marker;
            foreach (var s in spans)
            {
                var text = s.Text;
                var core = s.Code ? text : text.Trim();   // code keeps its spaces: they are part of it
                if (core.Trim().Length == 0 && !s.Code) { pending += text; continue; }
                var lead = s.Code ? "" : text[..(text.Length - text.TrimStart().Length)];

                // Raised and lowered text as GitHub shows it: its HTML.
                var wanted = new List<string>();
                if (s.Position == VerticalPosition.Superscript) wanted.Add("<sup>");
                else if (s.Position == VerticalPosition.Subscript) wanted.Add("<sub>");
                if (s.Underline) wanted.Add("<u>");
                if (s.Strike) wanted.Add("~~");
                if (s.Bold && !heading) wanted.Add("**");
                if (s.Italic && !italicHeading) wanted.Add("*");   // a heading italic by its style (Heading 5) is italic already

                var keep = 0;
                while (keep < open.Count && wanted.Contains(open[keep])) keep++;
                for (var k = open.Count - 1; k >= keep; k--) sb.Append(Close(open[k]));
                open.RemoveRange(keep, open.Count - keep);

                sb.Append(Escape(pending)).Append(Escape(lead));
                foreach (var marker in wanted.Where(m => !open.Contains(m))) { sb.Append(marker); open.Add(marker); }

                // Code is as written, between enough backticks that none inside closes it; in a table a pipe is escaped even there (GitHub's rule).
                // CommonMark strips one space from each end of code that has one at both (or starts or ends with a backtick): pad it so they survive.
                var ticks = core.Contains('`') ? "``" : "`";
                var code = inTable ? core.Replace("|", "\\|") : core;
                var pad = ticks.Length > 1 || code.Length > 1 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0;
                sb.Append(s.Code ? ticks + (pad ? " " + code + " " : code) + ticks : Escape(core));
                pending = s.Code ? "" : text[(text.TrimEnd().Length)..];
            }
            for (var k = open.Count - 1; k >= 0; k--) sb.Append(Close(open[k]));
            sb.Append(Escape(pending));
            return sb.ToString();
        }

        private string Picture(ImageContent picture)
        {
            var extension = picture.Format switch { "jpeg" => "jpg", var f => f };
            var path = $"{_folder}/picture-{Pictures.Count + 1}.{extension}";
            Pictures.Add((path, picture.ToBytes()));
            return $"![{Escape(picture.AltText)}]({path.Replace(" ", "%20")})";
        }

        private string Note(NoteContent note)
        {
            var paragraphs = note.Paragraphs.Where(p => p.Text.Trim().Length > 0).Select(p => Inline(p, "    ")).ToList();
            _notes.Add(string.Join("\n\n    ", paragraphs));
            return $"[^{_notes.Count}]";
        }

        /// <summary>Characters that would otherwise be read as Markdown, escaped with a backslash.</summary>
        public static string Escape(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                if (c is '\\' or '*' or '_' or '`' or '[' or ']' or '<' or '>' or '|' or '$' or '~' or '#') sb.Append('\\');
                sb.Append(c == Run.ObjectReplacement ? ' ' : c);
            }
            return sb.ToString();
        }

        /// <summary>A line that would start a list or a quote is escaped at its start.</summary>
        private static string EscapeStart(string text)
        {
            if (text.Length >= 2 && text[0] is '-' or '+' && text[1] == ' ') return "\\" + text;
            var digits = 0;
            while (digits < text.Length && char.IsDigit(text[digits])) digits++;
            if (digits > 0 && digits + 1 < text.Length && text[digits] is '.' or ')' && text[digits + 1] == ' ')
                return text[..digits] + "\\" + text[digits..];
            return text;
        }
    }
}

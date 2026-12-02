using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SharpWriter.Model;

/// <summary>
/// A document as HTML, for the clipboard: what a copy offers programs that
/// read rich text as HTML (browsers' editors, mail, Teams, Google Docs).
/// Each run carries its own lettering as inline style, so it looks the same
/// whatever the page's style sheet; headings are h1–h3, lists ul/ol, tables
/// tables, pictures inline as data, links links.
/// </summary>
public static class HtmlWriter
{
    /// <summary>
    /// The document's markup, without the html and body around it.
    /// <paramref name="objectText"/> gives the text of an object run other
    /// than a picture (an equation, a note, a cross-reference); its LaTeX or
    /// nothing when not given.
    /// </summary>
    public static string Body(TextDocument document, Func<Paragraph, Run, string>? objectText = null)
    {
        var writer = new Writer(document, objectText);
        writer.Blocks(Enumerable.Range(0, document.Paragraphs.Count).ToList(), 0);
        writer.CloseLists(-1);
        return writer.Text;
    }

    /// <summary>
    /// The document as a web page of its own (Phase 57): HTML5, its styles as a
    /// style sheet (each paragraph and run saying only how it differs from its
    /// style), headings with ids for links and the contents to go to, notes
    /// linked to their text at the end, pictures in the page, the page's size
    /// and margins for printing, its properties in the head; and, when given,
    /// the document as #Writer keeps it, for #Writer to open again whole.
    /// </summary>
    public static string Page(TextDocument document, HtmlPageOptions? options = null)
    {
        options ??= new HtmlPageOptions();
        var writer = new Writer(document, null, options);
        writer.Blocks(Enumerable.Range(0, document.Paragraphs.Count).ToList(), 0);
        writer.CloseLists(-1);
        var body = writer.Text + writer.NotesSection();
        return writer.Head() + "<body>\n<main class=\"sw-page\">\n" + body + "\n</main>\n</body>\n</html>\n";
    }

    /// <summary>The script element a page keeps the document in, as #Writer saved it.</summary>
    public const string EmbeddedType = "application/x-sharpwriter";

    /// <summary>The document a page #Writer saved keeps in it, as #Writer saves documents; null for any other page.</summary>
    public static string? Embedded(string html)
    {
        var start = html.IndexOf("<script type=\"" + EmbeddedType + "\"", StringComparison.Ordinal);
        if (start < 0) return null;
        var open = html.IndexOf('>', start);
        var close = html.IndexOf("</script>", open + 1, StringComparison.Ordinal);
        if (open < 0 || close < 0) return null;
        return html[(open + 1)..close].Replace("<\\/", "</", StringComparison.Ordinal).Trim();
    }

    /// <summary>
    /// Markup as Windows' "HTML Format" (CF_HTML): UTF-8, after a header that
    /// gives the byte offsets of the page and of the fragment in it.
    /// </summary>
    public static byte[] ClipboardHtml(string body)
    {
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string before = "<html><head><meta charset=\"utf-8\"></head><body>\r\n<!--StartFragment-->";
        const string after = "<!--EndFragment-->\r\n</body></html>";
        var utf8 = new UTF8Encoding(false);
        var headerLength = utf8.GetByteCount(string.Format(CultureInfo.InvariantCulture, header, 0, 0, 0, 0));
        var startFragment = headerLength + utf8.GetByteCount(before);
        var endFragment = startFragment + utf8.GetByteCount(body);
        var endHtml = endFragment + utf8.GetByteCount(after);
        return utf8.GetBytes(string.Format(CultureInfo.InvariantCulture, header, headerLength, endHtml, startFragment, endFragment) + before + body + after);
    }

    private sealed class Writer
    {
        private readonly TextDocument _document;
        private readonly Func<Paragraph, Run, string>? _objectText;

        /// <summary>For a page (Phase 57): its options; null for the clipboard's markup, every run's lettering inline.</summary>
        private readonly HtmlPageOptions? _page;
        private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
        private readonly List<(NoteKind Kind, int Number, NoteContent Note)> _notes = new();
        private int _footnotes, _endnotes;

        // Each caption label's count so far: the writer goes through in order, as the editor counts.
        private readonly Dictionary<string, int> _sequences = new(StringComparer.OrdinalIgnoreCase);

        private string NextSequence(SequenceContent sequence)
        {
            var key = Captions.FieldLabel(sequence.Label);
            _sequences[key] = _sequences.TryGetValue(key, out var n) ? n + 1 : 1;
            return PageNumbering.Format(_sequences[key], sequence.Format);
        }
        private readonly StringBuilder _out = new();
        private readonly List<(ListKind Kind, int Level)> _lists = new();
        private readonly IReadOnlyList<TableRegion> _tables;

        public Writer(TextDocument document, Func<Paragraph, Run, string>? objectText, HtmlPageOptions? page = null)
        {
            _document = document;
            _objectText = objectText;
            _page = page;
            _tables = document.AllTables();   // tables in cells too, at their depths
        }

        // ---- a page's head, its style sheet, its notes ------------------------

        /// <summary>A style's class: s- and its name made a CSS name, as "s-heading-1".</summary>
        private static string ClassOf(string styleName) => "s-" + Hyperlinks.Slug(styleName);

        public string Head()
        {
            var p = _document.Properties;
            var title = p.Title.Length > 0 ? p.Title : _page!.Title;
            var setup = _document.Sections()[0].Setup.Sanitized();
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n")
              .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
              .Append("<meta name=\"generator\" content=\"#Writer\">\n")
              .Append("<title>").Append(Escape(title)).Append("</title>\n");
            void Meta(string name, string value) { if (value.Length > 0) sb.Append("<meta name=\"").Append(name).Append("\" content=\"").Append(Attribute(value)).Append("\">\n"); }
            Meta("author", p.Author);
            Meta("description", p.Description.Length > 0 ? p.Description : p.Subject);
            Meta("keywords", p.Keywords);
            if (p.Created is { } created) Meta("dcterms.created", created.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
            if (p.Modified is { } modified) Meta("dcterms.modified", modified.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));

            // The style sheet: the page as printed, the text as wide as the page's, each style a class.
            var normal = _document.Styles.Get(StyleSheet.NormalStyle);
            sb.Append("<style>\n")
              .Append("@page { size: ").Append(Number(setup.PageWidth)).Append("pt ").Append(Number(setup.PageHeight)).Append("pt; margin: ")
              .Append(Number(setup.MarginTop)).Append("pt ").Append(Number(setup.MarginRight)).Append("pt ").Append(Number(setup.MarginBottom)).Append("pt ").Append(Number(setup.MarginLeft)).Append("pt; }\n")
              .Append("html { background: #fff; }\n")
              .Append("body { margin: 0; padding: 2em 1em; }\n")
              .Append(".sw-page { box-sizing: content-box; max-width: ").Append(Number(setup.ContentWidth)).Append("pt; margin: 0 auto;")
              .Append(setup.Columns > 1 ? $" column-count: {setup.Columns}; column-gap: {Number(setup.ColumnSpacing)}pt;" + (setup.LineBetween ? " column-rule: 0.5pt solid #000;" : "") : "")
              .Append(" }\n")
              .Append(".sw-page p, .sw-page h1, .sw-page h2, .sw-page h3, .sw-page h4, .sw-page h5, .sw-page h6, .sw-page li { margin: 0; }\n")
              .Append(".sw-page table { border-collapse: collapse; }\n")
              .Append(".sw-page img { vertical-align: bottom; }\n")
              .Append(".sw-equation svg { vertical-align: middle; }\n")
              .Append(".sw-note-ref { text-decoration: none; }\n")
              .Append(".sw-notes { margin-top: 2em; font-size: 0.9em; }\n")
              .Append(".sw-contents ul, .sw-contents ol { list-style: none; padding-left: 1.5em; margin: 0; }\n")
              .Append(".sw-statblock { border-top: 3pt solid ").Append(StatLine.Accent).Append("; border-bottom: 3pt solid ").Append(StatLine.Accent).Append("; background: ").Append(StatLine.Background).Append("; padding: 6pt 8pt; margin: 6pt 0; }\n")
              .Append("@media print { body { padding: 0; } .sw-page { max-width: none; } }\n");
            foreach (var style in _document.Styles.Styles.OrderBy(s => s.Name == StyleSheet.NormalStyle ? 0 : 1).ThenBy(s => s.Name, StringComparer.Ordinal))
            {
                var css = CharacterCss(style.Character).Concat(ParagraphCss(style.Paragraph, list: false));
                sb.Append('.').Append(ClassOf(style.Name)).Append(" { ").Append(string.Join("; ", css.Select(kv => kv.Key + ": " + kv.Value))).Append("; }\n");
            }
            sb.Append("body { font-family: ").Append(FontFamily(normal.Character.FontFamily)).Append("; font-size: ").Append(Number(normal.Character.FontSize)).Append("pt; }\n");
            sb.Append("</style>\n");
            if (_page!.Embedded is { } embedded)
                sb.Append("<script type=\"").Append(EmbeddedType).Append("\">\n").Append(embedded.Replace("</", "<\\/", StringComparison.Ordinal)).Append("\n</script>\n");
            sb.Append("</head>\n");
            return sb.ToString();
        }

        /// <summary>The notes, after the text: footnotes, then endnotes, each linked back to where it stands.</summary>
        public string NotesSection()
        {
            if (_notes.Count == 0) return "";
            var sb = new StringBuilder();
            foreach (var kind in new[] { NoteKind.Footnote, NoteKind.Endnote })
            {
                var notes = _notes.Where(n => n.Kind == kind).ToList();
                if (notes.Count == 0) continue;
                var prefix = kind == NoteKind.Endnote ? "en" : "fn";
                sb.Append("\n<section class=\"sw-notes\" role=\"doc-").Append(kind == NoteKind.Endnote ? "endnotes" : "footnotes").Append("\">\n<hr>\n<ol")
                  .Append(kind == NoteKind.Endnote ? " type=\"i\"" : "").Append(">\n");
                foreach (var (_, number, note) in notes)
                {
                    sb.Append("<li id=\"").Append(prefix).Append(number).Append("\">");
                    for (var k = 0; k < note.Paragraphs.Count; k++)
                    {
                        sb.Append("<p>").Append(Runs(note.Paragraphs[k]));
                        if (k == note.Paragraphs.Count - 1) sb.Append(" <a href=\"#").Append(prefix).Append("ref").Append(number).Append("\" class=\"sw-note-back\" role=\"doc-backlink\">\u21A9</a>");
                        sb.Append("</p>");
                    }
                    sb.Append("</li>\n");
                }
                sb.Append("</ol>\n</section>");
            }
            return sb.ToString();
        }

        private static string FontFamily(string family) => "'" + family.Replace("'", "") + "', " + (family.Contains("Mono", StringComparison.OrdinalIgnoreCase) || family is "Courier New" or "Consolas" ? "monospace" : "serif");

        /// <summary>A run's lettering as CSS properties, for the style sheet and for what a run changes.</summary>
        private static Dictionary<string, string> CharacterCss(CharacterFormat f)
        {
            var css = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["font-family"] = FontFamily(f.FontFamily),
                ["font-size"] = Number(f.FontSize) + "pt",
                ["font-weight"] = f.Bold ? "bold" : "normal",
                ["font-style"] = f.Italic ? "italic" : "normal",
            };
            if (f.Foreground.Length > 0) css["color"] = f.Foreground;
            if (!string.IsNullOrEmpty(f.Highlight)) css["background-color"] = f.Highlight;
            if (f.SmallCaps) css["font-variant"] = "small-caps";
            if (f.AllCaps) css["text-transform"] = "uppercase";
            return css;
        }

        /// <summary>A paragraph's layout as CSS properties.</summary>
        private static Dictionary<string, string> ParagraphCss(ParagraphFormat format, bool list)
        {
            var css = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["margin"] = $"{Number(format.SpaceBefore)}pt {Number(format.IndentRight)}pt {Number(format.SpaceAfter)}pt {Number(list ? 0 : format.IndentLeft)}pt",
                ["text-align"] = format.Alignment switch { ParagraphAlignment.Center => "center", ParagraphAlignment.Right => "right", ParagraphAlignment.Justify => "justify", _ => "left" },
                ["line-height"] = format.LineRule switch
                {
                    LineSpacingRule.Exactly when format.LinePoints > 0 => Number(format.LinePoints) + "pt",
                    _ => Number(Math.Max(1, format.LineSpacing) * 1.17),
                },
            };
            if (!list && Math.Abs(format.FirstLineIndent) > 0.01) css["text-indent"] = Number(format.FirstLineIndent) + "pt";
            if (format.KeepWithNext) css["break-after"] = "avoid";
            if (format.KeepTogether) css["break-inside"] = "avoid";
            if (!format.WidowControl) { css["widows"] = "1"; css["orphans"] = "1"; }
            if (format.BreakBefore == BreakKind.Page) css["break-before"] = "page";
            else if (format.BreakBefore == BreakKind.Column) css["break-before"] = "column";
            if (format.NoHyphenation) css["hyphens"] = "manual";
            if (format.Box is { } box)
            {
                if (box.Fill.Length > 0) css["background-color"] = box.Fill;
                if (box.HasBorder)
                {
                    var rule = $"{Number(box.BorderWidth)}pt {(box.Style == BorderStyle.Double ? "double" : box.Style == BorderStyle.Dotted ? "dotted" : box.Style == BorderStyle.Dashed ? "dashed" : "solid")} {box.Border}";
                    foreach (var (edge, side) in new[] { (BoxEdges.Top, "top"), (BoxEdges.Bottom, "bottom"), (BoxEdges.Left, "left"), (BoxEdges.Right, "right") })
                        if (box.Has(edge)) css["border-" + side] = rule;
                }
                css["padding"] = $"{Number(ParagraphBox.Padding)}pt {Number(ParagraphBox.Inset)}pt";
            }
            return css;
        }

        /// <summary>What differs from a style's properties, as a style attribute; empty when nothing does.</summary>
        private static string Differences(Dictionary<string, string> own, Dictionary<string, string> style)
        {
            var differ = own.Where(kv => !style.TryGetValue(kv.Key, out var v) || v != kv.Value).Select(kv => kv.Key + ":" + kv.Value)
                .Concat(style.Keys.Where(k => !own.ContainsKey(k)).Select(k => k + ":" + k switch
                {
                    "color" => "inherit", "background-color" => "transparent", "font-variant" => "normal", "text-transform" => "none",
                    "text-indent" => "0", "break-after" or "break-inside" or "break-before" => "auto", "widows" or "orphans" => "2", "hyphens" => "auto",
                    "padding" => "0", _ => "initial",
                }))
                .ToList();
            return differ.Count == 0 ? "" : " style=\"" + Attribute(string.Join(";", differ)) + "\"";
        }

        /// <summary>A heading's id, for links to it and the contents: its words as a link names them, made unique.</summary>
        private string IdFor(Paragraph paragraph)
        {
            var slug = Hyperlinks.Slug(paragraph.Text);
            if (slug.Length == 0) slug = "section";
            var id = slug;
            for (var n = 2; !_ids.Add(id); n++) id = slug + "-" + n;
            return id;
        }

        /// <summary>A table of contents, a stat block or an index (Phase 57): what it shows, as a page shows it; null for an ordinary paragraph.</summary>
        private string? ObjectBlock(Paragraph paragraph)
        {
            foreach (var run in paragraph.Runs)
            {
                if (run.Toc is { } toc)
                {
                    var sb = new StringBuilder("<nav class=\"sw-contents\" role=\"doc-toc\">");
                    sb.Append("<p class=\"").Append(ClassOf("TOC Heading")).Append("\"><b>").Append(Escape(toc.Title)).Append("</b></p><ul>");
                    var ids = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var entry in DocumentOutline.Of(_document).Where(e => e.Level <= toc.Levels))
                    {
                        var slug = Hyperlinks.Slug(entry.Text);
                        var id = slug;
                        for (var n = 2; !ids.Add(id); n++) id = slug + "-" + n;
                        sb.Append("<li style=\"padding-left:").Append(Number((entry.Level - 1) * 12)).Append("pt\"><a href=\"#").Append(Attribute(id)).Append("\">")
                          .Append(Escape(entry.Shown ?? entry.Text)).Append("</a></li>");
                    }
                    return sb.Append("</ul></nav>").ToString();
                }
                if (run.StatBlock is { } block)
                    return "<div class=\"sw-statblock\">" + string.Concat(block.PlainText().Split('\n').Select(l => "<p>" + Escape(l) + "</p>")) + "</div>";
                // A bibliography (Phase 58): an entry a paragraph, Word's hanging indent, its titles in italics.
                if (run.IsBibliography)
                    return "<div class=\"sw-bibliography\">" + string.Concat(Citations.Entries(_document).Select(e =>
                        "<p style=\"margin-left:36pt;text-indent:-36pt\">" + string.Concat(e.Select(part => part.Italic ? "<i>" + Escape(part.Text) + "</i>" : Escape(part.Text))) + "</p>")) + "</div>";
                if (run.Index is { } index)
                    return "<div class=\"sw-index\">" + string.Concat(Indexing.Plain(_document.Paragraphs, index).Select(e =>
                        "<p style=\"margin-left:" + Number(e.Level * 12) + "pt\">" + Escape(e.Text) + "</p>")) + "</div>";
            }
            return null;
        }

        public string Text => _out.ToString();

        /// <summary>Paragraphs in order, a table at <paramref name="depth"/> written whole where it starts.</summary>
        public void Blocks(IReadOnlyList<int> paragraphs, int depth)
        {
            for (var k = 0; k < paragraphs.Count; k++)
            {
                var index = paragraphs[k];
                if (_tables.FirstOrDefault(t => t.Depth == depth && t.FirstParagraph == index) is { } table)
                {
                    CloseLists(-1);
                    Table(table);
                    while (k + 1 < paragraphs.Count && paragraphs[k + 1] <= table.LastParagraph) k++;
                    continue;
                }
                Paragraph(_document.Paragraphs[index]);
            }
        }

        private void Table(TableRegion table)
        {
            var border = $"border:{Number(table.Format.BorderWidth)}pt solid {table.Format.BorderColor}";
            _out.Append("<table style=\"border-collapse:collapse;").Append(border)
                .Append(table.Format.Fit == TableFit.Window ? ";width:100%" : "").Append("\">");   // AutoFit to window (Phase 61)
            for (var row = 0; row < table.RowCount; row++)
            {
                // A row's height (Phase 60): CSS has only "at least", which a row of exactly its height is too, its text fitting.
                var height = table.Format.RowHeightOf(row);
                _out.Append(Math.Abs(height) >= 0.05 ? $"<tr style=\"height:{Number(Math.Abs(height))}pt\">" : "<tr>");
                for (var column = 0; column < table.ColumnCount; column++)
                {
                    if (!table.IsAnchor(row, column) || table.CellAt(row, column) is not { } cell) continue;
                    var header = table.Format.IsHeaderRow(row);
                    _out.Append(header ? "<th" : "<td");
                    if (cell.RowSpan > 1) _out.Append(" rowspan=\"").Append(cell.RowSpan).Append('"');
                    if (cell.ColumnSpan > 1) _out.Append(" colspan=\"").Append(cell.ColumnSpan).Append('"');
                    // A styled table's cell (Phase 61.2): its style's rules, fill and lettering, as drawn.
                    var look = TableStyles.Find(table.Format.StyleName, _document.TableStyles) is { } style
                        ? TableStyles.LookOf(style, table.Format.ShownLook, table.RowCount, table.ColumnCount, cell) : null;
                    static string Rule(StyleBorder b) => b.Shown ? $"{Number(b.Width)}pt {(b.Kind == BorderStyle.Double ? "double" : b.Kind == BorderStyle.Dotted ? "dotted" : b.Kind == BorderStyle.Dashed ? "dashed" : "solid")} {b.Colour}" : "none";
                    _out.Append(" style=\"");
                    if (look != null)
                        _out.Append("border-top:").Append(Rule(look.Top)).Append(";border-left:").Append(Rule(look.Left))
                            .Append(";border-bottom:").Append(Rule(look.Bottom)).Append(";border-right:").Append(Rule(look.Right));
                    else _out.Append(border);
                    _out.Append(";padding:").Append(Number(table.Format.VerticalPadding)).Append("pt ").Append(Number(table.Format.CellPadding)).Append("pt;vertical-align:top");
                    if (look?.Fill is { } fill) _out.Append(";background:").Append(fill);
                    else if (look == null && header && table.Format.HeaderShading.Length > 0) _out.Append(";background:").Append(table.Format.HeaderShading);
                    if (look?.Bold is { } bold) _out.Append(";font-weight:").Append(bold ? "bold" : "normal");
                    if (look?.Colour is { } colour) _out.Append(";color:").Append(colour);
                    _out.Append("\">");
                    Blocks(table.Cell(row, column), table.Depth + 1);
                    CloseLists(-1);
                    _out.Append(header ? "</th>" : "</td>");
                }
                _out.Append("</tr>");
            }
            _out.Append("</table>");
        }

        /// <summary>
        /// A paragraph with a drop cap (Phase 48): its letter floated left, as
        /// tall as its lines (in the margin, hung out into it), then the rest.
        /// Null for a paragraph without one.
        /// </summary>
        private string? DropCapRuns(Paragraph paragraph)
        {
            if (paragraph.Format.DropCap is not { } drop || paragraph.Runs.Count == 0 || paragraph.Runs[0] is not { IsObject: false, Length: > 0 } first ||
                char.IsWhiteSpace(first.Text[0]))
                return null;
            var lines = Math.Clamp(drop.Lines, 1, DropCap.MaximumLines);
            var size = ((lines - 1) * first.Format.FontSize * 1.17 + first.Format.FontSize * 0.69) / 0.69;
            var css = $"float:left;font-size:{Number(size)}pt;line-height:0.8;margin-right:{Number(drop.Distance + 2)}pt" +
                      (drop.Kind == DropCapKind.InMargin ? $";margin-left:-{Number(size * 0.75)}pt" : "") +
                      (drop.Font != null ? $";font-family:'{drop.Font.Replace("'", "")}'" : "");
            var rest = new Paragraph((first.Length > 1 ? new[] { first.Slice(1, first.Length - 1) } : Array.Empty<Run>()).Concat(paragraph.Runs.Skip(1)).ToList(), paragraph.Format);
            return "<span style=\"" + css + "\">" + Escape(first.Text[..1]) + "</span>" + Runs(rest);
        }

        /// <summary>Each list paragraph's marker as #Writer shows it (Phase 46), by the paragraph.</summary>
        private Dictionary<Paragraph, string>? _markers;

        private string MarkerOf(Paragraph paragraph)
        {
            if (_markers == null)
            {
                var markers = _document.ListMarkers();
                _markers = new Dictionary<Paragraph, string>(ReferenceEqualityComparer.Instance);
                for (var i = 0; i < _document.Paragraphs.Count; i++) _markers[_document.Paragraphs[i]] = markers[i];
            }
            return _markers.TryGetValue(paragraph, out var marker) ? marker : "";
        }

        private void Paragraph(Paragraph paragraph)
        {
            var format = paragraph.Format;
            // (A numbered heading is a heading, with its number: below.)
            if (format.IsList && !format.ListFromStyle)
            {
                OpenList(format.List, format.ListLevel);
                // A list's own number: its value when it is a plain 3., else its marker as words, the list's numbers not shown.
                var marker = format.ListId != null && format.List == ListKind.Number ? MarkerOf(paragraph) : "";
                var plainNumber = System.Text.RegularExpressions.Regex.Match(marker, @"^(\d+)\.$");
                var style = _page != null
                    ? " class=\"" + ClassOf(format.StyleName) + "\"" + Differences(ParagraphCss(format, list: true), ParagraphCss(_document.Styles.Get(format.StyleName).Paragraph, list: true))
                    : Style(format, list: true);
                if (style.Length == 0) style = " style=\"\"";
                if (!plainNumber.Success && marker.Length > 0) style = style.Replace("style=\"", "style=\"list-style-type:none;");
                _out.Append("<li").Append(style);
                if (plainNumber.Success) _out.Append(" value=\"").Append(plainNumber.Groups[1].Value).Append('"');
                _out.Append('>');
                if (!plainNumber.Success && marker.Length > 0) _out.Append(Escape(marker)).Append(' ');
                _out.Append(Runs(paragraph)).Append("</li>");
                return;
            }

            CloseLists(-1);
            if (_page != null && ObjectBlock(paragraph) is { } block)
            {
                _out.Append(block).Append('\n');
                return;
            }
            // A heading by its style's outline level: h1 to h6, the deeper ones h6.
            var level = format.StyleName == "Title" ? 1 : format.InTable ? 0 : _document.Styles.Get(format.StyleName).OutlineLevel;
            var tag = level > 0 ? "h" + Math.Min(6, level) : "p";
            var runs = DropCapRuns(paragraph) ?? Runs(paragraph);
            if (format.IsList && format.ListFromStyle && MarkerOf(paragraph) is { Length: > 0 } number) runs = Escape(number) + " " + runs;   // a numbered heading's number
            _out.Append('<').Append(tag);
            if (_page != null)
            {
                // A page: the style's class, what this paragraph changes, and a heading's id.
                if (level > 0 && format.StyleName != "Title") _out.Append(" id=\"").Append(Attribute(IdFor(paragraph))).Append('"');
                _out.Append(" class=\"").Append(ClassOf(format.StyleName)).Append('"')
                    .Append(Differences(ParagraphCss(format, list: false), ParagraphCss(_document.Styles.Get(format.StyleName).Paragraph, list: false)));
            }
            else _out.Append(Style(format, list: false));
            _out.Append('>')
                .Append(runs.Length == 0 ? "<br>" : runs)   // an empty paragraph still takes its line
                .Append("</").Append(tag).Append('>');
            if (_page != null) _out.Append('\n');
        }

        /// <summary>Lists open to <paramref name="level"/>, of this kind: deeper ones closed, a new one opened as needed.</summary>
        private void OpenList(ListKind kind, int level)
        {
            CloseLists(level);
            if (_lists.Count > 0 && _lists[^1].Level == level && _lists[^1].Kind != kind) CloseLists(level - 1);
            while (_lists.Count == 0 || _lists[^1].Level < level)
            {
                var next = _lists.Count == 0 ? Math.Min(level, 0) : _lists[^1].Level + 1;
                _lists.Add((kind, next));
                _out.Append(kind == ListKind.Number ? "<ol>" : "<ul>");
            }
        }

        /// <summary>Closes the lists deeper than <paramref name="level"/> (-1 for all).</summary>
        public void CloseLists(int level)
        {
            while (_lists.Count > 0 && _lists[^1].Level > level)
            {
                _out.Append(_lists[^1].Kind == ListKind.Number ? "</ol>" : "</ul>");
                _lists.RemoveAt(_lists.Count - 1);
            }
        }

        private static string Style(ParagraphFormat format, bool list)
        {
            var css = new List<string> { $"margin:{Number(format.SpaceBefore)}pt {Number(format.IndentRight)}pt {Number(format.SpaceAfter)}pt {Number(list ? 0 : format.IndentLeft)}pt" };
            if (!list && Math.Abs(format.FirstLineIndent) > 0.01) css.Add($"text-indent:{Number(format.FirstLineIndent)}pt");
            var align = format.Alignment switch
            {
                ParagraphAlignment.Center => "center",
                ParagraphAlignment.Right => "right",
                ParagraphAlignment.Justify => "justify",
                _ => null,
            };
            if (align != null) css.Add("text-align:" + align);
            if (format.KeepWithNext) css.Add("break-after:avoid");
            if (format.KeepTogether) css.Add("break-inside:avoid");
            if (!format.WidowControl) css.Add("widows:1;orphans:1");   // CSS's own default is two of each, as Word's
            return " style=\"" + string.Join(";", css) + "\"";
        }

        private string Runs(Paragraph paragraph)
        {
            var sb = new StringBuilder();
            string? link = null;
            foreach (var run in paragraph.Runs)
            {
                var address = run.Format.Link;
                if (address != link)
                {
                    if (link != null) sb.Append("</a>");
                    if (address != null)
                        sb.Append("<a href=\"").Append(Attribute(Hyperlinks.IsInternal(address) ? "#" + Hyperlinks.Slug(Hyperlinks.HeadingName(address)) : address)).Append("\">");
                    link = address;
                }

                if (run.Image is { } image)
                {
                    if (image.Data.Length > 0)
                    {
                        sb.Append("<img src=\"data:").Append(MimeOf(image.Data)).Append(";base64,").Append(image.Data);
                        if (_page != null) sb.Append("\" alt=\"").Append(Attribute(image.AltText));
                        sb.Append("\" style=\"width:").Append(Number(image.Width)).Append("pt;height:").Append(Number(image.Height)).Append("pt");
                        // Floated, the text round it, as on the page.
                        if (_page != null && image.Wrap != ImageWrap.None)
                            sb.Append(";float:").Append(image.Wrap == ImageWrap.Left ? "left;margin:0 9pt 6pt 0" : "right;margin:0 0 6pt 9pt");
                        sb.Append("\">");
                    }
                    continue;
                }
                if (_page != null && run.Note is { } note)
                {
                    var number = note.Kind == NoteKind.Endnote ? ++_endnotes : ++_footnotes;
                    var prefix = note.Kind == NoteKind.Endnote ? "en" : "fn";
                    _notes.Add((note.Kind, number, note));
                    sb.Append("<sup><a href=\"#").Append(prefix).Append(number).Append("\" id=\"").Append(prefix).Append("ref").Append(number)
                      .Append("\" class=\"sw-note-ref\" role=\"doc-noteref\">")
                      .Append(note.Kind == NoteKind.Endnote ? PageNumbering.Format(number, PageNumberFormat.LowerRoman) : number.ToString(CultureInfo.InvariantCulture)).Append("</a></sup>");
                    continue;
                }
                if (_page != null && run.Equation is { } drawn)
                {
                    var markup = _page.Equation?.Invoke(paragraph, run);
                    sb.Append(drawn.Display ? "<span class=\"sw-equation\" style=\"display:block;text-align:center\">" : "<span class=\"sw-equation\">")
                      .Append(markup ?? Escape(drawn.Display ? "\\[" + drawn.Latex + "\\]" : "\\(" + drawn.Latex + "\\)")).Append("</span>");
                    continue;
                }
                if (_page != null && run.CrossRef is { } reference)
                {
                    sb.Append(Lettered(CrossReferences.Shown(_document, _document.Paragraphs.ToList().IndexOf(paragraph) is var at and >= 0 ? at : 0, reference, _ => null), run.Format, paragraph));
                    continue;
                }
                if (_page != null && run.IsIndexMark) continue;

                var text = run.Sequence is { } sequence ? NextSequence(sequence)
                    : run.DateField is { } date ? DateFields.Shown(date, _document.Properties)
                    : run.Citation is { } citation ? Citations.Shown(_document, citation)
                    : run.IsObject
                    ? _objectText?.Invoke(paragraph, run) ?? (run.Equation is { } equation ? "$" + equation.Latex + "$" : "")
                    : run.Text;
                if (text.Length > 0) sb.Append(Lettered(text, run.Format, paragraph));
            }
            if (link != null) sb.Append("</a>");
            return sb.ToString();
        }

        /// <summary>
        /// Text in its lettering: emphasis as tags; the font, size and colours as
        /// style, every one for the clipboard, on a page only where they differ
        /// from the paragraph's style.
        /// </summary>
        private string Lettered(string text, CharacterFormat f, Paragraph? paragraph = null)
        {
            if (f.Hidden) return "";   // hidden text is not pasted where it would show
            if (_page != null && paragraph != null)
            {
                var style = _document.Styles.Get(paragraph.Format.StyleName).Character;
                var own = CharacterCss(f);
                var under = CharacterCss(style);
                // Emphasis the text turns on is a tag; what it turns off, or anything else it changes, style.
                foreach (var key in new[] { "font-weight", "font-style" })
                    if (own[key] != "normal" && under[key] == "normal") { own.Remove(key); under.Remove(key); }
                var tagged = Tagged(Escape(text), f with { Bold = f.Bold && !style.Bold, Italic = f.Italic && !style.Italic });
                var differs = Differences(own, under);
                return differs.Length == 0 ? tagged : "<span" + differs + ">" + tagged + "</span>";
            }
            var css = new List<string> { $"font-family:'{f.FontFamily.Replace("'", "")}'", $"font-size:{Number(f.FontSize)}pt" };
            if (f.Foreground.Length > 0) css.Add("color:" + f.Foreground);
            if (!string.IsNullOrEmpty(f.Highlight)) css.Add("background:" + f.Highlight);
            if (f.SmallCaps) css.Add("font-variant:small-caps");
            if (f.AllCaps) css.Add("text-transform:uppercase");
            return "<span style=\"" + Attribute(string.Join(";", css)) + "\">" + Tagged(Escape(text), f) + "</span>";
        }

        /// <summary>Markup with its emphasis as tags: bold, italic, underlined (in its style and colour), struck through, raised or lowered.</summary>
        private static string Tagged(string inner, CharacterFormat f)
        {
            if (f.Bold) inner = "<b>" + inner + "</b>";
            if (f.Italic) inner = "<i>" + inner + "</i>";
            if (f.Underline)
            {
                // CSS's own styles; "thick" and "words" are a plain line.
                var style = f.UnderlineStyle switch
                {
                    UnderlineStyle.Double => "double",
                    UnderlineStyle.Dotted => "dotted",
                    UnderlineStyle.Dashed => "dashed",
                    UnderlineStyle.Wavy => "wavy",
                    _ => "",
                };
                var decoration = (style.Length > 0 ? "text-decoration-style:" + style : "") +
                                 (f.UnderlineColour.Length > 0 ? (style.Length > 0 ? ";" : "") + "text-decoration-color:" + f.UnderlineColour : "");
                inner = decoration.Length > 0
                    ? "<u style=\"" + Attribute(decoration) + "\">" + inner + "</u>"
                    : "<u>" + inner + "</u>";
            }
            if (f.Strikethrough) inner = "<s>" + inner + "</s>";
            if (f.Position == VerticalPosition.Superscript) inner = "<sup>" + inner + "</sup>";
            else if (f.Position == VerticalPosition.Subscript) inner = "<sub>" + inner + "</sub>";
            return inner;
        }
    }

    /// <summary>Text made safe for HTML: a line break as &lt;br&gt;, runs of spaces kept, a tab as wide spaces.</summary>
    public static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length);
        var previous = '\0';
        foreach (var c in text)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\t': sb.Append("&emsp;&emsp;"); break;
                case TextDocument.LineBreak: sb.Append("<br>"); break;
                case ' ' when previous == ' ': sb.Append("&nbsp;"); break;
                default: sb.Append(c); break;
            }
            previous = c;
        }
        return sb.ToString();
    }

    private static string Attribute(string value) => value.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;");

    private static string Number(double value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);

    /// <summary>A picture's type, from its first bytes; PNG unless it says otherwise.</summary>
    private static string MimeOf(string base64)
    {
        if (base64.StartsWith("/9j/", StringComparison.Ordinal)) return "image/jpeg";
        if (base64.StartsWith("R0lG", StringComparison.Ordinal)) return "image/gif";
        if (base64.StartsWith("Qk", StringComparison.Ordinal)) return "image/bmp";
        if (base64.StartsWith("PHN2Zy", StringComparison.Ordinal) || base64.StartsWith("PD94bWw", StringComparison.Ordinal)) return "image/svg+xml";
        return "image/png";
    }
}

/// <summary>How a web page is written (Phase 57).</summary>
public sealed record HtmlPageOptions
{
    /// <summary>The page's title when the document has none of its own: its file's name.</summary>
    public string Title { get; init; } = "";

    /// <summary>An equation's markup, as an SVG drawing of it, say; null for its LaTeX as text.</summary>
    public Func<Paragraph, Run, string?>? Equation { get; init; }

    /// <summary>The document as #Writer saves it, kept in the page so #Writer opens it again whole; null for none (Word's "filtered").</summary>
    public string? Embedded { get; init; }
}

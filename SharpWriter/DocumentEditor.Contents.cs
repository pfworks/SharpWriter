using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using SharpWriter.Model;

namespace SharpWriter;

// The table of contents in the document (13.3). It is one object character
// in its own paragraph, so the text after it never moves as headings come and
// go — undo keeps working. Its line is one row tall and holds the caret; the
// rest of its rows (its title, then a row a heading) are placed after it by
// the layout, a row at a time, going on to the next column or page as each
// fills, and drawn from that placement. The headings are read afresh at every
// layout, and the page numbers from where they landed: always live.
public partial class DocumentEditor
{
    /// <summary>One row of a table of contents, where it was placed.</summary>
    private sealed class ContentsRow
    {
        public int Offset;          // the contents' character
        public TocContent Toc = new();
        public int Entry;           // an index into _outline; TitleRow or EmptyRow otherwise
        public Rect Bounds;
        public int Page = -1;
        public CharacterFormat Format = CharacterFormat.Default;
    }

    private const int TitleRow = -1;
    private const int EmptyRow = -2;

    private readonly List<ContentsRow> _contentsRows = new();

    /// <summary>The document's headings as of this layout.</summary>
    private IReadOnlyList<OutlineEntry> _outline = Array.Empty<OutlineEntry>();

    /// <summary>Each heading paragraph's page number as printed, as of this layout.</summary>
    private readonly Dictionary<int, string> _headingPages = new();

    /// <summary>
    /// The rows a table of contents has: its title, then a row a heading, or a
    /// note that there are none. The document's own Title is not listed, as Word
    /// leaves it out; the navigation pane shows it.
    /// </summary>
    private List<int> ContentsEntries(TocContent toc)
    {
        var rows = new List<int> { TitleRow };
        if (toc.Caption is { } label)
            rows.AddRange(Enumerable.Range(0, FiguresOf(label).Count));
        else
            for (var e = 0; e < _outline.Count; e++)
                if (ListedInContents(_document, _outline[e], toc)) rows.Add(e);
        if (rows.Count == 1) rows.Add(EmptyRow);
        return rows;
    }

    /// <summary>A table of figures' entries, by their label, as of this layout: each caption as a one-level entry.</summary>
    private readonly Dictionary<string, IReadOnlyList<OutlineEntry>> _figures = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<OutlineEntry> FiguresOf(string label)
    {
        if (!_figures.TryGetValue(label, out var list))
            _figures[label] = list = Captions.Of(_document.Paragraphs, label).Select(c => new OutlineEntry(c.Paragraph, 1, c.Text, c.Paragraph + 1)).ToList();
        return list;
    }

    /// <summary>The heading or caption a contents row lists, or null for its title or its note of none.</summary>
    private OutlineEntry? EntryOf(ContentsRow row)
    {
        if (row.Entry < 0) return null;
        var list = row.Toc.Caption is { } label ? FiguresOf(label) : _outline;
        return row.Entry < list.Count ? list[row.Entry] : null;
    }

    /// <summary>Whether a heading has a row in a table of contents (see <see cref="DocumentOutline.ListedInContents"/>).</summary>
    public static bool ListedInContents(TextDocument document, OutlineEntry entry, TocContent toc) =>
        DocumentOutline.ListedInContents(document, entry, toc);

    /// <summary>
    /// Each heading's page number as this layout placed it, for the exporters'
    /// cached entries; empty in draft view, which has no pages.
    /// </summary>
    public IReadOnlyDictionary<int, string> HeadingPageNumbers
    {
        get
        {
            EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
            return new Dictionary<int, string>(_headingPages);
        }
    }

    /// <summary>
    /// Where each heading starts as laid out: its page and the top of its first
    /// line on that page, for a PDF's bookmarks and its contents' links. None
    /// in draft view, which has no pages.
    /// </summary>
    public IReadOnlyList<(OutlineEntry Heading, int Page, double Top)> HeadingPlaces()
    {
        var places = new List<(OutlineEntry, int, double)>();
        foreach (var entry in _outline)
        {
            var line = _lines.FirstOrDefault(l => l.Para == entry.Paragraph);
            if (line == null || line.Page < 0 || line.Page >= _pages.Count) continue;
            places.Add((entry, line.Page, line.Y - _pages[line.Page].Paper.Y));
        }
        return places;
    }

    /// <summary>
    /// Each table of contents entry as laid out: its page, its box on that
    /// page, and the heading paragraph it lists — a PDF links one to the other.
    /// </summary>
    public IReadOnlyList<(int Page, Rect Bounds, int Heading)> ContentsLinks()
    {
        var links = new List<(int, Rect, int)>();
        foreach (var row in _contentsRows)
        {
            if (EntryOf(row) is not { } entry || row.Page < 0 || row.Page >= _pages.Count) continue;
            var paper = _pages[row.Page].Paper;
            links.Add((row.Page, row.Bounds.Translate(new Vector(-paper.X, -paper.Y)), entry.Paragraph));
        }
        return links;
    }

    /// <summary>The table of contents in a paragraph, and where its character is, or null.</summary>
    private (TocContent Toc, int Offset, CharacterFormat Format)? ContentsIn(int paragraphIndex)
    {
        var inner = 0;
        foreach (var run in Laid[paragraphIndex].Runs)
        {
            if (run.Toc is { } toc) return (toc, _paras[paragraphIndex].Start + inner, run.Format);
            inner += run.Length;
        }
        return null;
    }

    /// <summary>
    /// After a paragraph's lines are placed: if it holds a table of contents,
    /// its first row is that line, and the rest go below it, each calling
    /// <paramref name="room"/> first, which may move on to a new column or page
    /// and returns where the row goes. Returns how far down the rows went.
    /// </summary>
    private double PlaceContentsRows(int paragraphIndex, Func<double, (double X, double Y, double Width, int Page)> room, Action<double> used)
    {
        if (ContentsIn(paragraphIndex) is not { } contents) return 0;
        var line = _lines.LastOrDefault(l => l.Para == paragraphIndex && l.AbsStart <= contents.Offset && contents.Offset < Math.Max(l.AbsEnd, l.AbsStart + 1));
        if (line == null) return 0;

        var entries = ContentsEntries(contents.Toc);
        var height = line.Height;
        var indent = Laid[paragraphIndex].Format.EffectiveIndentLeft * Scale;
        _contentsRows.Add(new ContentsRow
        {
            Offset = contents.Offset, Toc = contents.Toc, Entry = entries[0], Format = contents.Format, Page = line.Page,
            Bounds = new Rect(line.X, line.Y, Math.Max(10, line.Clip.Right - line.X), height),
        });

        var total = 0.0;
        for (var k = 1; k < entries.Count; k++)
        {
            var (x, y, width, page) = room(height);
            _contentsRows.Add(new ContentsRow
            {
                Offset = contents.Offset, Toc = contents.Toc, Entry = entries[k], Format = contents.Format, Page = page,
                Bounds = new Rect(x + indent, y, Math.Max(10, width - indent), height),
            });
            used(height);
            total += height;
        }
        return total;
    }

    /// <summary>Each heading's page number, now the pages are known; none in draft view.</summary>
    private void ResolveHeadingPages()
    {
        _headingPages.Clear();
        // Wanted by a table of contents, and by a cross-reference to a heading's page.
        if (_pages.Count == 0 || _contentsRows.Count == 0 && !CrossReferences.All(_document).Any(r => r.Reference.Kind == CrossRefKind.Page)) return;

        var numbers = PageNumbers();
        foreach (var entry in _outline)
            if (PageLabelOf(entry.Paragraph, numbers) is { } label) _headingPages[entry.Paragraph] = label;
        // And each caption a table of figures lists.
        foreach (var figures in _figures.Values)
            foreach (var entry in figures)
                if (PageLabelOf(entry.Paragraph, numbers) is { } label) _headingPages[entry.Paragraph] = label;
    }

    /// <summary>The page a paragraph starts on, as its section numbers it; null when it is on none (draft view).</summary>
    private string? PageLabelOf(int paragraph, int[]? numbers = null)
    {
        var line = _lines.FirstOrDefault(l => l.Para == paragraph);
        if (line == null || line.Page < 0 || line.Page >= _pages.Count) return null;
        var section = _sections[Math.Clamp(_pages[line.Page].Section, 0, _sections.Count - 1)];
        return PageNumbering.Format((numbers ?? PageNumbers())[line.Page], section.Format.PageNumberFormat);
    }

    /// <summary>Draws the contents' rows on screen, or one sheet's when printing (no selection then).</summary>
    private void DrawContents(DrawingContext context, Rect? sheet = null)
    {
        if (_contentsRows.Count == 0) return;
        var (selStart, selLength) = Selection;

        foreach (var row in _contentsRows)
        {
            if (sheet is { } paper)
            {
                if (row.Bounds.Bottom <= paper.Y || row.Bounds.Y >= paper.Bottom) continue;
            }
            else if (!OnScreen(row.Bounds.Y, row.Bounds.Bottom)) continue;

            var selected = sheet == null && selLength > 0 && selStart <= row.Offset && row.Offset < selStart + selLength;
            DrawContentsRow(context, row, selected);
        }
    }

    private void DrawContentsRow(DrawingContext context, ContentsRow row, bool selected)
    {
        var scale = Scale;
        var bounds = row.Bounds;
        if (selected) context.FillRectangle(InTextMode ? PaletteBrush(_textPalette.SelectionBackground) : SelectionBrush ?? Brushes.CornflowerBlue, bounds);

        var format = row.Entry == TitleRow ? row.Format with { Bold = true } : row.Format;
        var brush = selected
            ? (InTextMode ? PaletteBrush(_textPalette.SelectionForeground) : SelectionForeground ?? Brushes.White)
            : BrushFor(format);
        var typeface = TypefaceFor(format);
        var size = format.FontSize * scale;

        string text;
        var level = 1;
        string? number = null;
        switch (row.Entry)
        {
            case TitleRow: text = row.Toc.Title; break;
            case EmptyRow:
                text = row.Toc.Caption is { } none
                    ? $"No captions labelled \"{none}\" yet: Insert ▸ Caption makes one."
                    : "No headings yet: give a paragraph a Heading style to list it here.";
                format = format with { Italic = true };
                typeface = TypefaceFor(format);
                break;
            default:
                var entry = EntryOf(row)!;
                text = entry.Shown;
                level = entry.Level;
                number = _headingPages.TryGetValue(entry.Paragraph, out var page) ? page : null;
                break;
        }

        if (InTextMode)
        {
            // On the grid, whole cells: indent, text, a run of dots, the number.
            var cell = TextCell.Width;
            var cells = Math.Max(1, (int)Math.Floor(bounds.Width / cell));
            var indentCells = row.Entry >= 0 ? (level - 1) * 2 : 0;
            var line = new string(' ', indentCells) + text;
            if (number != null)
            {
                var room = cells - number.Length - 1;
                if (line.Length > room - 2) line = line[..Math.Max(0, room - 3)] + "…";
                line = line + " " + new string('.', Math.Max(1, room - line.Length - 1)) + " " + number;
            }
            if (line.Length > cells) line = line[..cells];
            var grid = new TextLayout(line, new Typeface(TextModeFont), TextFontPoints * scale, brush, letterSpacing: TextLetterSpacing);
            grid.Draw(context, new Point(bounds.X, bounds.Y + (bounds.Height - grid.Height) / 2));
            return;
        }

        var indent = row.Entry >= 0 ? (level - 1) * 18 * scale : 0;
        var numberLayout = number == null ? null : new TextLayout(number, typeface, size, brush);
        var numberWidth = numberLayout?.Width ?? 0;
        var maxText = Math.Max(10, bounds.Width - indent - numberWidth - (number == null ? 0 : 24 * scale));
        var textLayout = new TextLayout(text, typeface, size, brush, maxWidth: maxText, maxLines: 1, textTrimming: TextTrimming.CharacterEllipsis);
        var y = bounds.Y + (bounds.Height - textLayout.Height) / 2;
        textLayout.Draw(context, new Point(bounds.X + indent, y));

        if (numberLayout != null)
        {
            var numberX = bounds.Right - numberWidth;
            numberLayout.Draw(context, new Point(numberX, y));

            // Dot leaders, from the text to the number, along the baseline: dots
            // drawn as dots. (A dashed line of near-zero dashes looks the same on
            // screen, but printing to XPS drops dashes that short.)
            var from = bounds.X + indent + textLayout.WidthIncludingTrailingWhitespace + 6 * scale;
            var to = numberX - 6 * scale;
            if (to > from)
            {
                var baseline = y + textLayout.Baseline;
                var dot = Math.Max(1, 1.1 * scale);
                var step = dot * 3.3;
                for (var x = from + dot / 2; x <= to - dot / 2; x += step)
                    context.DrawEllipse(brush, null, new Point(x, baseline - dot / 2), dot / 2, dot / 2);
            }
        }
    }

    /// <summary>The contents row under a point, or null.</summary>
    private ContentsRow? ContentsRowAt(Point point) => _contentsRows.FirstOrDefault(r => r.Bounds.Contains(point));

    /// <summary>
    /// A click on a table of contents: Ctrl+click on an entry goes to its
    /// heading, as in Word; any other click selects the table of contents.
    /// True if the click was on one.
    /// </summary>
    private bool ClickContents(Point point, bool ctrl)
    {
        if (ContentsRowAt(point) is not { } row) return false;
        if (ctrl && EntryOf(row) is { } entry)
        {
            GoToParagraph(entry.Paragraph);
            return true;
        }
        SetSelection(row.Offset, row.Offset + 1);
        return true;
    }

    /// <summary>
    /// Inserts a table of contents at the caret, in a paragraph of its own: the
    /// paragraph is split before and after it as needed. One undo step.
    /// </summary>
    public void InsertContents(TocContent toc) =>
        InsertAlone(Run.ForToc(toc, _document.Styles.Get(StyleSheet.NormalStyle).Character));

    /// <summary>The table of contents the caret is on, if it is on one.</summary>
    public TocContent? CurrentContents
    {
        get
        {
            var (start, length) = Selection;
            foreach (var at in new[] { start, start - 1 })
                if (at >= 0 && at < _document.Length && _document.Paragraphs[_document.Locate(at).Index] is var p)
                {
                    var (index, inner) = _document.Locate(at);
                    var offset = 0;
                    foreach (var run in _document.Paragraphs[index].Runs)
                    {
                        if (inner >= offset && inner < offset + run.Length && run.Toc != null) return run.Toc;
                        offset += run.Length;
                    }
                }
            return null;
        }
    }

    /// <summary>What a table of contents copies as, to another program: its title and entries.</summary>
    private string ContentsText(TocContent toc) =>
        string.Join("\n", new[] { toc.Title }.Concat((toc.Caption is { } label ? FiguresOf(label) : _outline.Where(e => ListedInContents(_document, e, toc)))
            .Select(e => new string(' ', (e.Level - 1) * 2) + e.Shown +
                         (_headingPages.TryGetValue(e.Paragraph, out var p) ? "\t" + p : ""))));
}

/// <summary>
/// The table of contents' one character in its line: one row tall, drawing
/// nothing. The editor draws every row, this one's included, from where the
/// layout placed them.
/// </summary>
public sealed class ContentsTextRun : DrawableTextRun
{
    public ContentsTextRun(TextRunProperties properties, double width)
    {
        Properties = properties;
        var em = properties.FontRenderingEmSize;
        Size = new Size(Math.Max(1, width), em * 1.45);
        Baseline = em * 1.1;
    }

    public override Size Size { get; }
    public override TextRunProperties Properties { get; }
    public override double Baseline { get; }
    public override void Draw(DrawingContext drawingContext, Point origin) { }
}

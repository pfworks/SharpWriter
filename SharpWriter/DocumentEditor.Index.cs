using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using SharpWriter.Model;

namespace SharpWriter;

// The index (Phase 45). Like the table of contents, it is one object character
// in its own paragraph, a thin row that holds the caret; its entries are
// built afresh from the marks at every layout and placed below it by the
// layout, in columns: each page's columns filled down in turn, and the last
// page's balanced, as Word sets them. The pages come from where the marks
// landed in the last layout; when this one moves one, the layout runs again.
public partial class DocumentEditor
{
    /// <summary>One row of an index, where it was placed: a letter heading, an entry (its lines as wrapped), or the note that there are none.</summary>
    private sealed class IndexRow
    {
        public int Offset;                  // the index's character
        public IndexContent Index = new();
        public IndexLine? Line;             // null for the note of none
        public IReadOnlyList<string> Lines = Array.Empty<string>();
        public double LineHeight;
        public Rect Bounds;
        public int Page = -1;
        public CharacterFormat Format = CharacterFormat.Default;
    }

    private readonly List<IndexRow> _indexRows = new();

    /// <summary>Each mark's page as printed, by its offset, from the last layout: what this layout's index shows.</summary>
    private Dictionary<int, string> _indexPages = new();

    /// <summary>Gap between an index's columns, in points.</summary>
    private const double IndexGap = 18;

    /// <summary>Points a level indents an entry by, and its wrapped lines by one more: Word's Index styles.</summary>
    private const double IndexStep = 12;

    /// <summary>The index in a paragraph, and where its character is, or null.</summary>
    private (IndexContent Index, int Offset, CharacterFormat Format)? IndexIn(int paragraphIndex)
    {
        var inner = 0;
        foreach (var run in Laid[paragraphIndex].Runs)
        {
            if (run.Index is { } index) return (index, _paras[paragraphIndex].Start + inner, run.Format);
            inner += run.Length;
        }
        return null;
    }

    /// <summary>The index's lines as of this layout, by whether it has letter headings.</summary>
    private readonly Dictionary<bool, IReadOnlyList<IndexLine>> _indexLines = new();

    private IReadOnlyList<IndexLine> IndexLinesOf(IndexContent index)
    {
        if (!_indexLines.TryGetValue(index.LetterHeadings, out var lines))
            _indexLines[index.LetterHeadings] = lines = Indexing.Build(_document.Paragraphs, index.LetterHeadings);
        return lines;
    }

    private string? IndexPageOf(int mark) => _indexPages.TryGetValue(mark, out var page) ? page : null;

    /// <summary>Each index mark's page as this layout placed it, by its offset, for the exporters' index entries; empty in draft view or with no index.</summary>
    public IReadOnlyDictionary<int, string> IndexPageNumbers
    {
        get
        {
            EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
            return new Dictionary<int, string>(_indexPages);
        }
    }

    /// <summary>
    /// Each row of the index as laid out: its page (-1 in draft view), its box,
    /// its lines as shown and its level (0 for a letter heading). The index's
    /// own thin row is left out.
    /// </summary>
    public IReadOnlyList<(int Page, Rect Bounds, IReadOnlyList<string> Lines, int Level)> IndexRowsLaid()
    {
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        return _indexRows.Where(r => r.Lines.Count > 0)
                         .Select(r => (r.Page, r.Bounds, r.Lines, r.Line is { Heading: false } l ? l.Level : 0)).ToList();
    }

    /// <summary>A width on screen: in text mode, whole cells.</summary>
    private double IndexWidth(string text, CharacterFormat format) =>
        InTextMode ? text.Length * TextCell.Width
                   : new TextLayout(text, TypefaceFor(format), format.FontSize * Scale, Brushes.Black).WidthIncludingTrailingWhitespace;

    private double IndexLineHeight(CharacterFormat format) =>
        InTextMode ? TextCell.Height : new TextLayout("Ag", TypefaceFor(format), format.FontSize * Scale, Brushes.Black).Height;

    /// <summary>Words wrapped to a width: the first line to <paramref name="first"/>, the rest to <paramref name="rest"/>.</summary>
    private List<string> WrapIndex(string text, CharacterFormat format, double first, double rest)
    {
        var lines = new List<string>();
        var current = "";
        var width = first;
        foreach (var word in Regex.Split(text, @"(?<= )").Where(w => w.Length > 0))
        {
            var candidate = current + word;
            if (current.Length == 0 || IndexWidth(candidate.TrimEnd(), format) <= width) { current = candidate; continue; }
            lines.Add(current.TrimEnd());
            current = word;
            width = rest;
        }
        lines.Add(current.TrimEnd());
        return lines;
    }

    /// <summary>
    /// After a paragraph's lines are placed: if it holds an index, its rows go
    /// below, in its columns. <paramref name="free"/> is the height left in the
    /// slot (column or page), <paramref name="next"/> moves on to the next one,
    /// <paramref name="at"/> says where the slot's free part starts and
    /// <paramref name="use"/> takes height from it. Returns the height used.
    /// </summary>
    private double PlaceIndexRows(int paragraphIndex, Func<double> free, Action next,
                                  Func<(double X, double Y, double Width, int Page)> at, Action<double> use)
    {
        if (IndexIn(paragraphIndex) is not { } found) return 0;
        var (index, offset, format) = found;
        var own = _lines.LastOrDefault(l => l.Para == paragraphIndex && l.AbsStart <= offset && offset < Math.Max(l.AbsEnd, l.AbsStart + 1));
        if (own == null) return 0;
        // Its own thin row, selectable.
        _indexRows.Add(new IndexRow { Offset = offset, Index = index, Format = format, Page = own.Page, Bounds = new Rect(own.X, own.Y, Math.Max(10, own.Clip.Right - own.X), own.Height) });

        var scale = Scale;
        var columns = Math.Clamp(index.Columns, 1, 4);
        var gap = InTextMode ? 2 * TextCell.Width : IndexGap * scale;
        var lineHeight = IndexLineHeight(format);
        var slotWidth = at().Width;
        var columnWidth = Math.Max(20, (slotWidth - gap * (columns - 1)) / columns);
        var step = InTextMode ? 2 * TextCell.Width : IndexStep * scale;

        // Each row made, wrapped to its column.
        var lines = IndexLinesOf(index);
        var rows = new List<IndexRow>();
        if (lines.Count == 0)
            rows.Add(new IndexRow { Lines = WrapIndex("No index entries yet: Insert ▸ Mark Index Entry (Alt+Shift+X) marks one.", format with { Italic = true }, slotWidth, slotWidth) });
        foreach (var line in lines)
        {
            var text = line.Display(IndexPageOf, index.RightAlign);
            var indent = line.Heading ? 0 : (line.Level - 1) * step;
            rows.Add(new IndexRow
            {
                Line = line,
                // Right-aligned numbers take one line each, trimmed, as the contents' do.
                Lines = index.RightAlign || line.Heading ? new[] { text } : WrapIndex(text, format, columnWidth - indent, columnWidth - indent - step),
            });
        }
        foreach (var row in rows)
        {
            (row.Offset, row.Index, row.Format, row.LineHeight) = (offset, index, format, lineHeight);
            if (row.Line?.Heading == true && !InTextMode) row.LineHeight = lineHeight * 1.5;   // a little room above a letter
        }
        if (lines.Count == 0) columns = 1;
        double Height(IndexRow r) => r.Lines.Count * r.LineHeight;

        // Placed: while what is left will not fit this slot balanced, its
        // columns are filled down; then the rest, balanced.
        var total = 0.0;
        var k = 0;
        var moved = false;
        while (k < rows.Count)
        {
            var room = free();
            var (x, y, _, page) = at();
            var left = rows.Skip(k).Select(Height).ToList();
            var balanced = BalancedIndexHeight(left, columns);
            if (balanced <= room + 0.5 || double.IsInfinity(room))
            {
                var (taken, depth) = FillIndexColumns(rows, k, columns, balanced, x, y, columnWidth, gap, page, force: true);
                k += taken;
                use(depth);
                total += depth;
                break;
            }
            var (count, deepest) = FillIndexColumns(rows, k, columns, room, x, y, columnWidth, gap, page, force: moved);
            k += count;
            total += deepest;
            if (k < rows.Count) { next(); moved = true; }
            else use(deepest);
        }
        _indexRows.AddRange(rows);
        return total;
    }

    /// <summary>The least column height that holds every row, in order, in so many columns.</summary>
    private static double BalancedIndexHeight(IReadOnlyList<double> heights, int columns)
    {
        if (heights.Count == 0) return 0;
        var height = Math.Max(heights.Sum() / columns, heights.Max());
        var nudge = Math.Max(0.5, heights.Min() / 2);
        while (true)
        {
            int used = 1; var y = 0.0;
            foreach (var h in heights)
            {
                if (y > 0 && y + h > height + 0.01) { used++; y = 0; }
                y += h;
            }
            if (used <= columns) return height;
            height += nudge;
        }
    }

    /// <summary>
    /// Rows from <paramref name="from"/> down so many columns of a height, from
    /// a point; a column takes at least one when <paramref name="force"/>. Returns
    /// how many it took and the deepest column.
    /// </summary>
    private static (int Count, double Deepest) FillIndexColumns(List<IndexRow> rows, int from, int columns, double height,
                                                                 double x, double y, double columnWidth, double gap, int page, bool force)
    {
        var k = from;
        var deepest = 0.0;
        for (var c = 0; c < columns && k < rows.Count; c++)
        {
            var colY = 0.0;
            while (k < rows.Count)
            {
                var h = rows[k].Lines.Count * rows[k].LineHeight;
                if (colY + h > height + 0.01 && !(force && colY == 0)) break;
                rows[k].Bounds = new Rect(x + c * (columnWidth + gap), y + colY, columnWidth, h);
                rows[k].Page = page;
                colY += h;
                k++;
            }
            deepest = Math.Max(deepest, colY);
        }
        return (k - from, deepest);
    }

    /// <summary>
    /// Each mark's page now the pages are known; true when any differs from
    /// what the index showed, so the layout must run again. None in draft view.
    /// </summary>
    private bool ResolveIndexPages()
    {
        var now = new Dictionary<int, string>();
        if (_pages.Count > 0 && _indexRows.Count > 0)
        {
            var numbers = PageNumbers();
            foreach (var (_, offset, _) in Indexing.Marks(_document.Paragraphs))
                if (PageLabelAt(offset, numbers) is { } label) now[offset] = label;
        }
        var changed = now.Count != _indexPages.Count || now.Any(p => !_indexPages.TryGetValue(p.Key, out var was) || was != p.Value);
        _indexPages = now;
        return changed && _indexRows.Count > 0;
    }

    /// <summary>The page a character is on, as its section numbers it; null on none. The lines are in text order, so it is found by halves.</summary>
    private string? PageLabelAt(int offset, int[] numbers)
    {
        int lo = 0, hi = _lines.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (_lines[mid].AbsStart <= offset) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (found < 0) return null;
        var line = _lines[found];
        if (line.Page < 0 || line.Page >= _pages.Count) return null;
        var section = _sections[Math.Clamp(_pages[line.Page].Section, 0, _sections.Count - 1)];
        return PageNumbering.Format(numbers[line.Page], section.Format.PageNumberFormat);
    }

    /// <summary>Draws the index's rows on screen, or one sheet's when printing.</summary>
    private void DrawIndex(DrawingContext context, Rect? sheet = null)
    {
        if (_indexRows.Count == 0) return;
        var (selStart, selLength) = Selection;
        foreach (var row in _indexRows)
        {
            if (sheet is { } paper) { if (row.Bounds.Bottom <= paper.Y || row.Bounds.Y >= paper.Bottom) continue; }
            else if (!OnScreen(row.Bounds.Y, row.Bounds.Bottom)) continue;
            var selected = sheet == null && selLength > 0 && selStart <= row.Offset && row.Offset < selStart + selLength;
            DrawIndexRow(context, row, selected);
        }
    }

    private void DrawIndexRow(DrawingContext context, IndexRow row, bool selected)
    {
        if (row.Lines.Count == 0 && !selected) return;   // the index's own thin row
        var scale = Scale;
        var bounds = row.Bounds;
        if (selected) context.FillRectangle(InTextMode ? PaletteBrush(_textPalette.SelectionBackground) : SelectionBrush ?? Brushes.CornflowerBlue, bounds);
        if (row.Lines.Count == 0) return;

        var format = row.Line == null ? row.Format with { Italic = true } : row.Line.Heading ? row.Format with { Bold = true } : row.Format;
        var brush = selected ? (InTextMode ? PaletteBrush(_textPalette.SelectionForeground) : SelectionForeground ?? Brushes.White) : BrushFor(format);
        TextLayout Layout(string text, double? width = null) => InTextMode
            ? new TextLayout(text, new Typeface(TextModeFont), TextFontPoints * scale, brush, letterSpacing: TextLetterSpacing)
            : new TextLayout(text, TypefaceFor(format), format.FontSize * scale, brush, maxWidth: width ?? double.PositiveInfinity, maxLines: 1,
                             textTrimming: width == null ? TextTrimming.None : TextTrimming.CharacterEllipsis);

        var step = InTextMode ? 2 * TextCell.Width : IndexStep * scale;
        var indent = row.Line is { Heading: false } entry ? (entry.Level - 1) * step : 0;
        var lineTop = bounds.Bottom - row.Lines.Count * (row.Line?.Heading == true ? row.LineHeight / 1.5 : row.LineHeight);
        var baseHeight = row.Line?.Heading == true ? row.LineHeight / 1.5 : row.LineHeight;

        // Right-aligned: the words, dot leaders, the number at the column's edge.
        if (row.Index.RightAlign && row.Line is { Heading: false } && row.Lines[0].IndexOf('\t') is var tab and >= 0)
        {
            var words = row.Lines[0][..tab];
            var number = row.Lines[0][(tab + 1)..];
            var numberLayout = Layout(number);
            var numberX = bounds.Right - numberLayout.Width;
            var wordsLayout = Layout(words, Math.Max(10, numberX - bounds.X - indent - 12 * scale));
            wordsLayout.Draw(context, new Point(bounds.X + indent, lineTop));
            numberLayout.Draw(context, new Point(numberX, lineTop));
            var from = bounds.X + indent + wordsLayout.WidthIncludingTrailingWhitespace + 4 * scale;
            var to = numberX - 4 * scale;
            if (InTextMode)
            {
                var dots = (int)Math.Floor((to - from) / TextCell.Width);
                if (dots > 0) Layout(new string('.', dots)).Draw(context, new Point(from, lineTop));
            }
            else if (to > from)
            {
                var baseline = lineTop + wordsLayout.Baseline;
                var dot = Math.Max(1, 1.1 * scale);
                for (var x = from + dot / 2; x <= to - dot / 2; x += dot * 3.3)
                    context.DrawEllipse(brush, null, new Point(x, baseline - dot / 2), dot / 2, dot / 2);
            }
            return;
        }

        for (var i = 0; i < row.Lines.Count; i++)
            Layout(row.Lines[i]).Draw(context, new Point(bounds.X + indent + (i > 0 ? step : 0), lineTop + i * baseHeight));
    }

    /// <summary>
    /// A click on an index: Ctrl+click on an entry goes to the first place it
    /// was marked; any other click selects the index. True if it was on one.
    /// </summary>
    private bool ClickIndex(Point point, bool ctrl)
    {
        if (_indexRows.FirstOrDefault(r => r.Bounds.Contains(point)) is not { } row) return false;
        if (ctrl && row.Line is { Marks.Count: > 0 } line)
        {
            GoToParagraph(_document.Locate(line.Marks[0]).Index);
            SetSelection(line.Marks[0], line.Marks[0]);
            return true;
        }
        SetSelection(row.Offset, row.Offset + 1);
        return true;
    }

    /// <summary>Inserts an index at the caret, in a paragraph of its own, or, with the caret on one, changes it. One undo step.</summary>
    public void InsertIndex(IndexContent index)
    {
        if (CurrentIndexOffset is { } at)
        {
            var format = _document.Paragraphs[_document.Locate(at).Index].Runs.First(r => r.IsIndex).Format;
            SetSelection(at, at + 1);
            ReplaceSelection(new DocumentFragment(new[] { new Paragraph(new[] { Run.ForIndex(index, format) }) }));
            return;
        }
        InsertAlone(Run.ForIndex(index, _document.Styles.Get(StyleSheet.NormalStyle).Character));
    }

    /// <summary>The index the caret is on, if it is on one.</summary>
    public IndexContent? CurrentIndex => CurrentIndexOffset is { } at ? _document.Paragraphs[_document.Locate(at).Index].Runs.First(r => r.IsIndex).Index : null;

    private int? CurrentIndexOffset
    {
        get
        {
            var (start, _) = Selection;
            foreach (var at in new[] { start, start - 1 })
            {
                if (at < 0 || at >= _document.Length) continue;
                var (index, inner) = _document.Locate(at);
                var offset = 0;
                foreach (var run in _document.Paragraphs[index].Runs)
                {
                    if (inner >= offset && inner < offset + run.Length && run.Index != null) return at - inner + offset;
                    offset += run.Length;
                }
            }
            return null;
        }
    }

    /// <summary>
    /// Marks an index entry (Insert ▸ Mark Index Entry): its mark goes just
    /// after the selection, or at the caret. One undo step. Returns where.
    /// </summary>
    public int MarkIndexEntry(IndexMarkContent mark)
    {
        var (start, length) = Selection;
        var end = start + length;
        SetSelection(end, end);
        ReplaceSelection(new DocumentFragment(new[] { new Paragraph(new[] { Run.ForIndexMark(mark, MarkFormatAt(end)) }) }));
        return end;
    }

    /// <summary>The lettering a mark takes: the text's before it.</summary>
    private CharacterFormat MarkFormatAt(int offset)
    {
        var (index, inner) = _document.Locate(offset);
        var at = 0;
        CharacterFormat? before = null;
        foreach (var run in _document.Paragraphs[index].Runs)
        {
            if (at >= inner) break;
            if (!run.IsObject) before = run.Format;
            at += run.Length;
        }
        return (before ?? _document.Paragraphs[index].Format.MarkFormat) with { Comments = null, Revision = null, Bookmarks = null };
    }

    /// <summary>
    /// Mark All: the first time the words stand in each paragraph, as Word
    /// marks them, matched as written, whole words only; every mark one undo
    /// step. Returns how many were marked; none again where the same entry is
    /// already marked in that paragraph.
    /// </summary>
    public int MarkAllIndexEntries(string words, IndexMarkContent mark)
    {
        if (string.IsNullOrWhiteSpace(words)) return 0;
        var pattern = new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(words.Trim()) + @"(?![\p{L}\p{N}])");
        var marked = 0;
        var paragraphs = _document.Paragraphs.Select(p =>
        {
            if (p.Runs.Any(r => r.IndexMark == mark)) return p;
            // The paragraph's text with each object as its one character, so a match's end is an offset into its runs.
            var match = pattern.Match(p.Text);
            if (!match.Success) return p;
            marked++;
            return WithMarkAt(p, match.Index + match.Length, mark);
        }).ToList();
        if (marked == 0) return 0;
        RestyleDocument(paragraphs, new DocumentState(_document.Styles, _document.Adventure, _document.Comments, _document.FinalSection));
        return marked;
    }

    /// <summary>A paragraph with a mark put in at a place in it, in the lettering before it.</summary>
    private static Paragraph WithMarkAt(Paragraph p, int at, IndexMarkContent mark)
    {
        var runs = new List<Run>();
        var offset = 0;
        var done = false;
        CharacterFormat? before = null;
        foreach (var run in p.Runs)
        {
            if (!done && offset + run.Length >= at && !run.IsObject && at > offset)
            {
                var cut = at - offset;
                runs.Add(run.Slice(0, cut));
                runs.Add(Run.ForIndexMark(mark, run.Format with { Comments = null, Revision = null, Bookmarks = null }));
                if (cut < run.Length) runs.Add(run.Slice(cut, run.Length - cut));
                done = true;
            }
            else
            {
                if (!done && offset == at) { runs.Add(Run.ForIndexMark(mark, (before ?? run.Format) with { Comments = null, Revision = null, Bookmarks = null })); done = true; }
                runs.Add(run);
            }
            if (!run.IsObject) before = run.Format;
            offset += run.Length;
        }
        if (!done) runs.Add(Run.ForIndexMark(mark, (before ?? p.Format.MarkFormat) with { Comments = null, Revision = null, Bookmarks = null }));
        return new Paragraph(runs, p.Format);
    }

    /// <summary>What an index copies as, to another program: its lines, with the pages this layout gave.</summary>
    private string IndexText(IndexContent index) =>
        string.Join("\n", IndexLinesOf(index).Select(l => (l.Heading ? "" : new string(' ', (l.Level - 1) * 2)) + l.Display(IndexPageOf, index.RightAlign)));

    /// <summary>
    /// Puts a run in a paragraph of its own at the caret: the paragraph is
    /// split before and after it as needed. One undo step.
    /// </summary>
    private void InsertAlone(Run run)
    {
        var start = Selection.Start;
        var (index, inner) = _document.Locate(start);
        var paragraph = _document.Paragraphs[index];
        var paragraphFormat = StyleSheet.ApplyTo(paragraph.Format with { SectionEnd = null, BreakBefore = BreakKind.None }, _document.Styles.Get(StyleSheet.NormalStyle))
            with { List = ListKind.None };

        // An empty paragraph takes it itself; otherwise new paragraphs go
        // before and after, so it always stands alone.
        var parts = new List<Paragraph>();
        if (paragraph.Length > 0 && inner > 0) parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format));
        parts.Add(new Paragraph(new[] { run }, paragraphFormat));
        if (paragraph.Length > 0 && inner < paragraph.Length) parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format));
        if (paragraph.Length == 0) parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format));

        ReplaceSelection(new DocumentFragment(parts));
    }
}

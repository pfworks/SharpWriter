using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using SharpWriter.Model;

namespace SharpWriter;

// AutoFit to Contents (Phase 61): a table's columns as wide as their text
// needs, measured as the document is laid out, up to the text's width, as
// Word fits them: each column its widest line if all fit; else each its
// longest word, and the room left shared out as the lines would have it.
public partial class DocumentEditor
{
    /// <summary>The widths, in points, this layout fitted each body table to, by its first paragraph.</summary>
    private readonly Dictionary<int, IReadOnlyList<double>> _fitted = new();

    /// <summary>A table's column widths in points: fitted to its contents, or its own.</summary>
    private IReadOnlyList<double> WidthsOf(TableRegion region, double availablePoints) =>
        region.Depth == 0 && region.Format.Fit == TableFit.Contents && _fitted.TryGetValue(region.FirstParagraph, out var widths) && widths.Count == region.ColumnCount
            ? widths
            : region.ResolveWidths(availablePoints);

    /// <summary>
    /// Fits every body table that asks for it, and gives its cells' paragraphs
    /// their widths again; called once each paragraph's facts are known.
    /// </summary>
    private void FitTablesToContents(double controlWidth)
    {
        _fitted.Clear();
        if (InTextMode) return;   // the text screen keeps the widths last fitted, in whole cells
        var scale = Scale;
        foreach (var region in _regions.Where(r => r.Format.Fit == TableFit.Contents))
        {
            var available = TableWidth(region, ColumnWidthOf(region.FirstParagraph, controlWidth)) / scale;
            _fitted[region.FirstParagraph] = MeasureContents(region, available);

            for (var i = region.FirstParagraph; i <= region.LastParagraph; i++)
            {
                var info = _paras[i];
                if (!info.InCell) continue;
                var pf = Laid[i].Format;
                var cellWidth = CellContentWidth(i, ColumnWidthOf(i, controlWidth), scale);
                if (cellWidth is not { } width) continue;
                info.CellWidth = width;
                info.NominalWidth = Math.Max(20, width - (pf.EffectiveIndentLeft + pf.IndentRight) * scale);
                info.LineHeight = SpacedLineHeight(Laid[i], info.NominalWidth);
            }
        }
    }

    /// <summary>
    /// The widths a table's text asks for, in points, within
    /// <paramref name="available"/>: each column's widest unbroken line and
    /// longest word, from its cells of one column, padding and indents
    /// included; columns of nothing but empty cells take a little room.
    /// </summary>
    internal IReadOnlyList<double> MeasureContents(TableRegion region, double available)
    {
        var scale = Scale;
        var insets = CellInsets(region.Format, scale);
        var padding = (insets.Left + insets.Right) / scale;
        var most = new double[region.ColumnCount];
        var least = new double[region.ColumnCount];
        Array.Fill(most, padding + 6);
        Array.Fill(least, padding + 6);

        foreach (var cell in region.Cells())
        {
            if (cell.ColumnSpan > 1) continue;
            foreach (var i in region.Cell(cell.Row, cell.Column))
            {
                if (Laid[i].Format.TableDepth > region.Depth + 1) continue;   // a nested table's own text
                var paragraph = Laid[i];
                var indents = paragraph.Format.EffectiveIndentLeft + paragraph.Format.IndentRight + Math.Max(0, paragraph.Format.FirstLineIndent);
                var (line, word) = NaturalWidths(i);
                most[cell.Column] = Math.Max(most[cell.Column], line + indents + padding);
                least[cell.Column] = Math.Max(least[cell.Column], word + indents + padding);
            }
        }
        return Fit(most, least, available);
    }

    /// <summary>The share-out: all at their widest if they fit; else each its least and the rest in proportion to what more each wants.</summary>
    internal static IReadOnlyList<double> Fit(IReadOnlyList<double> most, IReadOnlyList<double> least, double available)
    {
        var count = most.Count;
        if (count == 0) return Array.Empty<double>();
        if (most.Sum() <= available) return most.ToArray();
        var floor = least.Sum();
        if (floor >= available) return least.Select(w => w * available / floor).ToArray();
        var wants = most.Select((w, k) => Math.Max(0, w - least[k])).ToArray();
        var wanted = wants.Sum();
        var room = available - floor;
        return least.Select((w, k) => w + (wanted > 0 ? room * wants[k] / wanted : room / count)).ToArray();
    }

    // ========================================
    // THE COMMANDS
    // ========================================

    /// <summary>The paragraphs Convert Text to Table would take: those selected, or the caret's; none in a table.</summary>
    public IReadOnlyList<Paragraph>? ParagraphsToConvert()
    {
        var (first, last) = SelectedParagraphs();
        var paragraphs = _document.Paragraphs.Skip(first).Take(last - first + 1).ToList();
        return paragraphs.Any(p => p.Format.InTable) ? null : paragraphs;
    }

    /// <summary>
    /// Table ▸ Convert ▸ Text to Table: the selected paragraphs as a table, in
    /// one undo step, the caret in its first cell. False when they are in a table.
    /// </summary>
    public bool ConvertTextToTable(TableSeparator separator, char other, int columns, TableFit fit)
    {
        if (ParagraphsToConvert() is not { } paragraphs) return false;
        var (first, last) = SelectedParagraphs();
        var table = TableConversion.ToTable(paragraphs, separator, other, columns, fit, TableOperations.NextTableId(_document),
                                            atStart: first == 0, atEnd: last == _document.Paragraphs.Count - 1);
        var start = _document.StartOfParagraph(first);
        var end = _document.StartOfParagraph(last) + _document.Paragraphs[last].Length;
        var caret = Undo.Apply(_document, start, end - start, new DocumentFragment(table).AsAuthoritative(), _caretIndex);
        var cell = _document.StartOfParagraph(first + (first == 0 ? 1 : 0));
        SetSelectionSilently(cell, cell);
        InvalidateLayoutCache();
        RaiseTextChanged();
        RaiseSelectionChanged();
        return caret >= 0;
    }

    /// <summary>Table ▸ Convert ▸ Table to Text: the caret's table as paragraphs, one undo step.</summary>
    public bool ConvertTableToText(TableSeparator separator, char other)
    {
        var region = CurrentTable;
        if (region == null) return false;
        var (start, length) = _document.SpanOf(region);
        var text = TableConversion.ToText(region, _document.Paragraphs, separator, other);
        // A table at the very start has an empty paragraph before it that only the model
        // needs (Word has none): text again, it goes too.
        if (region.FirstParagraph == 1 && region.Depth == 0 && _document.Paragraphs[0] is { Length: 0, Format.InTable: false, Format.SectionEnd: null })
            (start, length) = (0, length + start);
        Undo.Apply(_document, start, length, new DocumentFragment(text).AsAuthoritative(), _caretIndex);
        SetSelectionSilently(start, start);
        InvalidateLayoutCache();
        RaiseTextChanged();
        RaiseSelectionChanged();
        return true;
    }

    /// <summary>
    /// Table ▸ AutoFit: to the contents (the widths fitted now kept for the
    /// files, and fitted again as the text changes), to the window (the text's
    /// full width, the columns' proportions kept), or fixed at the widths it has now.
    /// </summary>
    public void AutoFitTable(TableFit fit)
    {
        var region = CurrentTable;
        if (region == null) return;
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        var available = TableWidth(region, ColumnWidthOf(region.FirstParagraph, Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight)) / Scale;
        var widths = fit == TableFit.Contents ? MeasureContents(region, available) : WidthsOf(region, available);
        UpdateTableFormat(f => f with { Fit = fit, ColumnWidths = widths.ToArray() });
    }

    /// <summary>The caret's table's column widths as laid out now, in points; for checks.</summary>
    internal IReadOnlyList<double> LaidOutWidths()
    {
        var region = CurrentTable;
        if (region == null) return Array.Empty<double>();
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        region = CurrentTable!;
        return WidthsOf(region, TableWidth(region, ColumnWidthOf(region.FirstParagraph, Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight)) / Scale);
    }

    /// <summary>A paragraph's widest line unbroken, and its widest word, in points.</summary>
    private (double Line, double Word) NaturalWidths(int index)
    {
        var scale = Scale;
        var line = 0.0;
        foreach (var formatted in FormatFixed(index, 20000 * scale))
            line = Math.Max(line, formatted.Line.Width + formatted.XOffset);

        var word = 0.0;
        foreach (var run in Laid[index].Runs)
        {
            if (run.Image is { } image) { word = Math.Max(word, image.Width * scale); continue; }
            if (run.Length != run.Text.Length) continue;   // an object: its width is in the line's
            var typeface = TypefaceFor(run.Format);
            foreach (var piece in run.Text.Split(new[] { ' ', '\t', TextDocument.LineBreak }, StringSplitOptions.RemoveEmptyEntries))
            {
                using var layout = new TextLayout(piece, typeface, run.Format.FontSize * scale, null);
                word = Math.Max(word, layout.WidthIncludingTrailingWhitespace);
            }
        }
        return (line / scale, word / scale);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using SharpWriter.Model;

namespace SharpWriter;

// Table styles (Phase 61.2): each cell's rules and fill from its table's
// style, and its text lettered by the style where the text has its paragraph
// style's own lettering — shown, never stored, as a link's blue is.
public partial class DocumentEditor
{
    /// <summary>A cell's look under its table's style; null when the table has none (or one not known).</summary>
    private CellLook? StyleLookOf(TableRegion region, TableCellRef cell) =>
        TableStyles.Find(region.Format.StyleName, _document.TableStyles) is { } style
            ? TableStyles.LookOf(style, region.Format.ShownLook, region.RowCount, region.ColumnCount, cell)
            : null;

    /// <summary>A styled cell: its fill, then each of its four rules (a double one as two hairlines).</summary>
    private void DrawStyledCell(DrawingContext context, Rect bounds, CellLook look, Func<string, IBrush> fill, Func<string, IBrush> ink)
    {
        if (look.Fill is { } shade) context.FillRectangle(fill(shade), bounds);
        var scale = Scale;
        void Edge(StyleBorder border, Point from, Point to, Vector inward)
        {
            if (!border.Shown) return;
            if (border.Kind == BorderStyle.Double)
            {
                var pen = new Pen(ink(border.Colour), Math.Max(1, border.Width * scale / 2));
                var gap = inward * Math.Max(2, border.Width * scale);
                context.DrawLine(pen, from, to);
                context.DrawLine(pen, from + gap, to + gap);
                return;
            }
            var dashes = border.Kind switch { BorderStyle.Dotted => DashStyle.Dot, BorderStyle.Dashed => DashStyle.Dash, _ => null };
            context.DrawLine(new Pen(ink(border.Colour), Math.Max(1, border.Width * scale), dashes), from, to);
        }
        Edge(look.Top, bounds.TopLeft, bounds.TopRight, new Vector(0, 1));
        Edge(look.Bottom, bounds.BottomLeft, bounds.BottomRight, new Vector(0, -1));
        Edge(look.Left, bounds.TopLeft, bounds.BottomLeft, new Vector(1, 0));
        Edge(look.Right, bounds.TopRight, bounds.BottomRight, new Vector(-1, 0));
    }

    /// <summary>Each styled cell's paragraph as last shown, with the look it was shown for, so its lines are kept.</summary>
    private readonly Dictionary<Paragraph, (CellLook Look, Paragraph Shown)> _styledCells = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The paragraphs as layout reads them: those in a styled table's cells
    /// lettered by the style (bold header text, a column's colour), the rest
    /// as they are. The same objects when no table has a style.
    /// </summary>
    private IReadOnlyList<Paragraph> WithTableStyles(IReadOnlyList<Paragraph> paragraphs)
    {
        if (!paragraphs.Any(p => p.Format.Table?.StyleName != null || p.Format.Nested?.Any(n => n.Table.StyleName != null) == true))
        {
            _styledCells.Clear();
            return paragraphs;
        }
        var shown = new Paragraph[paragraphs.Count];
        for (var i = 0; i < paragraphs.Count; i++)
        {
            var paragraph = paragraphs[i];
            shown[i] = paragraph;
            // The innermost styled table the paragraph is in letters it.
            var level = paragraph.Format.TableLevels().LastOrDefault(l => l.Table.StyleName != null);
            if (level == null || TableStyles.Find(level.Table.StyleName, _document.TableStyles) is not { } style) continue;
            var look = TableStyles.LookOf(style, level.Table.ShownLook, level.Table.RowCount, level.Table.ColumnCount, level.Cell);
            if (look.Bold == null && look.Italic == null && look.Caps == null && look.Colour == null) continue;
            if (_styledCells.TryGetValue(paragraph, out var kept) && kept.Look == look) { shown[i] = kept.Shown; continue; }
            var lettering = _document.Styles.Get(paragraph.Format.StyleName).Character;
            var runs = paragraph.Runs.Select(r => r.WithFormat(TableStyles.Shown(r.Format, lettering, look))).ToList();
            shown[i] = new Paragraph(runs, paragraph.Format);
            _styledCells[paragraph] = (look, shown[i]);
        }
        if (_styledCells.Count > paragraphs.Count * 2)
        {
            var present = new HashSet<Paragraph>(paragraphs, ReferenceEqualityComparer.Instance);
            foreach (var gone in _styledCells.Keys.Where(p => !present.Contains(p)).ToList()) _styledCells.Remove(gone);
        }
        return shown;
    }

    /// <summary>The look each cell of the caret's table was drawn with, in reading order; for checks.</summary>
    internal IReadOnlyList<CellLook?> CellLooksForTesting()
    {
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        return _tableCells.Select(c => c.Look).ToList();
    }
}

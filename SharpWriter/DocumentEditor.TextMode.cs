using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Text mode: the editor as a character-cell screen.
///
/// Everything here hangs off one idea. In text mode the editor lays out a
/// <see cref="TextModeProjection"/> of the document — the same characters at the
/// same offsets, with formats snapped to a grid of 10 cells and 6 lines to the
/// inch — and arranges it with the page arrangement, given grid geometry instead
/// of sheets. Page breaks, tables kept whole, caret, selection and hit-testing
/// all come from machinery the other views already use; what is new is the
/// grid's metrics and the painting: attribute colours, rules on the grid,
/// page-break rows and a block cursor.
/// </summary>
public partial class DocumentEditor
{
    private TextModePalette _textPalette = new();

    /// <summary>The colours text mode draws with. Set from the theme.</summary>
    public TextModePalette TextPalette
    {
        get => _textPalette;
        set
        {
            _textPalette = value ?? new TextModePalette();
            if (ViewMode == EditorViewMode.Text) InvalidateLayoutCache();
        }
    }

    /// <summary>The monospace face the grid is drawn in.</summary>
    public const string TextModeFont = "Consolas";

    private bool InTextMode => ViewMode == EditorViewMode.Text;

    /// <summary>Whether the view has real pages: page layout, and text mode's page breaks.</summary>
    private bool Paginated => ViewMode is EditorViewMode.Page or EditorViewMode.Text;

    /// <summary>One character cell, in DIPs at the current zoom.</summary>
    public Size TextCell => new(TextModeProjection.CellWidth * Scale, TextModeProjection.LineHeight * Scale);

    /// <summary>
    /// The glyph size, in points: as tall as fits the line. Its advance falls
    /// short of a cell, and <see cref="TextLetterSpacing"/> makes up the rest,
    /// which puts every character on an exact cell edge without stretching it.
    /// </summary>
    private const double TextFontPoints = TextModeProjection.LineHeight * 0.92;

    private double _letterSpacingFor = -1;
    private double _letterSpacing;

    /// <summary>Extra advance per character, so each one is exactly a cell wide.</summary>
    private double TextLetterSpacing
    {
        get
        {
            var scale = Scale;
            if (Math.Abs(_letterSpacingFor - scale) > 1e-9)
            {
                var probe = new TextLayout("M", new Typeface(TextModeFont), TextFontPoints * scale, Brushes.Black);
                _letterSpacing = Math.Max(0, TextCell.Width - probe.WidthIncludingTrailingWhitespace);
                _letterSpacingFor = scale;
            }
            return _letterSpacing;
        }
    }

    /// <summary>Columns of text in the caret's section: its line length at 10 to the inch.</summary>
    public int TextColumns => TextModeProjection.ColumnsFor(PageSetup.ContentWidth);

    /// <summary>Lines on a page of the caret's section, at 6 to the inch.</summary>
    public int TextLinesPerPage => TextModeProjection.LinesFor(PageSetup.ContentHeight);

    /// <summary>What layout reads: the document, or its text-mode projection.</summary>
    private IReadOnlyList<Paragraph> _laid = Array.Empty<Paragraph>();
    private IReadOnlyList<Paragraph> Laid => _laid;

    private void BuildLaid()
    {
        if (!InTextMode)
        {
            _laid = WithTableStyles(_document.Paragraphs);   // table styles' lettering, shown (Phase 61.2)
            _projected.Clear();
            return;
        }

        // A paragraph projects the same while it, its line length and the
        // screen's look are unchanged — and keeping the projected paragraph
        // keeps the lines formatted from it, which is what makes typing on a
        // long text screen quick. The look is in the layout's stamp, which
        // clears this when it changes. Table paragraphs are projected afresh
        // together, as their table's projected format is shared among them.
        var stamp = _lineCacheStamp;
        if (!ReferenceEquals(stamp, _projectedStamp)) { _projected.Clear(); _projectedStamp = stamp; }

        var source = WithTableStyles(_document.Paragraphs);
        var laid = new Paragraph[source.Count];
        var pending = new List<int>();
        for (var i = 0; i < source.Count; i++)
        {
            var width = SectionFor(i).Setup.ContentWidth;
            if (!source[i].Format.InTable && _projected.TryGetValue(source[i], out var kept) && kept.Width.Equals(width))
                laid[i] = kept.Projected;
            else
                pending.Add(i);
        }

        if (pending.Count > 0)
        {
            var projected = TextModeProjection.Project(pending.Select(i => source[i]).ToList(), _textPalette, TextModeFont,
                                                       TextFontPoints, k => SectionFor(pending[k]).Setup.ContentWidth);
            for (var k = 0; k < pending.Count; k++)
            {
                var i = pending[k];
                laid[i] = projected[k];
                if (!source[i].Format.InTable) _projected[source[i]] = (SectionFor(i).Setup.ContentWidth, projected[k]);
            }
        }

        // Paragraphs no longer in the document go.
        if (_projected.Count > source.Count * 2)
        {
            var present = new HashSet<Paragraph>(source, ReferenceEqualityComparer.Instance);
            foreach (var gone in _projected.Keys.Where(p => !present.Contains(p)).ToList()) _projected.Remove(gone);
        }

        _laid = laid;
    }

    private readonly Dictionary<Paragraph, (double Width, Paragraph Projected)> _projected = new(ReferenceEqualityComparer.Instance);
    private object? _projectedStamp;

    /// <summary>
    /// A table cell's insets, in DIPs: left, top, right, bottom.
    ///
    /// On paper, padding all round with the border on the cell's edge. On the
    /// grid, a cell owns the column to its left and the line above it, and the
    /// rule runs down the middle of those — which is exactly where a box-drawing
    /// character would put it. The table's last column and line of rule are
    /// added when the table is placed.
    /// </summary>
    private (double Left, double Top, double Right, double Bottom) CellInsets(TableFormat format, double scale)
    {
        if (InTextMode)
        {
            var cell = TextCell;
            return (cell.Width, cell.Height, 0, 0);
        }

        var (padding, vertical) = (format.CellPadding * scale, format.VerticalPadding * scale);
        return (padding, vertical, padding, vertical);
    }

    /// <summary>
    /// Snaps an aligned line onto the grid. Centring and right alignment put
    /// a line wherever its pixel width says; on a screen of cells it has to
    /// start on a cell edge. Returns how far to move the line.
    /// </summary>
    private double GridNudge(TextLine line)
    {
        if (!InTextMode) return 0;
        var cell = TextCell.Width;
        var start = line.Start;
        return Math.Round(start / cell) * cell - start;
    }

    // ========================================
    // PAINTING
    // ========================================

    private IBrush PaletteBrush(string hex) => new SolidColorBrush(Color.Parse(hex));

    /// <summary>The rows between pages, each a rule with the page number in it.</summary>
    private void DrawPageBreakRows(DrawingContext context)
    {
        var cell = TextCell;
        var rule = PaletteBrush(_textPalette.Rule);
        var typeface = new Typeface(TextModeFont);

        for (var i = 1; i < _pages.Count; i++)
        {
            var row = _pages[i].Paper.Y - cell.Height;
            if (!OnScreen(row, row + cell.Height)) continue;
            var left = _pages[i].Content.X;
            var width = _pages[i].Content.Width;

            // A page that begins a section says so.
            var text = _pages[i].FirstOfSection && _pages[i].Section > 0
                ? $" Section {_pages[i].Section + 1}, page {i + 1} "
                : $" Page {i + 1} ";
            var label = new FormattedText(text, CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, typeface, TextFontPoints * Scale, rule);

            // The rule is a run of box-drawing dashes, drawn as a line through
            // the middle of the row's cells, broken where the label sits.
            var labelCells = Math.Ceiling(label.WidthIncludingTrailingWhitespace / cell.Width);
            var labelX = left + Math.Floor((width / cell.Width - labelCells) / 2) * cell.Width;

            var pen = new Pen(rule, Math.Max(1, cell.Height / 12));
            var mid = row + cell.Height / 2;
            context.DrawLine(pen, new Point(left, mid), new Point(labelX, mid));
            context.DrawLine(pen, new Point(labelX + labelCells * cell.Width, mid), new Point(left + width, mid));
            context.DrawText(label, new Point(labelX, row + (cell.Height - label.Height) / 2));
        }
    }

    /// <summary>
    /// Table rules on the grid: each cell's box drawn half a cell in and down,
    /// through the middle of the rule column and line the cell owns. Shared
    /// edges coincide exactly, so the grid reads as box-drawing characters.
    /// </summary>
    private void DrawTextTables(DrawingContext context)
    {
        if (_tableCells.Count == 0) return;

        var cell = TextCell;
        var pen = new Pen(PaletteBrush(_textPalette.Rule), Math.Max(1, cell.Height / 12));

        foreach (var box in _tableCells)
        {
            if (!OnScreen(box.Bounds.Y, box.Bounds.Bottom + cell.Height)) continue;
            if (box.Format.BorderWidth <= 0) continue;

            var r = box.Bounds;
            context.DrawRectangle(null, pen, new Rect(
                r.X + cell.Width / 2, r.Y + cell.Height / 2, r.Width, r.Height));
        }
    }

    /// <summary>
    /// A block cursor: the cell under the caret in reverse video, with its
    /// character drawn in the background colour so it stays legible. Overtype
    /// takes the lower half only, so the two modes can be told apart.
    /// </summary>
    private void DrawTextCursor(DrawingContext context)
    {
        var caret = CaretRect();
        var cell = TextCell;

        var full = new Rect(caret.X, caret.Y, cell.Width, cell.Height);
        var block = _overtype ? full.WithY(full.Y + full.Height / 2).WithHeight(full.Height / 2) : full;

        context.FillRectangle(PaletteBrush(_textPalette.Cursor), block);
        if (_overtype) return;

        var text = Text;
        if (_caretIndex >= text.Length) return;

        var ch = text[_caretIndex];
        if (char.IsControl(ch) || ch == '￼') return;

        var glyph = new FormattedText(ch.ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(TextModeFont), TextFontPoints * Scale, PaletteBrush(_textPalette.Background));
        context.DrawText(glyph, new Point(full.X, full.Y + (full.Height - glyph.Height) / 2));
    }
}

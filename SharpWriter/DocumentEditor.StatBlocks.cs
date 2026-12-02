using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using SharpWriter.Model;

namespace SharpWriter;

// Stat blocks in the document (14.2). Like a table of contents, a stat block is
// one object character in its own paragraph. Its line is a thin row, the top of
// the block, holding the caret; the layout places the rest of its rows after it
// (StatBlockContent.Lines: the name, the type, AC and HP, the abilities, the
// properties, then each trait and action), each going on to the next column or
// page as one fills, and the editor draws them from that placement: shaded, a
// bar at the top and bottom, the text inset. On the text screen the same rows
// are whole cells.
public partial class DocumentEditor
{
    /// <summary>One row of a stat block, where it was placed.</summary>
    private sealed class StatBlockRow
    {
        public int Offset;                 // the stat block's character
        public StatBlockContent Block = new();
        public StatLine? Line;             // null for the top and bottom rows, which only edge the block
        public bool Top, Bottom;
        public Rect Bounds;
        public int Page = -1;
        public CharacterFormat Format = CharacterFormat.Default;
    }

    private readonly List<StatBlockRow> _statRows = new();

    /// <summary>How far the text stands in from a stat block's sides, in points.</summary>
    private const double StatInset = 8;

    /// <summary>The stat block in a paragraph, and where its character is, or null.</summary>
    private (StatBlockContent Block, int Offset, CharacterFormat Format)? StatBlockIn(int paragraphIndex)
    {
        var inner = 0;
        foreach (var run in Laid[paragraphIndex].Runs)
        {
            if (run.StatBlock is { } block) return (block, _paras[paragraphIndex].Start + inner, run.Format);
            inner += run.Length;
        }
        return null;
    }

    /// <summary>
    /// After a paragraph's lines are placed: if it holds a stat block, its line
    /// is the block's top row, and the rest go below it, each calling
    /// <paramref name="room"/> with its height first, which may move on to a new
    /// column or page and returns where the row goes. Returns how far down the
    /// rows went.
    /// </summary>
    private double PlaceStatBlockRows(int paragraphIndex, Func<double, (double X, double Y, double Width, int Page)> room, Action<double> used)
    {
        if (StatBlockIn(paragraphIndex) is not { } stat) return 0;
        var line = _lines.LastOrDefault(l => l.Para == paragraphIndex && l.AbsStart <= stat.Offset && stat.Offset < Math.Max(l.AbsEnd, l.AbsStart + 1));
        if (line == null) return 0;

        // The block is as wide as its line's column, inside the paragraph's indents.
        var format = Laid[paragraphIndex].Format;
        var indentLeft = format.EffectiveIndentLeft * Scale;
        var indentRight = format.IndentRight * Scale;
        var blockWidth = Math.Max(20, line.ColumnWidth);
        var plain = stat.Block.Kind == StatBlockKind.Line;
        _statRows.Add(new StatBlockRow
        {
            Offset = stat.Offset, Block = stat.Block, Top = true, Format = stat.Format, Page = line.Page,
            Bounds = new Rect(line.X, line.Y, blockWidth, line.Height),
        });

        var total = 0.0;
        void Place(StatLine? statLine, bool bottom)
        {
            var height = bottom ? StatEdgeHeight(stat.Format, plain) : StatRowHeight(statLine!, stat.Format, blockWidth, plain);
            var (x, y, width, page) = room(height);
            _statRows.Add(new StatBlockRow
            {
                Offset = stat.Offset, Block = stat.Block, Line = statLine, Bottom = bottom, Format = stat.Format, Page = page,
                Bounds = new Rect(x + indentLeft, y, Math.Max(20, width - indentLeft - indentRight), height),
            });
            used(height);
            total += height;
        }

        foreach (var statLine in stat.Block.Lines()) Place(statLine, bottom: false);
        Place(null, bottom: true);
        return total;
    }

    /// <summary>The top and bottom rows: a bar and a little room, one cell on the text screen; a DCC line's only a little room.</summary>
    private double StatEdgeHeight(CharacterFormat format, bool plain) =>
        plain ? (InTextMode ? 0 : format.FontSize * Scale * 0.25) : InTextMode ? TextCell.Height : format.FontSize * Scale * 0.6;

    // ========================================
    // MEASURING AND SETTING A ROW
    // ========================================

    private double StatRowHeight(StatLine line, CharacterFormat format, double width, bool plain = false)
    {
        if (InTextMode) return TextCell.Height * StatGridLines(line, width, plain).Count;
        var em = format.FontSize * Scale;
        return line.Kind switch
        {
            StatLineKind.Rule => em * 0.7,
            StatLineKind.AbilityHeader => em * 1.05,
            StatLineKind.Abilities => em * 1.45,
            StatLineKind.SectionHeading => StatLayout(line, format, width, Brushes.Black).Height + em * 0.55,
            _ => StatLayout(line, format, width, Brushes.Black, plain).Height + em * (plain ? 0 : line.Kind is StatLineKind.Entry ? 0.25 : 0.08),
        };
    }

    /// <summary>The look of a line's text: the name large and in the accent colour, a heading in capitals, spans bold or italic.</summary>
    private TextLayout StatLayout(StatLine line, CharacterFormat format, double width, IBrush foreground, bool plain = false)
    {
        var em = format.FontSize * Scale;
        var size = line.Kind switch { StatLineKind.Name => em * 1.55, StatLineKind.SectionHeading => em * 1.1, _ => em };
        var text = line.Kind == StatLineKind.SectionHeading ? line.Text.ToUpperInvariant() : line.Text;
        var baseFormat = line.Kind is StatLineKind.Name or StatLineKind.SectionHeading ? format with { Bold = true } : format;

        // Each span bold or italic as it says, over the line's own look.
        var overrides = new List<ValueSpan<TextRunProperties>>();
        var at = 0;
        foreach (var span in line.Spans)
        {
            var look = baseFormat with { Bold = baseFormat.Bold || span.Bold, Italic = span.Italic };
            overrides.Add(new ValueSpan<TextRunProperties>(at, span.Text.Length,
                new GenericTextRunProperties(TypefaceFor(look), size, foregroundBrush: foreground)));
            at += span.Text.Length;
        }
        return new TextLayout(text, TypefaceFor(baseFormat), size, foreground, textWrapping: TextWrapping.Wrap,
                              maxWidth: Math.Max(10, width - (plain ? 0 : 2 * StatInset * Scale)), textStyleOverrides: overrides);
    }

    /// <summary>
    /// A line as whole cells on the text screen: wrapped at word breaks to the
    /// row's width; a rule as a line of box-drawing; the abilities as columns.
    /// </summary>
    private List<string> StatGridLines(StatLine line, double width, bool plain = false)
    {
        var cells = Math.Max(10, (int)Math.Floor(width / TextCell.Width) - (plain ? 0 : 2));
        switch (line.Kind)
        {
            case StatLineKind.Rule:
                return new List<string> { new string((char)0x2500, Math.Max(1, (int)Math.Floor(width / TextCell.Width))) };   // the full width, as the top and foot
            case StatLineKind.AbilityHeader:
                return new List<string> { string.Concat(Enumerable.Repeat("        MOD SAVE ", 3)).TrimEnd() is var h && h.Length <= cells ? h : "" };
            case StatLineKind.Abilities:
                var row = string.Join(" ", line.Abilities!.Select(a => $"{a.Label.ToUpperInvariant(),-3} {a.Score,3} {Ascii(a.Modifier),3} {Ascii(a.Save),3} "));
                return new List<string> { row.Length <= cells ? row.TrimEnd() : row[..cells] };
        }

        var text = line.Kind == StatLineKind.SectionHeading ? line.Text.ToUpperInvariant() : line.Text;
        var lines = new List<string>();
        var current = new StringBuilder();
        foreach (var word in text.Split(' '))
        {
            if (current.Length > 0 && current.Length + 1 + word.Length > cells) { lines.Add(current.ToString()); current.Clear(); }
            if (current.Length > 0) current.Append(' ');
            current.Append(word.Length > cells ? word[..cells] : word);
        }
        lines.Add(current.ToString());
        return lines;

        static string Ascii(string signed) => signed.Replace(StatBlockContent.Minus, '-');
    }

    // ========================================
    // DRAWING
    // ========================================

    /// <summary>Draws the stat blocks on screen, or one sheet's when printing.</summary>
    private void DrawStatBlocks(DrawingContext context, Rect? sheet = null)
    {
        if (_statRows.Count == 0) return;
        var (selStart, selLength) = Selection;

        foreach (var row in _statRows)
        {
            if (sheet is { } paper ? row.Bounds.Bottom <= paper.Y || row.Bounds.Y >= paper.Bottom : !OnScreen(row.Bounds.Y, row.Bounds.Bottom)) continue;
            var selected = sheet == null && selLength > 0 && selStart <= row.Offset && row.Offset < selStart + selLength;
            DrawStatRow(context, row, selected, print: sheet != null);
        }
    }

    private void DrawStatRow(DrawingContext context, StatBlockRow row, bool selected, bool print)
    {
        var scale = Scale;
        var bounds = row.Bounds;
        IBrush Ink(string hex, bool isLine) => print ? new SolidColorBrush(Color.Parse(hex)) : InkBrush(hex, isLine);

        // DCC's line: a paragraph, nothing more, its name in bold.
        if (row.Block.Kind == StatBlockKind.Line)
        {
            if (row.Line is not { } plainLine) return;
            if (InTextMode)
            {
                if (selected) context.FillRectangle(PaletteBrush(_textPalette.SelectionBackground), bounds);
                var brush = PaletteBrush(selected ? _textPalette.SelectionForeground : _textPalette.Normal);
                var cells = StatGridLines(plainLine, bounds.Width, plain: true);
                for (var k = 0; k < cells.Count; k++)
                    new TextLayout(cells[k], new Typeface(TextModeFont), TextFontPoints * scale, brush, letterSpacing: TextLetterSpacing)
                        .Draw(context, new Point(bounds.X, bounds.Y + k * TextCell.Height));
                return;
            }
            var ink = print ? Brushes.Black : BrushFor(row.Format with { Foreground = "" });
            StatLayout(plainLine, row.Format, bounds.Width, ink, plain: true).Draw(context, bounds.TopLeft);
            if (selected) context.DrawRectangle(null, new Pen(SelectionBrush ?? Brushes.CornflowerBlue, Math.Max(2, 2 * scale)), bounds.Inflate(2));
            return;
        }

        if (InTextMode)
        {
            var fg = PaletteBrush(selected ? _textPalette.SelectionForeground : _textPalette.Normal);
            if (selected) context.FillRectangle(PaletteBrush(_textPalette.SelectionBackground), bounds);
            var grid = row.Line == null
                ? new List<string> { new string((char)0x2550, Math.Max(1, (int)Math.Floor(bounds.Width / TextCell.Width))) }
                : StatGridLines(row.Line, bounds.Width);
            var bright = PaletteBrush(selected ? _textPalette.SelectionForeground : _textPalette.Bright);
            for (var k = 0; k < grid.Count; k++)
            {
                var brush = row.Line?.Kind is StatLineKind.Name or StatLineKind.SectionHeading ? bright : fg;
                var x = bounds.X + (row.Line == null || row.Line.Kind == StatLineKind.Rule ? 0 : TextCell.Width);
                new TextLayout(grid[k], new Typeface(TextModeFont), TextFontPoints * scale, brush, letterSpacing: TextLetterSpacing)
                    .Draw(context, new Point(x, bounds.Y + k * TextCell.Height));
            }
            return;
        }

        // The block's shading, row by row, so it breaks where a column does; a bar at its top and foot.
        context.FillRectangle(Ink(StatLine.Background, isLine: false), bounds);
        var accent = Ink(StatLine.Accent, isLine: true);
        var bar = Math.Max(1, 3 * scale);
        if (row.Top) context.FillRectangle(accent, new Rect(bounds.X, bounds.Y, bounds.Width, bar));
        if (row.Bottom) context.FillRectangle(accent, new Rect(bounds.X, bounds.Bottom - bar, bounds.Width, bar));

        if (row.Line is { } line)
        {
            var em = row.Format.FontSize * scale;
            var inset = StatInset * scale;
            var text = print ? Brushes.Black : BrushFor(row.Format with { Foreground = "" });
            switch (line.Kind)
            {
                case StatLineKind.Rule:
                    context.DrawLine(new Pen(accent, Math.Max(1, 1.2 * scale)),
                        new Point(bounds.X + inset, bounds.Y + bounds.Height / 2), new Point(bounds.Right - inset, bounds.Y + bounds.Height / 2));
                    break;

                case StatLineKind.AbilityHeader:
                case StatLineKind.Abilities:
                    DrawAbilities(context, line, row.Format, bounds, text, accent);
                    break;

                default:
                    var layout = StatLayout(line, row.Format, bounds.Width, line.Kind is StatLineKind.Name or StatLineKind.SectionHeading ? accent : text);
                    layout.Draw(context, new Point(bounds.X + inset, bounds.Y + (line.Kind == StatLineKind.SectionHeading ? em * 0.25 : 0)));
                    if (line.Kind == StatLineKind.SectionHeading)
                    {
                        var under = bounds.Y + em * 0.25 + layout.Height + em * 0.05;
                        context.DrawLine(new Pen(accent, Math.Max(1, 1 * scale)), new Point(bounds.X + inset, under), new Point(bounds.Right - inset, under));
                    }
                    break;
            }
        }

        if (selected)
            context.DrawRectangle(null, new Pen(SelectionBrush ?? Brushes.CornflowerBlue, Math.Max(2, 2 * scale)), bounds);
    }

    /// <summary>The ability table: three to a row, each its name, score, modifier and save; or the MOD and SAVE heads above them.</summary>
    private void DrawAbilities(DrawingContext context, StatLine line, CharacterFormat format, Rect bounds, IBrush text, IBrush accent)
    {
        var scale = Scale;
        var em = format.FontSize * scale;
        var inset = StatInset * scale;
        var third = (bounds.Width - 2 * inset) / 3;
        // Each third: the name at its left, then score, modifier and save each
        // ending at its own column's right edge, the heads ending there too.
        void Right(string s, double right, double y, CharacterFormat look, IBrush brush, double size)
        {
            var layout = new TextLayout(s, TypefaceFor(look), size, brush);
            layout.Draw(context, new Point(right - layout.WidthIncludingTrailingWhitespace, y));
        }

        // Measured in the text's size, shrunk only when a third cannot hold it.
        var unit = Math.Min(em, third / 9.3);
        for (var c = 0; c < 3; c++)
        {
            var left = bounds.X + inset + c * third;
            var (scoreRight, modRight, saveRight) = (left + 3.9 * unit, left + 6.0 * unit, left + 8.3 * unit);
            if (line.Kind == StatLineKind.AbilityHeader)
            {
                var small = format with { Bold = true };
                Right("MOD", modRight, bounds.Y + em * 0.15, small, accent, unit * 0.68);
                Right("SAVE", saveRight, bounds.Y + em * 0.15, small, accent, unit * 0.68);
                continue;
            }
            var ability = line.Abilities![c];
            var y = bounds.Y + em * 0.1;
            new TextLayout(ability.Label, TypefaceFor(format with { Bold = true }), unit, text).Draw(context, new Point(left, y));
            Right(ability.Score.ToString(System.Globalization.CultureInfo.InvariantCulture), scoreRight, y, format, text, unit);
            Right(ability.Modifier, modRight, y, format, text, unit);
            Right(ability.Save, saveRight, y, format, text, unit);
        }
    }

    // ========================================
    // USING ONE
    // ========================================

    /// <summary>The stat block row under a point, or null.</summary>
    private StatBlockRow? StatRowAt(Point point) => _statRows.FirstOrDefault(r => r.Bounds.Contains(point));

    /// <summary>Raised when a stat block is double-clicked: the window opens it to edit.</summary>
    public event Action? StatBlockActivated;

    /// <summary>A click on a stat block selects it; a double-click asks for it to be edited. True if the click was on one.</summary>
    private bool ClickStatBlock(Point point, int clicks)
    {
        if (StatRowAt(point) is not { } row) return false;
        SetSelection(row.Offset, row.Offset + 1);
        if (clicks >= 2) StatBlockActivated?.Invoke();
        return true;
    }

    /// <summary>The stat block the selection or caret is on: selected alone, just after it, or just before it.</summary>
    public StatBlockContent? CurrentStatBlock => CurrentStatBlockOffset is { } at ? _document.StatBlockAt(at) : null;

    private int? CurrentStatBlockOffset
    {
        get
        {
            var (start, length) = Selection;
            if (length == 1 && _document.StatBlockAt(start) != null) return start;
            if (length != 0) return null;
            if (start > 0 && _document.StatBlockAt(start - 1) != null) return start - 1;
            if (_document.StatBlockAt(start) != null) return start;
            return null;
        }
    }

    /// <summary>
    /// Inserts a stat block at the caret in a paragraph of its own, splitting
    /// the paragraph as needed, as a table of contents goes in. One undo step.
    /// </summary>
    public void InsertStatBlock(StatBlockContent block)
    {
        var start = Selection.Start;
        var (index, inner) = _document.Locate(start);
        var paragraph = _document.Paragraphs[index];
        var normal = _document.Styles.Get(StyleSheet.NormalStyle);
        var paragraphFormat = StyleSheet.ApplyTo(paragraph.Format with { SectionEnd = null, BreakBefore = BreakKind.None }, normal) with { List = ListKind.None };

        var parts = new List<Paragraph>();
        if (paragraph.Length > 0 && inner > 0) parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format));
        parts.Add(new Paragraph(new[] { Run.ForStatBlock(block, normal.Character) }, paragraphFormat));
        if (paragraph.Length > 0 && inner < paragraph.Length) parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format));
        if (paragraph.Length == 0) parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format));

        ReplaceSelection(new DocumentFragment(parts));
    }

    /// <summary>
    /// Inserts whole paragraphs at the caret, as reference text goes in: the
    /// paragraph the caret is in is split, and they stand between its halves.
    /// One undo step.
    /// </summary>
    public void InsertParagraphs(IReadOnlyList<Paragraph> paragraphs)
    {
        if (paragraphs.Count == 0) return;
        var (index, inner) = _document.Locate(Selection.Start);
        var paragraph = _document.Paragraphs[index];

        var parts = new List<Paragraph>();
        if (paragraph.Length > 0 && inner > 0) parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format));
        parts.AddRange(paragraphs);
        parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format with { BreakBefore = BreakKind.None }));
        ReplaceSelection(new DocumentFragment(parts));
    }

    /// <summary>Adds a paragraph after everything else, the caret left where it was. One undo step.</summary>
    public void AppendParagraph(Paragraph paragraph) => AppendParagraphs(new[] { paragraph });

    /// <summary>Adds paragraphs after everything else, the caret left where it was. One undo step.</summary>
    public void AppendParagraphs(IReadOnlyList<Paragraph> paragraphs)
    {
        if (paragraphs.Count == 0) return;
        var caret = Selection;
        var end = _document.Length;
        var last = _document.Paragraphs[^1];
        Undo.Apply(_document, end, 0, new DocumentFragment(new[] { new Paragraph(Array.Empty<Run>(), last.Format) }.Concat(paragraphs).ToList()), _caretIndex);
        SetSelectionSilently(caret.Start, caret.Start + caret.Length);
        InvalidateLayoutCache();
        RaiseTextChanged();
        RaiseSelectionChanged();
    }

    /// <summary>Replaces the stat block the caret is on with an edited one, in place. One undo step; false when the caret is on none.</summary>
    public bool ReplaceStatBlock(StatBlockContent block)
    {
        if (CurrentStatBlockOffset is not { } at) return false;
        var (index, _) = _document.Locate(at);
        var format = _document.Paragraphs[index].Runs.First(r => r.IsStatBlock).Format;
        SetSelection(at, at + 1);
        ReplaceSelection(new DocumentFragment(new[] { new Paragraph(new[] { Run.ForStatBlock(block, format) }, _document.Paragraphs[index].Format) }));
        SetSelection(at, at + 1);
        return true;
    }

    /// <summary>For checks: each stat block row now laid out, as its line's text (empty for the top and bottom), bounds and page.</summary>
    internal IReadOnlyList<(string Text, Rect Bounds, int Page)> StatRowsForTesting() =>
        _statRows.Select(r => (r.Line?.Text ?? (r.Top ? "<top>" : "<bottom>"), r.Bounds, r.Page)).ToList();
}

/// <summary>
/// A stat block's one character in its line: a thin row, the top of the block,
/// drawing nothing. The editor draws every row, this one's included, from where
/// the layout placed them.
/// </summary>
public sealed class StatBlockTextRun : DrawableTextRun
{
    public StatBlockTextRun(TextRunProperties properties, double width, double? height = null)
    {
        Properties = properties;
        var em = properties.FontRenderingEmSize;
        Size = new Size(Math.Max(1, width), height ?? em * 0.6);
        Baseline = Size.Height * 0.8;
    }

    public override Size Size { get; }
    public override TextRunProperties Properties { get; }
    public override double Baseline { get; }
    public override void Draw(DrawingContext drawingContext, Point origin) { }
}

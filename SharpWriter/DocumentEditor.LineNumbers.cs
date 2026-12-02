using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using SharpWriter.Model;

namespace SharpWriter;

// Line numbers (Phase 54), as Word's: down the left of each column of a
// section's text, in page layout and print (not draft view, as Word's), every
// body line counted, blank ones too, except a table's and a paragraph's that
// suppresses them.
public partial class DocumentEditor
{
    /// <summary>One shown number: where its right-hand edge and baseline are, and on which page.</summary>
    private readonly record struct LineNumberMark(int Page, double Right, double Baseline, int Number);

    /// <summary>The numbers to draw, worked out from the lines as laid out.</summary>
    private IReadOnlyList<LineNumberMark> LineNumberMarks()
    {
        if (!Paginated || InTextMode || _sections.Count == 0 || _sections.All(s => s.Format.LineNumbers == null)) return Array.Empty<LineNumberMark>();
        var counted = new List<(PlacedLine Line, int Page, int Section, LineNumbering Numbering)>();
        foreach (var placed in _lines)
        {
            if (placed.Page < 0 || placed.Para < 0 || placed.Para >= _document.Paragraphs.Count) continue;
            var section = placed.Para < _sectionOf.Length ? _sectionOf[placed.Para] : 0;
            if (section >= _sections.Count || _sections[section].Format.LineNumbers is not { } numbering) continue;
            var format = _document.Paragraphs[placed.Para].Format;
            if (format.InTable || format.SuppressLineNumbers) continue;
            counted.Add((placed, placed.Page, section, numbering.Sanitized()));
        }
        var numbers = LineNumbering.Number(counted.Select(c => (c.Page, c.Section, c.Numbering)).ToList());
        var marks = new List<LineNumberMark>();
        for (var i = 0; i < counted.Count; i++)
        {
            if (numbers[i] is not { } number) continue;
            var (placed, page, section, numbering) = counted[i];
            if (page >= _pages.Count) continue;
            var left = ColumnLeft(_pages[page], _sections[section].Setup, placed.X);
            marks.Add(new LineNumberMark(page, left - numbering.EffectiveDistance * Scale, placed.Y + placed.Line.Baseline, number));
        }
        return marks;
    }

    /// <summary>The left edge of the column a line is in, on its page: the text area's, or a later column's.</summary>
    private double ColumnLeft(PageBox page, PageSetup setup, double x)
    {
        var left = page.Content.X;
        if (setup.Columns <= 1) return left;
        var widths = setup.ColumnWidths();
        var edge = left;
        for (var c = 0; c < widths.Length; c++)
        {
            var right = edge + widths[c] * Scale;
            if (x < right + setup.ColumnSpacing * Scale / 2 || c == widths.Length - 1) return edge;
            edge = right + setup.ColumnSpacing * Scale;
        }
        return left;
    }

    /// <summary>The numbers' lettering: the Normal style's, as Word's Line Number style takes it.</summary>
    private Typeface LineNumberTypeface(out double size)
    {
        var normal = _document.Styles.Contains("Normal") ? _document.Styles.Get("Normal").Character : CharacterFormat.Default;
        size = normal.FontSize * Scale;
        return new Typeface(CloudFonts.FamilyFor(normal.FontFamily));
    }

    /// <summary>Draws one page's line numbers (or every page's on screen), right-aligned in the margin, on each line's baseline.</summary>
    private void DrawLineNumbers(DrawingContext context, int? onlyPage, bool print)
    {
        var marks = LineNumberMarks();
        if (marks.Count == 0) return;
        var typeface = LineNumberTypeface(out var size);
        var ink = print ? Brushes.Black : Foreground ?? Brushes.Black;
        foreach (var mark in marks)
        {
            if (onlyPage is { } only && mark.Page != only) continue;
            if (onlyPage == null && !OnScreen(mark.Baseline - size, mark.Baseline + size)) continue;
            var text = new FormattedText(mark.Number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, ink);
            context.DrawText(text, new Point(mark.Right - text.WidthIncludingTrailingWhitespace, mark.Baseline - text.Baseline));
        }
    }

    /// <summary>For checks: the numbers shown, each with its page, in order.</summary>
    internal IReadOnlyList<(int Page, int Number, double Right, double Baseline)> LineNumbersForTesting() =>
        LineNumberMarks().Select(m => (m.Page, m.Number, m.Right, m.Baseline)).ToList();

    /// <summary>The caret's section's line numbers, for the dialog; null for none.</summary>
    public LineNumbering? CurrentLineNumbers => CurrentSection.Format.LineNumbers;

    /// <summary>Line numbers, or none, for the whole document or the caret's section, as Word's Apply to. One undo step.</summary>
    public void SetLineNumbers(LineNumbering? numbering, bool wholeDocument)
    {
        var formats = _document.SectionFormats().ToList();
        var current = CurrentSection.Index;
        for (var i = 0; i < formats.Count; i++)
            if (wholeDocument || i == current) formats[i] = formats[i] with { LineNumbers = numbering?.Sanitized() };
        ApplySectionFormats(formats);
    }
}

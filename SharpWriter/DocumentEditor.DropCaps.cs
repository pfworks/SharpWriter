using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using SharpWriter.Model;

namespace SharpWriter;

// Drop caps (Phase 48). A paragraph with one keeps its text as it is: its
// first letter is a run of its own that takes no room in the line, and is
// drawn large beside the paragraph's first lines, its baseline on the last
// of them; Dropped, those lines start further in by its width and distance;
// In Margin, it stands in the margin beside them and they do not move.
public partial class DocumentEditor
{
    /// <summary>The paragraph with its first letter a run of its own, and that run; the paragraph itself and null when it has no drop cap.</summary>
    private static (Paragraph Laid, Run? Cap) DropCapSplit(Paragraph paragraph)
    {
        if (paragraph.Format.DropCap == null || paragraph.Runs.Count == 0 || paragraph.Runs[0] is not { IsObject: false, Length: > 0 } first ||
            char.IsWhiteSpace(first.Text[0]))
            return (paragraph, null);
        // Hidden, so a paragraph does not join it to the text after it (runs of one format are merged); taken out of the line by the caller.
        var runs = new List<Run> { first.Slice(0, 1).WithFormat(first.Format with { Hidden = true }) };
        if (first.Length > 1) runs.Add(first.Slice(1, first.Length - 1));
        runs.AddRange(paragraph.Runs.Skip(1));
        var laid = new Paragraph(runs, paragraph.Format);
        return (laid, laid.Runs[0]);
    }

    /// <summary>
    /// A paragraph's drop cap laid out: its letter at the size that reaches
    /// from the first line's capitals down to the last dropped line's
    /// baseline, and how far it pushes those lines in.
    /// </summary>
    private void BuildDropCap(ParaInfo info, Paragraph paragraph)
    {
        info.DropCap = null;
        info.DropLines = 0;
        info.DropLead = info.DropGap = 0;
        if (paragraph.Format.DropCap is not { } drop || DropCapSplit(paragraph).Cap is not { } cap) return;
        var scale = Scale;
        var format = cap.Format with { FontFamily = drop.Font ?? cap.Format.FontFamily, Underline = false, Strikethrough = false, Position = VerticalPosition.Normal };
        var lines = Math.Clamp(drop.Lines, 1, DropCap.MaximumLines);
        var lineHeight = double.IsNaN(info.LineHeight) ? cap.Format.FontSize * scale * 1.17 * paragraph.Format.LineSpacing : info.LineHeight;
        // Tall enough to reach the first line's capitals from the last line's baseline, by each font's own capital height.
        var reach = (lines - 1) * lineHeight + cap.Format.FontSize * scale * CapShare(TypefaceFor(cap.Format));
        var size = Math.Max(cap.Format.FontSize * scale, reach / CapShare(TypefaceFor(format)));
        if (InTextMode) size = TextFontPoints * scale;   // on the grid, the letter in its cell
        var layout = new TextLayout(cap.Text, InTextMode ? new Typeface(TextModeFont) : TypefaceFor(format), size, BrushFor(format));
        info.DropCap = layout;
        info.DropLines = InTextMode ? 1 : lines;
        info.DropGap = drop.Distance * scale;
        info.DropInMargin = drop.Kind == DropCapKind.InMargin;
        info.DropLead = info.DropInMargin ? 0 : layout.WidthIncludingTrailingWhitespace + info.DropGap + (InTextMode ? 0 : 2 * scale);
    }

    /// <summary>A font's capital height as a share of its size, from its metrics (0.7 when it says none).</summary>
    private static double CapShare(Typeface typeface)
    {
        try
        {
            // A capital H's height (Avalonia 11.1's metrics have no cap height of their own).
            var glyphs = typeface.GlyphTypeface;
            return glyphs.TryGetGlyphMetrics(glyphs.GetGlyph('H'), out var h) && h.Height != 0 && glyphs.Metrics.DesignEmHeight > 0
                ? Math.Abs((double)h.Height) / glyphs.Metrics.DesignEmHeight : 0.7;
        }
        catch { return 0.7; }
    }

    /// <summary>How much further in a paragraph's line starts for its drop cap, in DIPs: the dropped lines', nothing after.</summary>
    private double DropLead(int paragraph, int lineNumber) =>
        paragraph >= 0 && paragraph < _paras.Count && lineNumber < _paras[paragraph].DropLines ? _paras[paragraph].DropLead : 0;

    /// <summary>The drop cap, beside its paragraph's first lines: its baseline on the last of them (or the paragraph's last line, if it has fewer).</summary>
    private void DrawDropCap(DrawingContext context, ParaInfo info, PlacedLine first)
    {
        var cap = info.DropCap!;
        var lines = _lines.Where(l => l.Para == first.Para && l.Page == first.Page).Take(info.DropLines).ToList();
        var last = lines.Count > 0 ? lines[^1] : first;
        var baseline = last.Y + last.Line.Baseline;
        var x = info.DropInMargin ? first.X - cap.WidthIncludingTrailingWhitespace - info.DropGap - 2 * Scale : first.X - info.DropLead;
        cap.Draw(context, new Point(x, baseline - cap.Baseline));
    }

    /// <summary>
    /// Insert ▸ Drop Capital: the caret's paragraph given a drop cap, or none
    /// (null). One undo step. False when its first character can be none
    /// (an empty paragraph, or one that starts with a picture or a space).
    /// </summary>
    public bool SetDropCap(DropCap? drop)
    {
        var at = _document.Locate(Selection.Start).Index;
        if (drop != null && DropCapSplit(_document.Paragraphs[at].WithFormat(_document.Paragraphs[at].Format with { DropCap = drop })).Cap == null) return false;
        var (start, length) = Selection;
        SetSelection(_document.StartOfParagraph(at), _document.StartOfParagraph(at));
        ApplyParagraphFormat(f => f with { DropCap = drop });
        SetSelection(start, start + length);
        return true;
    }

    /// <summary>The caret's paragraph's drop cap, or null.</summary>
    public DropCap? CurrentDropCap => _document.ParagraphFormatAt(Selection.Start).DropCap;

    /// <summary>Each line as placed: its paragraph, where its text starts and its top (DIPs), and its first character's place in the paragraph.</summary>
    public IReadOnlyList<(int Paragraph, double X, double Y, int InnerStart)> LinesLaid()
    {
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        return _lines.Select(l => (l.Para, l.X, l.Y, l.InnerStart)).ToList();
    }

    /// <summary>Each drop cap as drawn: its paragraph, its letter, its box (DIPs).</summary>
    public IReadOnlyList<(int Paragraph, string Letter, Rect Bounds)> DropCapsLaid()
    {
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        var found = new List<(int, string, Rect)>();
        foreach (var first in _lines.Where(l => l.First && l.Para < _paras.Count && _paras[l.Para].DropCap != null))
        {
            var info = _paras[first.Para];
            var cap = info.DropCap!;
            var lines = _lines.Where(l => l.Para == first.Para && l.Page == first.Page).Take(info.DropLines).ToList();
            var last = lines.Count > 0 ? lines[^1] : first;
            var x = info.DropInMargin ? first.X - cap.WidthIncludingTrailingWhitespace - info.DropGap - 2 * Scale : first.X - info.DropLead;
            var top = last.Y + last.Line.Baseline - cap.Baseline;
            found.Add((first.Para, Laid[first.Para].Text[..1], new Rect(x, top, cap.WidthIncludingTrailingWhitespace, cap.Height)));
        }
        return found;
    }
}

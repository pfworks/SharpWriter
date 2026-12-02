using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using SharpWriter.Model;

namespace SharpWriter;

// Paragraph boxes: read-aloud text and sidebars (14.1).
//
// A box changes no line, only the space between paragraphs: within a box
// they are ParagraphBox.Gap apart, and at its top and bottom there is room
// for its padding (SpaceBeforeOf, SpaceAfterOf). A band runs from the padding
// above its first line to the padding below its last, so neighbours with an
// equal box meet and are drawn as one. A box breaks where
// the column or page does, and is drawn again on the far side, each part
// closed, as Word draws a bordered paragraph split over pages.
public partial class DocumentEditor
{
    /// <summary>One stretch of a box, in one column of one page.</summary>
    private readonly record struct BoxBand(ParagraphBox Box, Rect Bounds);

    /// <summary>Whether two paragraphs share a box: neighbours with an equal one, neither in a table.</summary>
    private bool SharesBox(int paragraph, int neighbour) =>
        neighbour >= 0 && neighbour < Laid.Count &&
        Laid[paragraph].Format is { Box: { } box, InTable: false } &&
        Laid[neighbour].Format is { InTable: false } other && other.Box == box;

    /// <summary>
    /// The space laid out above a paragraph, in points: its own, except within
    /// a box, where the box's <see cref="ParagraphBox.Gap"/> below the one before
    /// stands for both; and at a box's top, at least the box's padding.
    /// </summary>
    private double SpaceBeforeOf(int paragraph)
    {
        var format = Laid[paragraph].Format;
        if (format.Box == null || format.InTable) return format.SpaceBefore;
        return SharesBox(paragraph, paragraph - 1) ? 0 : Math.Max(format.SpaceBefore, ParagraphBox.Padding);
    }

    /// <summary>The space laid out below a paragraph, in points; see <see cref="SpaceBeforeOf"/>.</summary>
    private double SpaceAfterOf(int paragraph)
    {
        var format = Laid[paragraph].Format;
        if (format.Box == null || format.InTable) return format.SpaceAfter;
        return SharesBox(paragraph, paragraph + 1) ? ParagraphBox.Gap : Math.Max(format.SpaceAfter, ParagraphBox.Padding);
    }

    /// <summary>The boxes, as the lines are now placed.</summary>
    private List<BoxBand> BoxBands()
    {
        var bands = new List<BoxBand>();
        var scale = Scale;

        ParagraphBox? box = null;
        double left = 0, right = 0, top = 0, bottom = 0, column = 0;
        var page = -1;

        // Each stretch stands its padding above its first line and below its
        // last, at a column or page break as at the box's own ends.
        var padding = ParagraphBox.Padding * scale;
        void Close()
        {
            if (box != null) bands.Add(new BoxBand(box, new Rect(left, top, right - left, bottom + padding - top)));
            box = null;
        }

        for (var k = 0; k < _lines.Count; k++)
        {
            var line = _lines[k];
            var format = Laid[line.Para].Format;
            if (format.Box is not { } lineBox || format.InTable) { Close(); continue; }

            // The column it is in: the text's own span widened by the indents, then narrowed to stand Inset outside the text.
            var columnLeft = line.X - format.EffectiveIndentLeft * scale;
            var columnRight = line.X + line.ColumnWidth + format.IndentRight * scale;
            var boxLeft = columnLeft + Math.Max(0, format.EffectiveIndentLeft - ParagraphBox.Inset) * scale;
            var boxRight = columnRight - Math.Max(0, format.IndentRight - ParagraphBox.Inset) * scale;

            // The same box carries on down the same column, across the gap
            // between its paragraphs; anything else starts another.
            var continues = box != null && box == lineBox && line.Page == page && Math.Abs(line.Clip.X - column) < 0.5 &&
                            line.Y <= bottom + (ParagraphBox.Gap + 0.5) * scale;
            if (!continues)
            {
                Close();
                box = lineBox;
                (left, right, top, page, column) = (boxLeft, boxRight, line.Y - padding, line.Page, line.Clip.X);
            }
            else
            {
                left = Math.Min(left, boxLeft);
                right = Math.Max(right, boxRight);
            }
            bottom = line.Y + line.Height;
        }
        Close();
        return bands;
    }

    /// <summary>
    /// Draws the boxes under the text: the shading, then the rules. On the text
    /// screen only the rules, in the screen's own rule colour; for print, the
    /// colours as they are, never turned for a dark page.
    /// </summary>
    private void DrawBoxes(DrawingContext context, Rect? sheet = null)
    {
        foreach (var (box, bounds) in BoxBands())
        {
            if (sheet is { } paper ? bounds.Bottom <= paper.Y || bounds.Y >= paper.Bottom : !OnScreen(bounds)) continue;

            IBrush Paint(string hex, bool isLine) => sheet != null
                ? new SolidColorBrush(Color.Parse(hex))
                : InTextMode ? PaletteBrush(_textPalette.Rule) : InkBrush(hex, isLine);

            if (!InTextMode && box.Fill.Length > 0)
                context.FillRectangle(Paint(box.Fill, isLine: false), bounds);

            if (!box.HasBorder) continue;
            var width = InTextMode ? Math.Max(1, TextCell.Height / 12) : Math.Max(1, box.BorderWidth * Scale);
            var style = InTextMode ? BorderStyle.Single : box.Style;
            var pen = new Pen(Paint(box.Border, isLine: true), width)
            {
                DashStyle = style switch
                {
                    BorderStyle.Dotted => new DashStyle(new double[] { 1, 1 }, 0),
                    BorderStyle.Dashed => new DashStyle(new double[] { 3, 2 }, 0),
                    _ => null,
                },
            };

            // Each ruled side, from corner to corner; a double rule is two, a width apart, the second inside the first.
            void Sides(Rect r)
            {
                var half = width / 2;
                if (box.Has(BoxEdges.Top)) context.DrawLine(pen, new Point(r.X, r.Y + half), new Point(r.Right, r.Y + half));
                if (box.Has(BoxEdges.Bottom)) context.DrawLine(pen, new Point(r.X, r.Bottom - half), new Point(r.Right, r.Bottom - half));
                if (box.Has(BoxEdges.Left)) context.DrawLine(pen, new Point(r.X + half, r.Y), new Point(r.X + half, r.Bottom));
                if (box.Has(BoxEdges.Right)) context.DrawLine(pen, new Point(r.Right - half, r.Y), new Point(r.Right - half, r.Bottom));
            }
            Sides(bounds);
            if (style == BorderStyle.Double && bounds.Width > width * 6 && bounds.Height > width * 6)
                Sides(new Rect(bounds.X + (box.Has(BoxEdges.Left) ? width * 2 : 0), bounds.Y + (box.Has(BoxEdges.Top) ? width * 2 : 0),
                               bounds.Width - (box.Has(BoxEdges.Left) ? width * 2 : 0) - (box.Has(BoxEdges.Right) ? width * 2 : 0),
                               bounds.Height - (box.Has(BoxEdges.Top) ? width * 2 : 0) - (box.Has(BoxEdges.Bottom) ? width * 2 : 0)));
        }
    }

    /// <summary>For checks: each box stretch now laid out, as its fill and bounds.</summary>
    internal IReadOnlyList<(string Fill, Rect Bounds)> BoxesForTesting()
    {
        var list = new List<(string, Rect)>();
        foreach (var band in BoxBands()) list.Add((band.Box.Fill, band.Bounds));
        return list;
    }
}

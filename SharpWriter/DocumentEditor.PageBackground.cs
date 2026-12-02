using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using SharpWriter.Model;

namespace SharpWriter;

// Watermarks and page borders (Phase 53), as Word's: drawn on the page in page
// layout, in print and in PDF; draft view shows neither, as Word's.
public partial class DocumentEditor
{
    /// <summary>The section a page belongs to.</summary>
    private SectionRegion SectionOfPage(PageBox page) => _sections[Math.Clamp(page.Section, 0, _sections.Count - 1)];

    /// <summary>
    /// A page's watermark, behind everything on it, and its border. For print
    /// the colours are as they are; on screen they are turned for a dark page
    /// as the text's are.
    /// </summary>
    private void DrawPageBackground(DrawingContext context, PageBox page, bool print)
    {
        if (InTextMode || _sections.Count == 0) return;
        var format = SectionOfPage(page).Format;
        IBrush Paint(string hex) => print ? new SolidColorBrush(Color.Parse(hex)) : InkBrush(hex);
        if (format.Watermark is { } watermark && !page.Blank) DrawWatermark(context, page, watermark, Paint);
        if (format.PageBorder is { } border && border.OnPage(page.FirstOfSection)) DrawPageBorder(context, page, SectionOfPage(page).Setup, border, Paint);
    }

    private void DrawWatermark(DrawingContext context, PageBox page, Watermark watermark, Func<string, IBrush> paint)
    {
        var area = page.Content;
        var centre = area.Center;
        if (watermark.Kind == WatermarkKind.Picture)
        {
            if (watermark.Picture is not { } picture || ImageCache.Get(picture) is not { } bitmap) return;
            var (w, h) = watermark.BoxSize(area.Width / Scale, area.Height / Scale);
            var rect = new Rect(centre.X - w * Scale / 2, centre.Y - h * Scale / 2, w * Scale, h * Scale);
            using (context.PushOpacity(watermark.Washout ? 0.3 : 1))
                context.DrawImage(bitmap, rect);
            return;
        }
        if (watermark.Text.Length == 0) return;

        // The words measured at one size, then stretched to the box Word gives them: as
        // Word's WordArt, the line's whole height, ascent and descent, fills the box's.
        // Half see-through in the brush itself: an opacity pushed round the turn left the
        // turn on what was drawn after it, on screen (Avalonia 11.1).
        var ink = paint(watermark.Colour);
        if (watermark.SemiTransparent && ink is ISolidColorBrush solid) ink = new SolidColorBrush(solid.Color, 0.5);
        var text = WatermarkText(watermark, ink);
        var textWidth = Math.Max(1, text.WidthIncludingTrailingWhitespace);
        var textHeight = Math.Max(1, text.Height);
        var (boxWidth, boxHeight) = watermark.BoxSize(area.Width / Scale, area.Height / Scale);
        var matrix = Matrix.CreateTranslation(-textWidth / 2, -textHeight / 2)
                     * Matrix.CreateScale(boxWidth * Scale / textWidth, boxHeight * Scale / textHeight)
                     * (watermark.Diagonal ? Matrix.CreateRotation(-Math.PI / 4) : Matrix.Identity)
                     * Matrix.CreateTranslation(centre.X, centre.Y);
        using (context.PushTransform(matrix))
        {
            context.DrawText(text, new Point(0, 0));
        }
    }

    private void DrawPageBorder(DrawingContext context, PageBox page, PageSetup setup, PageBorder border, Func<string, IBrush> paint)
    {
        var (x, y, w, h) = border.Bounds(setup);
        var bounds = new Rect(page.Paper.X + x * Scale, page.Paper.Y + y * Scale, w * Scale, h * Scale);
        var width = Math.Max(1, border.Width * Scale);
        var pen = new Pen(paint(border.Colour), width)
        {
            DashStyle = border.Style switch
            {
                BorderStyle.Dotted => new DashStyle(new double[] { 1, 1 }, 0),
                BorderStyle.Dashed => new DashStyle(new double[] { 3, 2 }, 0),
                _ => null,
            },
        };
        void Sides(Rect r)
        {
            var half = width / 2;
            if (border.Has(BoxEdges.Top)) context.DrawLine(pen, new Point(r.X, r.Y + half), new Point(r.Right, r.Y + half));
            if (border.Has(BoxEdges.Bottom)) context.DrawLine(pen, new Point(r.X, r.Bottom - half), new Point(r.Right, r.Bottom - half));
            if (border.Has(BoxEdges.Left)) context.DrawLine(pen, new Point(r.X + half, r.Y), new Point(r.X + half, r.Bottom));
            if (border.Has(BoxEdges.Right)) context.DrawLine(pen, new Point(r.Right - half, r.Y), new Point(r.Right - half, r.Bottom));
        }
        Sides(bounds);
        // A double rule is two, a rule's width apart, the second inside the first.
        if (border.Style == BorderStyle.Double) Sides(bounds.Deflate(width * 2));
    }

    /// <summary>A watermark's words at 100 points, as drawn and measured.</summary>
    private static FormattedText WatermarkText(Watermark watermark, IBrush brush) =>
        new(watermark.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(CloudFonts.FamilyFor(watermark.Font)), 100, brush);



    /// <summary>The caret's section's watermark, for the dialog.</summary>
    public Watermark? CurrentWatermark => CurrentSection.Format.Watermark;

    /// <summary>The caret's section's page border, for the dialog.</summary>
    public PageBorder? CurrentPageBorder => CurrentSection.Format.PageBorder;

    /// <summary>
    /// A watermark on every page, or none: on every section, as Word's goes in
    /// every section's headers. One undo step.
    /// </summary>
    public void SetWatermark(Watermark? watermark) =>
        ApplySectionFormats(_document.SectionFormats().Select(f => f with { Watermark = watermark }).ToList());

    /// <summary>A page border, or none, for the whole document or the caret's section, as Word's Apply to. One undo step.</summary>
    public void SetPageBorder(PageBorder? border, bool wholeDocument)
    {
        var formats = _document.SectionFormats().ToList();
        var current = CurrentSection.Index;
        for (var i = 0; i < formats.Count; i++)
            if (wholeDocument || i == current) formats[i] = formats[i] with { PageBorder = border };
        ApplySectionFormats(formats);
    }

    /// <summary>For checks: each page's watermark and border as drawn, in DIPs on the desk (empty rectangles for none).</summary>
    internal IReadOnlyList<(bool Watermark, Rect Border)> PageBackgroundsForTesting()
    {
        var list = new List<(bool, Rect)>();
        foreach (var page in _pages)
        {
            var format = SectionOfPage(page).Format;
            var rect = default(Rect);
            if (format.PageBorder is { } border && border.OnPage(page.FirstOfSection))
            {
                var (x, y, w, h) = border.Bounds(SectionOfPage(page).Setup);
                rect = new Rect(page.Paper.X + x * Scale, page.Paper.Y + y * Scale, w * Scale, h * Scale);
            }
            list.Add((format.Watermark != null && !page.Blank, rect));
        }
        return list;
    }
}

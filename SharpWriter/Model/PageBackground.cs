using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>What a watermark is (Phase 53): words across the page, or a picture behind the text.</summary>
public enum WatermarkKind
{
    Text,
    Picture,
}

/// <summary>
/// A watermark, as Word's Printed Watermark: words or a picture drawn faintly
/// behind the text of every page of a section, centred on the text area. Word
/// keeps it in the section's headers; #Writer keeps it on the section.
/// </summary>
public sealed record Watermark
{
    /// <summary>Word's choices of words, in Word's order.</summary>
    public static readonly IReadOnlyList<string> Words = new[]
    {
        "ASAP", "CONFIDENTIAL", "COPY", "DO NOT COPY", "DRAFT", "ORIGINAL", "PERSONAL", "SAMPLE", "TOP SECRET", "URGENT",
    };

    /// <summary>The font sizes offered, as Word's; 0 is Auto, sized to the page.</summary>
    public static readonly IReadOnlyList<int> Sizes = new[] { 0, 36, 40, 44, 48, 54, 60, 66, 72, 80, 90, 96, 105, 120, 144 };

    /// <summary>Picture scales offered, as Word's, in per cent; 0 is Auto.</summary>
    public static readonly IReadOnlyList<int> Scales = new[] { 0, 50, 100, 150, 200, 500 };

    public WatermarkKind Kind { get; init; }

    /// <summary>The words, for a text watermark.</summary>
    public string Text { get; init; } = "DRAFT";

    public string Font { get; init; } = "Calibri";

    /// <summary>The words' size in points; 0 for Auto, as wide as the text area allows.</summary>
    public double Size { get; init; }

    /// <summary>The words' colour, as #RRGGBB: Word's silver to begin with.</summary>
    public string Colour { get; init; } = "#C0C0C0";

    /// <summary>Drawn half see-through, as Word's Semitransparent.</summary>
    public bool SemiTransparent { get; init; } = true;

    /// <summary>Corner to corner, rising to the right (Word's 315° turn); else straight across.</summary>
    public bool Diagonal { get; init; } = true;

    /// <summary>The picture, for a picture watermark.</summary>
    public ImageContent? Picture { get; init; }

    /// <summary>The picture's scale in per cent; 0 for Auto, as wide as the text area.</summary>
    public double Scale { get; init; }

    /// <summary>Faded, as Word's Washout, so text reads over it.</summary>
    public bool Washout { get; init; } = true;

    /// <summary>
    /// The words' box's height over its width, as Word sets it: three over the
    /// number of letters (spaces left out, an M or W counted twice). Every one of
    /// Word's own watermarks keeps to it: ASAP 3/4, DRAFT 3/5, SAMPLE 3/7,
    /// DO NOT COPY 3/9, CONFIDENTIAL 3/12. The letters are stretched to fill it.
    /// </summary>
    public double Aspect
    {
        get
        {
            var letters = Text.Count(c => !char.IsWhiteSpace(c)) + Text.Count(c => c is 'M' or 'W');
            return 3.0 / Math.Max(1, letters);
        }
    }

    /// <summary>
    /// The watermark's box in points, centred on the text area, as Word sizes
    /// its own: Auto words straight across as wide as the text area; corner to
    /// corner, its width and height together 1.41 times the text area's width
    /// (so the turned box spans it); their height by <see cref="Aspect"/>. A
    /// sized one is that tall. An Auto picture as wide as the text area, kept
    /// to its height; a scaled one its own size scaled.
    /// </summary>
    public (double Width, double Height) BoxSize(double contentWidth, double contentHeight)
    {
        if (Kind == WatermarkKind.Picture)
        {
            // As Word's, the scale is of the picture's own size, from its pixels.
            if (Picture is not { } picture || picture.PixelWidth <= 0 || picture.PixelHeight <= 0) return (0, 0);
            var (naturalWidth, naturalHeight) = ImageContent.NaturalSize(picture.PixelWidth, picture.PixelHeight);
            if (Scale > 0) return (naturalWidth * Scale / 100, naturalHeight * Scale / 100);
            var fit = Math.Min(contentWidth / naturalWidth, contentHeight / naturalHeight);
            return (naturalWidth * fit, naturalHeight * fit);
        }
        var aspect = Aspect;
        if (Size > 0) return (Size / aspect, Size);
        var width = Diagonal ? contentWidth * 1.41 / (1 + aspect) : contentWidth;
        return (width, width * aspect);
    }
}

/// <summary>Which pages of a section a page border goes round, as Word's Apply to.</summary>
public enum PageBorderPages
{
    All,
    FirstOnly,
    AllButFirst,
}

/// <summary>
/// A border round the page, as Word's Page Border: which sides, how they are
/// drawn, and how far from the page's edge (Word's default, 24 points) or
/// from the text.
/// </summary>
public sealed record PageBorder
{
    /// <summary>Word's line widths, in points.</summary>
    public static readonly IReadOnlyList<double> Widths = new[] { 0.25, 0.5, 0.75, 1, 1.5, 2.25, 3, 4.5, 6 };

    public BoxEdges Edges { get; init; } = BoxEdges.All;

    public BorderStyle Style { get; init; }

    /// <summary>The rules' thickness in points: Word's ½ point to begin with.</summary>
    public double Width { get; init; } = 0.5;

    /// <summary>The rules' colour, as #RRGGBB.</summary>
    public string Colour { get; init; } = "#000000";

    /// <summary>Measured from the text, rather than the edge of the page.</summary>
    public bool FromText { get; init; }

    /// <summary>How far each side stands from the page's edge (or, from the text, outside it), in points.</summary>
    public double Top { get; init; } = 24;
    public double Bottom { get; init; } = 24;
    public double Left { get; init; } = 24;
    public double Right { get; init; } = 24;

    public PageBorderPages Pages { get; init; }

    /// <summary>Whether a side is ruled.</summary>
    public bool Has(BoxEdges edge) => (Edges & edge) != 0;

    /// <summary>Whether it goes round a page: the section's first, or one after.</summary>
    public bool OnPage(bool firstOfSection) => Pages switch
    {
        PageBorderPages.FirstOnly => firstOfSection,
        PageBorderPages.AllButFirst => !firstOfSection,
        _ => true,
    };

    /// <summary>How far the header and footer stand from the paper's edge, in points: Word's half inch, as #Writer's DOCX and RTF give it.</summary>
    public const double FurnitureDistance = 36;

    /// <summary>
    /// The border's rectangle on a page, in points from its top left: in from
    /// the paper's edges by the distances; or, from the text, out from the
    /// text's sides and round the header and footer (Word's default, Surround
    /// header and footer), adding the rule's own width as Word does.
    /// </summary>
    public (double X, double Y, double Width, double Height) Bounds(PageSetup setup)
    {
        if (!FromText)
            return (Left, Top, setup.PageWidth - Left - Right, setup.PageHeight - Top - Bottom);
        var x = setup.MarginLeft - Left - Width;
        var y = Math.Max(0, Math.Min(setup.MarginTop, FurnitureDistance) - Top - Width);
        var bottom = Math.Min(setup.PageHeight, setup.PageHeight - Math.Min(setup.MarginBottom, FurnitureDistance) + Bottom + Width);
        return (x, y, setup.ContentWidth + Left + Right + Width * 2, bottom - y);
    }
}

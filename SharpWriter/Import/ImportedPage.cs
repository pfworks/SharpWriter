using System;
using System.Linq;
using SharpWriter.Model;

namespace SharpWriter.Import;

/// <summary>
/// A page as a file states it - width, height, margins, in points - as
/// SharpWriter's page setup: a named paper where the size is a standard one,
/// held portrait, with the orientation saying which way round it is.
/// </summary>
public static class ImportedPage
{
    /// <summary>
    /// <paramref name="fallback"/> with whatever the file said in place of
    /// what it did not. Sizes within two points of a standard paper are that
    /// paper; anything else keeps its own size under a name that says what it
    /// is.
    /// </summary>
    public static PageSetup From(PageSetup fallback, double? width, double? height,
                                 double? left, double? right, double? top, double? bottom)
    {
        var setup = fallback;

        if (width is > 0 && height is > 0)
        {
            var (shortSide, longSide) = (Math.Min(width.Value, height.Value), Math.Max(width.Value, height.Value));
            var paper = PaperSize.Standard.FirstOrDefault(p =>
                            Math.Abs(p.Width - shortSide) < 2 && Math.Abs(p.Height - longSide) < 2)
                        ?? new PaperSize(
                            $"{PageSetup.PointsToInches(shortSide):0.##} \u00D7 {PageSetup.PointsToInches(longSide):0.##} in",
                            shortSide, longSide);

            setup = setup with
            {
                Paper = paper,
                Orientation = width > height ? PageOrientation.Landscape : PageOrientation.Portrait,
            };
        }

        // Word writes a top or bottom margin negative to mean "at least, and
        // never moved by the header": the size is what matters here.
        if (left is { } l) setup = setup with { MarginLeft = Math.Abs(l) };
        if (right is { } r) setup = setup with { MarginRight = Math.Abs(r) };
        if (top is { } t) setup = setup with { MarginTop = Math.Abs(t) };
        if (bottom is { } b) setup = setup with { MarginBottom = Math.Abs(b) };

        return setup.Sanitized();
    }
}

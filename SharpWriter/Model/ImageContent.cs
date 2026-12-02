using System;

namespace SharpWriter.Model;

/// <summary>How text behaves around a picture.</summary>
public enum ImageWrap
{
    /// <summary>In the line, on the baseline, like a very large character.</summary>
    None,

    /// <summary>Floated to the left of the column, text flowing down its right.</summary>
    Left,

    /// <summary>Floated to the right of the column, text flowing down its left.</summary>
    Right,
}

/// <summary>How closely text beside a floated picture follows it.</summary>
public enum ImageWrapStyle
{
    /// <summary>Text keeps clear of the picture's whole rectangle.</summary>
    Square,

    /// <summary>
    /// Text comes in as far as the picture's own outline: its opaque pixels,
    /// line by line, so a transparent corner or a round shape lets the text
    /// closer. A picture with no transparency wraps as Square.
    /// </summary>
    Tight,

    /// <summary>
    /// Word's Through: Tight, and text may also enter hollows open on the
    /// text's side. With one run of text per line beside a float, that is
    /// the same outline, so SharpWriter wraps it as Tight and keeps the
    /// choice for Word.
    /// </summary>
    Through,
}

/// <summary>
/// A picture embedded in a run.
///
/// The bytes live in the document as base64 rather than a path, so a .swdoc is
/// self-contained and does not break when the original file moves. The cost is
/// file size, which is the right trade for a word processor.
/// </summary>
public sealed record ImageContent
{
    /// <summary>The encoded image, base64.</summary>
    public string Data { get; init; } = "";

    /// <summary>"png", "jpeg", "gif", "bmp" — what <see cref="Data"/> holds.</summary>
    public string Format { get; init; } = "png";

    /// <summary>Natural size in pixels, used to preserve aspect ratio.</summary>
    public int PixelWidth { get; init; } = 1;
    public int PixelHeight { get; init; } = 1;

    /// <summary>Display size in points, the unit the rest of the model uses.</summary>
    public double Width { get; init; } = 72;
    public double Height { get; init; } = 72;

    /// <summary>Description for accessibility and for export alt text.</summary>
    public string AltText { get; init; } = "";

    /// <summary>
    /// Whether text flows beside the picture, and on which side it sits.
    ///
    /// A floating picture stays a single character in the paragraph — the
    /// anchor — so selection, deletion, undo and Find are unaffected. Only its
    /// layout changes: the anchor takes no width, and the picture is drawn in a
    /// rectangle that the surrounding lines wrap around.
    /// </summary>
    public ImageWrap Wrap { get; init; } = ImageWrap.None;

    public bool IsFloating => Wrap != ImageWrap.None;

    /// <summary>How closely the text beside a floated picture follows it. Ignored in line.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ImageWrapStyle WrapStyle { get; init; } = ImageWrapStyle.Square;

    /// <summary>Whether text follows the picture's outline rather than its rectangle.</summary>
    public bool WrapsToOutline => IsFloating && WrapStyle != ImageWrapStyle.Square;

    /// <summary>
    /// Gap between a floated picture and the text beside it, in points. Word
    /// defaults to 0.13", which is close enough to 9pt to be indistinguishable
    /// and rounder to reason about.
    /// </summary>
    public const double FloatGutter = 9;

    /// <summary>Width the picture denies to the text beside it.</summary>
    public double FloatFootprint => IsFloating ? Width + FloatGutter : 0;

    public double AspectRatio => PixelHeight <= 0 ? 1 : (double)PixelWidth / PixelHeight;

    public byte[] ToBytes() => Data.Length == 0 ? Array.Empty<byte>() : Convert.FromBase64String(Data);

    /// <summary>The MIME type, for DOCX parts and elsewhere.</summary>
    public string MediaType => Format.ToLowerInvariant() switch
    {
        "jpeg" or "jpg" => "image/jpeg",
        "gif" => "image/gif",
        "bmp" => "image/bmp",
        _ => "image/png",
    };

    /// <summary>
    /// Scales to fit a width, keeping the aspect ratio. Used when an image is
    /// wider than the text column, which is otherwise the commonest way to end
    /// up with a picture running off the page.
    /// </summary>
    public ImageContent FitTo(double maxWidth)
    {
        if (maxWidth <= 0 || Width <= maxWidth) return this;

        var scale = maxWidth / Width;
        return this with
        {
            Width = maxWidth,
            Height = Math.Max(1, Height * scale),
        };
    }

    /// <summary>Resizes, optionally keeping the aspect ratio.</summary>
    public ImageContent Resized(double width, double height, bool keepAspect)
    {
        width = Math.Clamp(width, 4, 4000);
        height = Math.Clamp(height, 4, 4000);

        if (keepAspect && AspectRatio > 0)
            height = Math.Max(1, width / AspectRatio);

        return this with { Width = width, Height = height };
    }

    /// <summary>Natural size in points, treating image pixels as 96dpi.</summary>
    public static (double Width, double Height) NaturalSize(int pixelWidth, int pixelHeight)
    {
        var width = pixelWidth * PageSetup.PointsPerInch / PageSetup.DipsPerInch;
        var height = pixelHeight * PageSetup.PointsPerInch / PageSetup.DipsPerInch;
        return (Math.Max(4, width), Math.Max(4, height));
    }
}

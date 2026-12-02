using System;
using System.Runtime.CompilerServices;
using SharpWriter.Model;
using SkiaSharp;

namespace SharpWriter;

/// <summary>
/// A picture's outline for tight wrapping: on each row of pixels, where its
/// opaque part begins and ends. Text beside the picture comes in as far as the
/// outline over the height of its line, and no further.
///
/// Worked out once per picture and kept as long as its bytes are: the bytes
/// are one string shared by every copy of the picture a resize or a re-wrap
/// makes, so the cache is keyed on that string.
/// </summary>
public sealed class ImageOutline
{
    /// <summary>A pixel at least this opaque is part of the picture (out of 255).</summary>
    public const byte Threshold = 26;

    private static readonly ConditionalWeakTable<string, Holder> Cache = new();

    /// <summary>Per row: first and last opaque column, or -1 for a row with none.</summary>
    private readonly int[] _first;
    private readonly int[] _last;

    public int Width { get; }
    public int Height => _first.Length;

    private ImageOutline(int width, int[] first, int[] last)
    {
        Width = width;
        _first = first;
        _last = last;
    }

    private sealed class Holder
    {
        public ImageOutline? Outline;
    }

    /// <summary>
    /// The outline of a picture, or null when it has none worth following: no
    /// transparency at all (Word wraps those to the rectangle too), or bytes
    /// that will not decode.
    /// </summary>
    public static ImageOutline? Of(ImageContent image)
    {
        if (image.Data.Length == 0) return null;
        return Cache.GetValue(image.Data, _ => new Holder { Outline = Compute(image) }).Outline;
    }

    private static ImageOutline? Compute(ImageContent image)
    {
        try
        {
            using var decoded = SKBitmap.Decode(image.ToBytes());
            if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0) return null;
            if (decoded.AlphaType == SKAlphaType.Opaque) return null;

            using var bitmap = decoded.ColorType == SKColorType.Rgba8888
                ? decoded.Copy()
                : decoded.Copy(SKColorType.Rgba8888);
            if (bitmap == null) return null;

            var pixels = bitmap.GetPixelSpan();
            int w = bitmap.Width, h = bitmap.Height, stride = bitmap.RowBytes;
            var first = new int[h];
            var last = new int[h];
            var anyTransparent = false;

            for (var y = 0; y < h; y++)
            {
                first[y] = last[y] = -1;
                var row = y * stride;
                for (var x = 0; x < w; x++)
                {
                    if (pixels[row + x * 4 + 3] < Threshold) { anyTransparent = true; continue; }
                    if (first[y] < 0) first[y] = x;
                    last[y] = x;
                }
            }

            return anyTransparent ? new ImageOutline(w, first, last) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Where the picture is opaque between two heights given as fractions of
    /// its own (0 at the top, 1 at the foot): the leftmost and rightmost
    /// opaque points as fractions of its width, or null if that whole band is
    /// transparent and text may run straight across it.
    /// </summary>
    public (double From, double To)? Extent(double top, double bottom)
    {
        var y0 = Math.Clamp((int)Math.Floor(top * Height), 0, Height - 1);
        var y1 = Math.Clamp((int)Math.Ceiling(bottom * Height) - 1, y0, Height - 1);

        int from = int.MaxValue, to = -1;
        for (var y = y0; y <= y1; y++)
        {
            if (_first[y] < 0) continue;
            from = Math.Min(from, _first[y]);
            to = Math.Max(to, _last[y]);
        }

        return to < 0 ? null : ((double)from / Width, (double)(to + 1) / Width);
    }
}

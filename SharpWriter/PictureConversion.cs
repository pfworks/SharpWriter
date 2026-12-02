using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SharpWriter.Import;

namespace SharpWriter;

/// <summary>
/// Pictures in a Word document that nothing in #Writer can draw — EMF and WMF
/// (an embedded object's preview most often), TIFF — made PNG as the file is
/// read, by Windows' own decoders (GDI+). Installed for the Word reader when
/// the app's code is first loaded; off Windows there is none, and such a
/// picture is left out as before.
/// </summary>
internal static class PictureConversion
{
    /// <summary>Pixels a point the PNG is drawn at: twice the screen's, enough to print.</summary>
    private const double PixelsPerPoint = 2;

    /// <summary>The longest side a converted picture may have, in pixels.</summary>
    private const int MostPixels = 2400;

    [ModuleInitializer]
    internal static void Install()
    {
        if (OperatingSystem.IsWindows()) DocxImporter.ConvertPicture = ToPng;
    }

    /// <summary>The picture as PNG bytes, drawn at the size it is shown at; null when Windows cannot read it.</summary>
    [SupportedOSPlatform("windows")]
    public static byte[]? ToPng(byte[] data, string contentType, double? width, double? height)
    {
        try
        {
            using var input = new MemoryStream(data);
            using var picture = Image.FromStream(input);

            // Its shown size, else its own; never more than the most pixels.
            double w = width is > 0 && height is > 0 ? width.Value * PixelsPerPoint : picture.Width;
            double h = width is > 0 && height is > 0 ? height.Value * PixelsPerPoint : picture.Height;
            var shrink = Math.Min(1, MostPixels / Math.Max(w, h));
            var (pixelsWide, pixelsHigh) = (Math.Max(1, (int)Math.Round(w * shrink)), Math.Max(1, (int)Math.Round(h * shrink)));

            using var bitmap = new Bitmap(pixelsWide, pixelsHigh, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Transparent);
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                graphics.DrawImage(picture, 0, 0, pixelsWide, pixelsHigh);
            }
            using var output = new MemoryStream();
            bitmap.Save(output, ImageFormat.Png);
            return output.ToArray();
        }
        catch (Exception exception) when (exception is ArgumentException or ExternalException or OutOfMemoryException or InvalidOperationException)
        {
            return null;   // not a picture Windows can read: left out, as before
        }
    }
}

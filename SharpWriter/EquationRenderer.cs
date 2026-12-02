using System;
using System.Collections.Generic;
using CSharpMath.SkiaSharp;
using SharpWriter.Model;
using SkiaSharp;

namespace SharpWriter;

/// <summary>
/// Typesets equations with CSharpMath (TeX's own rules, in Latin Modern Math)
/// onto a Skia canvas: for the editor, print and preview through the editor's
/// drawing, and as pictures for the exports that need them.
///
/// Avalonia-free, so the export harness can use it as the app does.
/// </summary>
public static class EquationRenderer
{
    /// <summary>An equation's box at a size: width, and height above and below the baseline. Error when the LaTeX will not parse.</summary>
    public readonly record struct Box(double Width, double Ascent, double Descent, string? Error)
    {
        public double Height => Ascent + Descent;
    }

    /// <summary>Space above and below a display equation, as a share of the font size: LaTeX's display skips, in the editor and every export.</summary>
    public const double DisplaySpace = 0.4;

    private const int Capacity = 256;
    private static readonly Dictionary<(string, bool, double), Box> Measured = new();
    private static readonly Queue<(string, bool, double)> Order = new();
    private static readonly object Lock = new();

    private static MathPainter Painter(EquationContent equation, double fontSize, SKColor colour) => new()
    {
        LaTeX = MathLatex.ForTypesetting(equation.Latex),
        FontSize = (float)Math.Max(1, fontSize),
        TextColor = colour,
        LineStyle = equation.Display ? CSharpMath.Atom.LineStyle.Display : CSharpMath.Atom.LineStyle.Text,
    };

    /// <summary>Why this LaTeX will not typeset, or null when it will.</summary>
    public static string? ErrorIn(string latex)
    {
        if (string.IsNullOrWhiteSpace(latex)) return "The equation is empty.";
        return Measure(new EquationContent { Latex = latex }, 12).Error;
    }

    /// <summary>The equation's box at a font size, in the same units as the size. Cached: layout asks often.</summary>
    public static Box Measure(EquationContent equation, double fontSize)
    {
        var key = (equation.Latex, equation.Display, Math.Round(fontSize, 2));
        lock (Lock)
        {
            if (Measured.TryGetValue(key, out var known)) return known;
        }

        Box box;
        try
        {
            var painter = Painter(equation, fontSize, SKColors.Black);
            var rect = painter.Measure();
            box = painter.ErrorMessage is { } error || string.IsNullOrWhiteSpace(equation.Latex)
                ? new Box(0, 0, 0, painter.ErrorMessage ?? "The equation is empty.")
                : new Box(Math.Max(1, rect.Width), Math.Max(0, -rect.Y), Math.Max(0, rect.Height + rect.Y), null);
        }
        catch (Exception ex)
        {
            box = new Box(0, 0, 0, ex.Message);
        }

        lock (Lock)
        {
            if (Measured.TryAdd(key, box)) Order.Enqueue(key);
            while (Order.Count > Capacity) Measured.Remove(Order.Dequeue());
        }
        return box;
    }

    /// <summary>Draws the equation with its left edge at x and its baseline at y.</summary>
    public static void Draw(SKCanvas canvas, EquationContent equation, double fontSize, SKColor colour, float x, float y)
    {
        var painter = Painter(equation, fontSize, colour);
        painter.Draw(canvas, x, y);
    }

    /// <summary>
    /// The equation as a PNG, for formats that take only pictures: at the
    /// font size given, drawn <paramref name="pixelsPerPoint"/> times over so
    /// it stays sharp in print. Null when the LaTeX will not typeset.
    /// </summary>
    public static (byte[] Png, int PixelWidth, int PixelHeight, Box Box)? ToPng(
        EquationContent equation, double fontSize, SKColor colour, double pixelsPerPoint = 4)
    {
        var box = Measure(equation, fontSize);
        if (box.Error != null) return null;

        var scale = (float)pixelsPerPoint;
        var width = Math.Max(1, (int)Math.Ceiling(box.Width * scale));
        var height = Math.Max(1, (int)Math.Ceiling(box.Height * scale));

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(scale);
        Draw(canvas, equation, fontSize, colour, 0, (float)box.Ascent);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return (data.ToArray(), width, height, box);
    }

    /// <summary>
    /// The equation as SVG, in points, for a vector PDF. CSharpMath draws each
    /// glyph as its outline, so the SVG is all paths: no font needs to be on
    /// the reader's machine. Its size is the box rounded up to whole points, as
    /// Skia writes it, with the baseline <see cref="Box.Ascent"/> from the top.
    /// Null when the LaTeX will not typeset.
    /// </summary>
    public static (string Svg, double Width, double Height, Box Box)? ToSvg(EquationContent equation, double fontSize, SKColor colour)
    {
        var box = Measure(equation, fontSize);
        if (box.Error != null) return null;

        var width = Math.Max(1, Math.Ceiling(box.Width));
        var height = Math.Max(1, Math.Ceiling(box.Height));
        using var stream = new System.IO.MemoryStream();
        using (var canvas = SKSvgCanvas.Create(new SKRect(0, 0, (float)width, (float)height), stream))
            Draw(canvas, equation, fontSize, colour, 0, (float)box.Ascent);

        return (System.Text.Encoding.UTF8.GetString(stream.ToArray()), width, height, box);
    }

    /// <summary>A colour from the model's hex, black when there is none.</summary>
    public static SKColor ColourOf(string? hex) =>
        !string.IsNullOrEmpty(hex) && SKColor.TryParse(hex, out var colour) ? colour : SKColors.Black;
}

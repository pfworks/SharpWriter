using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SharpWriter.Model;
using SkiaSharp;

namespace SharpWriter;

/// <summary>
/// One equation in a line of text. Sized by typesetting it at the run's own
/// font size, it sits on the baseline like a word, its ascent above and its
/// descent below; it is drawn straight onto Skia, so it stays sharp at every
/// zoom and in print.
///
/// LaTeX that will not typeset is shown as its source, in red, so the mistake
/// is visible where it is rather than leaving a hole in the line.
/// </summary>
public sealed class EquationTextRun : DrawableTextRun
{
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#C42B1C"));

    private readonly EquationContent _equation;
    private readonly double _fontSize;
    private readonly EquationRenderer.Box _box;
    private readonly TextLayout? _source;

    public EquationTextRun(EquationContent equation, TextRunProperties properties)
    {
        _equation = equation;
        Properties = properties;
        _fontSize = properties.FontRenderingEmSize;
        _box = EquationRenderer.Measure(equation, _fontSize);

        if (_box.Error != null)
        {
            _source = new TextLayout(
                string.IsNullOrWhiteSpace(equation.Latex) ? "[empty equation]" : equation.Latex,
                properties.Typeface, _fontSize, ErrorBrush);
            Size = new Size(Math.Max(1, _source.Width), _source.Height);
            Baseline = _source.Baseline;
            return;
        }

        // A display equation has room above and below it, as LaTeX's
        // \abovedisplayskip gives one, so stacked equations do not touch.
        _pad = equation.Display ? EquationRenderer.DisplaySpace * _fontSize : 0;
        Size = new Size(_box.Width, Math.Max(1, _box.Height + 2 * _pad));
        Baseline = _box.Ascent + _pad;
    }

    private readonly double _pad;

    public override Size Size { get; }

    /// <inheritdoc cref="ImageTextRun.Properties"/>
    public override TextRunProperties Properties { get; }

    public override double Baseline { get; }

    public override int Length => 1;

    public override void Draw(DrawingContext context, Point origin)
    {
        var bounds = new Rect(origin, Size);
        if (Properties.BackgroundBrush is { } background) context.FillRectangle(background, bounds);

        if (_source != null)
        {
            _source.Draw(context, origin);
            return;
        }

        var colour = Properties.ForegroundBrush is ISolidColorBrush solid
            ? new SKColor(solid.Color.R, solid.Color.G, solid.Color.B, solid.Color.A)
            : SKColors.Black;
        context.Custom(new Operation(bounds, _equation, _fontSize, colour, _pad + _box.Ascent));
    }

    /// <summary>Hands the canvas to CSharpMath, under whatever zoom and translation the editor has applied.</summary>
    private sealed class Operation : ICustomDrawOperation
    {
        private readonly EquationContent _equation;
        private readonly double _fontSize;
        private readonly SKColor _colour;
        private readonly double _ascent;

        public Operation(Rect bounds, EquationContent equation, double fontSize, SKColor colour, double ascent)
        {
            Bounds = bounds;
            _equation = equation;
            _fontSize = fontSize;
            _colour = colour;
            _ascent = ascent;
        }

        public Rect Bounds { get; }

        public bool HitTest(Point p) => Bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            EquationRenderer.Draw(lease.SkCanvas, _equation, _fontSize, _colour,
                                  (float)Bounds.X, (float)(Bounds.Y + _ascent));
        }

        public void Dispose() { }
    }
}

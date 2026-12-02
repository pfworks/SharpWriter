using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SharpWriter.TextMode;

/// <summary>
/// Paints a <see cref="CellBuffer"/>: the video memory of a text screen, made
/// visible.
///
/// Each character is drawn into its own cell, so every glyph lands on the grid
/// whatever its font says about its width. Box-drawing characters are not
/// drawn as glyphs at all but as lines through the middle of the cell, which is
/// what makes frames join without gaps in any font — the reason a real text
/// screen's character set had them in the first place.
/// </summary>
public sealed class CellCanvas : Control, Avalonia.Rendering.ICustomHitTest
{
    /// <summary>
    /// The whole rectangle, not only the cells drawn. Avalonia hit-tests what a
    /// control painted, so a click on an empty part of the overlay — exactly
    /// where a click meaning "close the menu" lands — would fall through to the
    /// document beneath. Whether it is hit-testable at all is still governed by
    /// IsHitTestVisible.
    /// </summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    private CellBuffer? _buffer;

    public CellBuffer? Buffer
    {
        get => _buffer;
        set
        {
            if (_buffer != null) _buffer.Changed -= InvalidateVisual;
            _buffer = value;
            if (_buffer != null) _buffer.Changed += InvalidateVisual;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    private Size _cellSize = new(9.6, 16);

    /// <summary>One cell, in DIPs — the editor's own, so everything shares a grid.</summary>
    public Size CellSize
    {
        get => _cellSize;
        set
        {
            if (_cellSize == value) return;
            _cellSize = value;
            _glyphs.Clear();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public string FontFamilyName { get; set; } = DocumentEditor.TextModeFont;

    protected override Size MeasureOverride(Size availableSize) =>
        _buffer == null ? default : new Size(_buffer.Columns * _cellSize.Width, _buffer.Rows * _cellSize.Height);

    /// <summary>The cell under a point, or (-1, -1).</summary>
    public (int Column, int Row) CellAt(Point point)
    {
        if (_buffer == null) return (-1, -1);
        var column = (int)Math.Floor(point.X / _cellSize.Width);
        var row = (int)Math.Floor(point.Y / _cellSize.Height);
        return _buffer.InBounds(column, row) ? (column, row) : (-1, -1);
    }

    private readonly Dictionary<(char, string), FormattedText> _glyphs = new();
    private readonly Dictionary<string, IBrush> _brushes = new();

    private IBrush Brush(string hex)
    {
        if (!_brushes.TryGetValue(hex, out var brush))
        {
            brush = new SolidColorBrush(Color.Parse(hex));
            _brushes[hex] = brush;
        }
        return brush;
    }

    private FormattedText Glyph(char ch, string foreground)
    {
        if (!_glyphs.TryGetValue((ch, foreground), out var glyph))
        {
            glyph = new FormattedText(ch.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamilyName), _cellSize.Height * 0.92, Brush(foreground));
            _glyphs[(ch, foreground)] = glyph;
        }
        return glyph;
    }

    public override void Render(DrawingContext context)
    {
        if (_buffer == null) return;

        var w = _cellSize.Width;
        var h = _cellSize.Height;

        // Cell edges land on whole device pixels. A cell is rarely a whole
        // number of pixels wide, and fills that meet at a fraction of one are
        // anti-aliased on both sides of the seam, ruling every box in hairlines.
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        double Snap(double v) => Math.Round(v * scaling) / scaling;

        for (var row = 0; row < _buffer.Rows; row++)
        {
            for (var column = 0; column < _buffer.Columns; column++)
            {
                if (_buffer[column, row] is not { } cell) continue;

                var x0 = Snap(column * w);
                var y0 = Snap(row * h);
                var rect = new Rect(x0, y0, Snap((column + 1) * w) - x0, Snap((row + 1) * h) - y0);
                context.FillRectangle(Brush(cell.Background), rect);

                if (cell.Char is '\0' or ' ') continue;

                if (!DrawBoxCharacter(context, cell.Char, rect, _cellSize, Brush(cell.Foreground)))
                {
                    var glyph = Glyph(cell.Char, cell.Foreground);
                    context.DrawText(glyph, new Point(
                        rect.X + (rect.Width - glyph.WidthIncludingTrailingWhitespace) / 2,
                        rect.Y + (rect.Height - glyph.Height) / 2));
                }
            }
        }
    }

    /// <summary>Single-ruled box characters, as the arms they have: up, down, left, right.</summary>
    private static readonly Dictionary<char, (bool U, bool D, bool L, bool R)> Single = new()
    {
        ['─'] = (false, false, true, true),
        ['│'] = (true, true, false, false),
        ['┌'] = (false, true, false, true),
        ['┐'] = (false, true, true, false),
        ['└'] = (true, false, false, true),
        ['┘'] = (true, false, true, false),
        ['├'] = (true, true, false, true),
        ['┤'] = (true, true, true, false),
        ['┬'] = (false, true, true, true),
        ['┴'] = (true, false, true, true),
        ['┼'] = (true, true, true, true),
    };

    /// <summary>
    /// Draws a box-drawing or block character as geometry; false for anything
    /// else. Line weight and the gap in a double rule come from the nominal cell
    /// size, never the snapped rectangle: snapped cells alternate a pixel wider
    /// and narrower, and a gap worked out per cell made double rules jog at
    /// every cell boundary.
    /// </summary>
    private static bool DrawBoxCharacter(DrawingContext context, char ch, Rect r, Size cell, IBrush brush)
    {
        var cx = Math.Round(r.X + r.Width / 2) + 0.5;
        var cy = Math.Round(r.Y + r.Height / 2) + 0.5;
        var thickness = Math.Max(1, Math.Round(cell.Height / 14));
        var pen = new Pen(brush, thickness);

        if (Single.TryGetValue(ch, out var arms))
        {
            if (arms.U) context.DrawLine(pen, new Point(cx, r.Top), new Point(cx, cy));
            if (arms.D) context.DrawLine(pen, new Point(cx, cy), new Point(cx, r.Bottom));
            if (arms.L) context.DrawLine(pen, new Point(r.Left, cy), new Point(cx, cy));
            if (arms.R) context.DrawLine(pen, new Point(cx, cy), new Point(r.Right, cy));
            return true;
        }

        // Double rules: two lines a gap apart. At a corner the outer line of
        // each arm meets the outer line of the other, and the inner the inner.
        var g = Math.Max(2, Math.Round(cell.Width / 5));
        void H(double y, double from, double to) => context.DrawLine(pen, new Point(from, y), new Point(to, y));
        void V(double x, double from, double to) => context.DrawLine(pen, new Point(x, from), new Point(x, to));

        switch (ch)
        {
            case '═': H(cy - g, r.Left, r.Right); H(cy + g, r.Left, r.Right); return true;
            case '║': V(cx - g, r.Top, r.Bottom); V(cx + g, r.Top, r.Bottom); return true;
            case '╔':
                H(cy - g, cx - g, r.Right); H(cy + g, cx + g, r.Right);
                V(cx - g, cy - g, r.Bottom); V(cx + g, cy + g, r.Bottom); return true;
            case '╗':
                H(cy - g, r.Left, cx + g); H(cy + g, r.Left, cx - g);
                V(cx + g, cy - g, r.Bottom); V(cx - g, cy + g, r.Bottom); return true;
            case '╚':
                H(cy + g, cx - g, r.Right); H(cy - g, cx + g, r.Right);
                V(cx - g, r.Top, cy + g); V(cx + g, r.Top, cy - g); return true;
            case '╝':
                H(cy + g, r.Left, cx + g); H(cy - g, r.Left, cx - g);
                V(cx + g, r.Top, cy + g); V(cx - g, r.Top, cy - g); return true;

            // Blocks and shades fill the cell, wholly or in part.
            case '█': context.FillRectangle(brush, r); return true;
            case '▀': context.FillRectangle(brush, r.WithHeight(r.Height / 2)); return true;
            case '▄': context.FillRectangle(brush, new Rect(r.X, r.Y + r.Height / 2, r.Width, r.Height / 2)); return true;
            case '░': context.FillRectangle(Shade(brush, 0.25), r); return true;
            case '▒': context.FillRectangle(Shade(brush, 0.5), r); return true;
            case '▓': context.FillRectangle(Shade(brush, 0.75), r); return true;
        }

        return false;
    }

    private static IBrush Shade(IBrush brush, double opacity) =>
        brush is ISolidColorBrush solid ? new SolidColorBrush(solid.Color, opacity) : brush;
}

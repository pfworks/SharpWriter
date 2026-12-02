using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace SharpWriter.TextMode;

/// <summary>
/// The look of a cathode-ray tube, laid over whatever is beneath it:
/// scanlines, phosphor glow, the barrel curvature of the glass, and the
/// darkening towards its corners.
///
/// It works on what has already been drawn. Avalonia lends out its Skia
/// canvas; the overlay snapshots the area beneath it and draws it back —
/// warped through a mesh of textured triangles for the curvature, and again
/// blurred and screen-blended for the glow. A mesh rather than a pixel shader
/// because the shader was tried first and found to crash Skia's native code
/// on the CPU renderer this version of Avalonia ships; a mesh warp is plain
/// geometry every Skia backend draws.
///
/// Every step degrades rather than fails: without a surface to snapshot there
/// is no warp or glow but still scanlines and vignette; without Skia at all,
/// scanlines drawn plainly. <see cref="LastPath"/> says which was used, so the
/// harness can check rather than assume.
/// </summary>
public sealed class CrtOverlay : Control
{
    public bool Scanlines { get; set; } = true;
    public bool Glow { get; set; } = true;
    public bool Vignette { get; set; } = true;

    /// <summary>Barrel distortion: 0 for flat glass. A few hundredths is a real tube.</summary>
    public double Curvature { get; set; }

    /// <summary>How dark a scanline is, 0 to 1.</summary>
    public double ScanlineStrength { get; set; } = 0.28;

    /// <summary>How much the blurred image adds back, 0 to 1.</summary>
    public double GlowStrength { get; set; } = 0.35;

    /// <summary>Scanline pitch in device pixels.</summary>
    public int ScanlinePitch { get; set; } = 3;

    /// <summary>What the last frame did: "warp", "glow", "overlay" or "plain". Set on the render thread.</summary>
    public string LastPath { get; private set; } = "";

    /// <summary>The effects need what is beneath redrawn whole each frame: see <see cref="Animate"/>.</summary>
    private bool NeedsSnapshot => Glow || Curvature > 0;

    private bool _animating;

    /// <summary>Applies changed settings: repaints, and starts or stops the frame loop.</summary>
    public void Refresh()
    {
        InvalidateVisual();
        Animate();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Animate();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty) Animate();
    }

    /// <summary>
    /// Asks for a repaint of the whole overlay every frame while a snapshot
    /// effect is on. Avalonia redraws only what changed; drawn over a partial
    /// redraw, the snapshot would hold pixels this overlay already warped and
    /// warp them again. Invalidating the whole overlay each frame makes every
    /// redraw a whole one. That is a real cost, which is why CRT effects can be
    /// switched off.
    /// </summary>
    private void Animate()
    {
        if (_animating || !IsVisible || !NeedsSnapshot) return;
        if (TopLevel.GetTopLevel(this) is not { } top) return;

        _animating = true;
        top.RequestAnimationFrame(_ =>
        {
            _animating = false;
            InvalidateVisual();
            Animate();
        });
    }

    public override void Render(DrawingContext context)
    {
        var settings = new Settings(Scanlines, Glow, Vignette, Curvature, ScanlineStrength, GlowStrength,
                                    Math.Max(2, ScanlinePitch));
        context.Custom(new Operation(new Rect(Bounds.Size), settings, path => LastPath = path));
    }

    private readonly record struct Settings(
        bool Scanlines, bool Glow, bool Vignette, double Curvature,
        double ScanlineStrength, double GlowStrength, int Pitch);

    private sealed class Operation(Rect bounds, Settings s, Action<string> report) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;

        // Never equal: the picture beneath changes whether or not this does.
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature == null)
            {
                Plain(context);
                report("plain");
                return;
            }

            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;

            var device = SKRectI.Round(canvas.TotalMatrix.MapRect(
                new SKRect(0, 0, (float)bounds.Width, (float)bounds.Height)));
            if (device.Width <= 0 || device.Height <= 0) return;

            canvas.Save();
            canvas.ResetMatrix();
            canvas.ClipRect(SKRect.Create(device.Left, device.Top, device.Width, device.Height));

            if (s.Scanlines) DrawScanlines(canvas, device);

            var path = "overlay";
            if ((s.Glow || s.Curvature > 0) && lease.SkSurface is { } surface)
            {
                using var whole = surface.Snapshot();
                using var picture = whole?.Subset(device);
                if (picture != null)
                {
                    using var vertices = s.Curvature > 0 ? Mesh(device, s.Curvature) : null;

                    if (vertices != null)
                    {
                        // The glass curves away at the edges: black where the
                        // picture no longer reaches.
                        using var black = new SKPaint { Color = SKColors.Black };
                        canvas.DrawRect(SKRect.Create(device.Left, device.Top, device.Width, device.Height), black);
                        using var paint = new SKPaint { Shader = picture.ToShader(SKShaderTileMode.Decal, SKShaderTileMode.Decal) };
                        canvas.DrawVertices(vertices, SKBlendMode.Modulate, paint);
                        path = "warp";
                    }

                    if (s.Glow)
                    {
                        // Phosphor bleeds: the picture again, blurred, added on.
                        // Kept tight: a wide bloom washes dark lettering on a
                        // bright bar out, as it did in the first trials.
                        var radius = Math.Max(1f, device.Height / 700f);
                        using var glow = new SKPaint
                        {
                            Shader = picture.ToShader(SKShaderTileMode.Decal, SKShaderTileMode.Decal),
                            ImageFilter = SKImageFilter.CreateBlur(radius, radius),
                            BlendMode = SKBlendMode.Screen,
                            Color = new SKColor(255, 255, 255, (byte)Math.Round(255 * Math.Clamp(s.GlowStrength, 0, 1))),
                        };

                        if (vertices != null)
                        {
                            canvas.DrawVertices(vertices, SKBlendMode.Modulate, glow);
                        }
                        else
                        {
                            canvas.Save();
                            canvas.Translate(device.Left, device.Top);
                            canvas.DrawRect(0, 0, device.Width, device.Height, glow);
                            canvas.Restore();
                            path = "glow";
                        }
                    }
                }
            }

            if (s.Vignette) DrawVignette(canvas, device);

            canvas.Restore();
            report(path);
        }

        private void DrawScanlines(SKCanvas canvas, SKRectI device)
        {
            using var paint = new SKPaint
            {
                Color = new SKColor(0, 0, 0, (byte)Math.Round(255 * Math.Clamp(s.ScanlineStrength, 0, 1))),
                IsAntialias = false,
            };
            for (var y = device.Top + s.Pitch - 1; y < device.Bottom; y += s.Pitch)
                canvas.DrawRect(device.Left, y, device.Width, 1, paint);
        }

        /// <summary>Darker towards the corners, where a tube's beam was weakest.</summary>
        private static void DrawVignette(SKCanvas canvas, SKRectI device)
        {
            var centre = new SKPoint(device.MidX, device.MidY);
            var radius = (float)Math.Sqrt(device.Width * device.Width + device.Height * device.Height) / 2;
            // Transparent *black*: SKColors.Transparent is white with no alpha,
            // and a gradient from it to black passes through translucent greys
            // that lighten the screen — a vignette turned inside out, as the
            // first screenshot of this showed.
            var clear = new SKColor(0, 0, 0, 0);
            using var paint = new SKPaint
            {
                Shader = SKShader.CreateRadialGradient(centre, radius,
                    new[] { clear, clear, new SKColor(0, 0, 0, 120) },
                    new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp),
            };
            canvas.DrawRect(SKRect.Create(device.Left, device.Top, device.Width, device.Height), paint);
        }

        /// <summary>
        /// The barrel warp, as a grid of triangles. Each vertex stays put on
        /// screen and takes its picture from further out the further it is from
        /// the centre, so the picture bulges like the face of a tube. Scaled so
        /// the middle of each edge maps exactly to the edge — nothing is cropped
        /// there — and only the corners fall away.
        /// </summary>
        private static SKVertices Mesh(SKRectI device, double k)
        {
            const int columns = 32, rows = 24;
            var positions = new List<SKPoint>((columns + 1) * (rows + 1));
            var texture = new List<SKPoint>((columns + 1) * (rows + 1));

            for (var row = 0; row <= rows; row++)
            {
                for (var column = 0; column <= columns; column++)
                {
                    var sx = column / (double)columns * 2 - 1;
                    var sy = row / (double)rows * 2 - 1;
                    var stretch = (1 + k * (sx * sx + sy * sy)) / (1 + k);
                    var tx = (sx * stretch + 1) / 2;
                    var ty = (sy * stretch + 1) / 2;

                    positions.Add(new SKPoint(
                        device.Left + (float)((sx + 1) / 2 * device.Width),
                        device.Top + (float)((sy + 1) / 2 * device.Height)));
                    texture.Add(new SKPoint((float)(tx * device.Width), (float)(ty * device.Height)));
                }
            }

            var indices = new List<ushort>(columns * rows * 6);
            for (var row = 0; row < rows; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    var i = (ushort)(row * (columns + 1) + column);
                    var below = (ushort)(i + columns + 1);
                    indices.AddRange(new[] { i, (ushort)(i + 1), below, (ushort)(i + 1), (ushort)(below + 1), below });
                }
            }

            return SKVertices.CreateCopy(SKVertexMode.Triangles, positions.ToArray(), texture.ToArray(), null, indices.ToArray());
        }

        /// <summary>No Skia to borrow: scanlines drawn the ordinary way, and nothing that needs a snapshot.</summary>
        private void Plain(ImmediateDrawingContext context)
        {
            if (!s.Scanlines) return;
            var pen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(
                (byte)Math.Round(255 * Math.Clamp(s.ScanlineStrength, 0, 1)), 0, 0, 0)), 1);
            for (var y = s.Pitch - 0.5; y < bounds.Height; y += s.Pitch)
                context.DrawLine(pen, new Point(0, y), new Point(bounds.Width, y));
        }
    }
}

using SkiaSharp;

namespace manual;

/// <summary>
/// The manual's cover, drawn as the front of a word processor's box from the
/// early 1990s: a dusk gradient, Memphis confetti, a magenta swoosh, the name
/// in chrome lettering with a hard shadow, a starburst for the version, the
/// real window in a bevelled frame, and the features in a black band along
/// the foot. Drawn here, by code, from nothing but the app's own screenshot;
/// a picture the size of the page, which the cover section has no margins for.
/// </summary>
static class Cover
{
    /// <summary>The page, in points: US Letter.</summary>
    public const float Width = 612, Height = 792;

    /// <summary>Pixels to the point: twice, so the print is sharp and the PDF not huge.</summary>
    const float Scale = 2;

    static readonly SKColor Night = SKColor.Parse("#160F4A");
    static readonly SKColor Dusk = SKColor.Parse("#3A1C78");
    static readonly SKColor Sea = SKColor.Parse("#0E7C8C");
    static readonly SKColor Magenta = SKColor.Parse("#FF2E93");
    static readonly SKColor Orange = SKColor.Parse("#FF9A1F");
    static readonly SKColor Yellow = SKColor.Parse("#FFE11A");
    static readonly SKColor Cyan = SKColor.Parse("#2EE6FF");
    static readonly SKColor Lime = SKColor.Parse("#8CFF3A");
    static readonly SKColor Ink = SKColor.Parse("#0A0A12");

    /// <summary>Draws the cover into <paramref name="shots"/> as cover.png, from window-page.png there.</summary>
    public static void Draw(string shots, string version, string date)
    {
        var info = new SKImageInfo((int)(Width * Scale), (int)(Height * Scale));
        using var surface = SKSurface.Create(info);
        var c = surface.Canvas;
        c.Scale(Scale);

        Sky(c);
        Confetti(c);
        Swoosh(c);
        Title(c);
        Window(c, Path.Combine(shots, "window-page.png"));
        Burst(c, version);
        Floppy(c);
        Band(c, version, date);

        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(Path.Combine(shots, "cover.png"));
        png.SaveTo(file);
    }

    static SKTypeface Face(string family, bool bold = true, bool italic = false) =>
        SKTypeface.FromFamilyName(family, bold ? SKFontStyleWeight.Black : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal,
                                  italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright)
        ?? SKTypeface.Default;

    /// <summary>A paint to letter with: its face, size and colour.</summary>
    static SKPaint Lettering(SKTypeface face, float size, SKColor colour) =>
        new() { Typeface = face, TextSize = size, Color = colour, IsAntialias = true, SubpixelText = true };

    // ---- the background ----

    static void Sky(SKCanvas c)
    {
        using var paint = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(Width * 0.3f, Height),
                new[] { Night, Dusk, Sea }, new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp),
        };
        c.DrawRect(0, 0, Width, Height, paint);

        // A perspective grid going away under the window: the floor of every 90s render.
        using var grid = new SKPaint { Color = Cyan.WithAlpha(70), StrokeWidth = 0.8f, IsAntialias = true, Style = SKPaintStyle.Stroke };
        var horizon = 430f;
        var foot = 680f;
        for (var i = -12; i <= 12; i++)
            c.DrawLine(Width / 2 + i * 14, horizon, Width / 2 + i * 120, foot, grid);
        for (var k = 0; k < 9; k++)
        {
            var t = k / 8f;
            var y = horizon + (foot - horizon) * t * t;
            c.DrawLine(0, y, Width, y, grid);
        }
    }

    /// <summary>Memphis confetti: triangles, squiggles, rings, dots and zigzags, the same every build.</summary>
    static void Confetti(SKCanvas c)
    {
        var random = new Random(1992);
        var colours = new[] { Yellow, Magenta, Cyan, Lime, Orange, SKColors.White };
        using var paint = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };

        for (var n = 0; n < 46; n++)
        {
            var x = (float)random.NextDouble() * Width;
            var y = 20 + (float)random.NextDouble() * 400;
            // Clear of the title's middle, so the confetti frames it.
            if (y > 110 && y < 300 && x > 70 && x < 540) continue;

            var colour = colours[random.Next(colours.Length)];
            var size = 6 + (float)random.NextDouble() * 12;
            var turn = (float)random.NextDouble() * 360;
            c.Save();
            c.Translate(x, y);
            c.RotateDegrees(turn);
            paint.Color = colour;
            switch (random.Next(5))
            {
                case 0:   // a solid triangle
                    paint.Style = SKPaintStyle.Fill;
                    using (var path = new SKPath())
                    {
                        path.MoveTo(0, -size); path.LineTo(size * 0.9f, size * 0.6f); path.LineTo(-size * 0.9f, size * 0.6f); path.Close();
                        c.DrawPath(path, paint);
                    }
                    break;
                case 1:   // a squiggle
                    paint.Style = SKPaintStyle.Stroke; paint.StrokeWidth = 2.6f;
                    using (var path = new SKPath())
                    {
                        path.MoveTo(-size * 1.5f, 0);
                        for (var k = 0; k < 4; k++)
                            path.QuadTo(-size * 1.5f + size * (k * 0.75f + 0.375f), k % 2 == 0 ? -size * 0.6f : size * 0.6f,
                                        -size * 1.5f + size * (k + 1) * 0.75f, 0);
                        c.DrawPath(path, paint);
                    }
                    break;
                case 2:   // a ring
                    paint.Style = SKPaintStyle.Stroke; paint.StrokeWidth = 2.4f;
                    c.DrawCircle(0, 0, size * 0.6f, paint);
                    break;
                case 3:   // a dot
                    paint.Style = SKPaintStyle.Fill;
                    c.DrawCircle(0, 0, size * 0.35f, paint);
                    break;
                default:  // a zigzag
                    paint.Style = SKPaintStyle.Stroke; paint.StrokeWidth = 2.2f;
                    using (var path = new SKPath())
                    {
                        path.MoveTo(-size, 0);
                        for (var k = 1; k <= 4; k++) path.LineTo(-size + k * size / 2, k % 2 == 0 ? 0 : -size * 0.5f);
                        c.DrawPath(path, paint);
                    }
                    break;
            }
            c.Restore();
        }
    }

    /// <summary>A broad magenta-to-orange swoosh behind the name, edged in yellow.</summary>
    static void Swoosh(SKCanvas c)
    {
        using var path = new SKPath();
        path.MoveTo(-20, 300);
        path.CubicTo(160, 170, 380, 330, Width + 20, 150);
        path.LineTo(Width + 20, 215);
        path.CubicTo(400, 400, 170, 250, -20, 372);
        path.Close();
        using var fill = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(Width, 0),
                new[] { Magenta, Orange }, null, SKShaderTileMode.Clamp),
        };
        c.DrawPath(path, fill);
        using var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3, Color = Yellow };
        c.DrawPath(path, edge);
    }

    // ---- the name ----

    static void Title(SKCanvas c)
    {
        var face = Face("Arial Black", italic: true);
        using var font = Lettering(face, 112, SKColors.White);
        const string name = "#Writer";
        var width = font.MeasureText(name);
        var x = (Width - width) / 2;
        var y = 236f;

        using var path = font.GetTextPath(name, x, y);

        // The extrusion: the shape stepped down and right, darker as it goes.
        using (var deep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill })
            for (var k = 12; k >= 1; k--)
            {
                deep.Color = SKColor.Parse("#0B0630").WithAlpha((byte)(255 - k * 6));
                c.Save();
                c.Translate(k * 0.9f, k * 0.9f);
                c.DrawPath(path, deep);
                c.Restore();
            }

        // Chrome: sky above the horizon, a hard dark line, light below.
        var bounds = path.Bounds;
        using var chrome = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, bounds.Top), new SKPoint(0, bounds.Bottom),
                new[] { SKColors.White, SKColor.Parse("#9FD3FF"), SKColor.Parse("#2A4FB0"), SKColor.Parse("#152A6E"), SKColor.Parse("#F7C3FF"), SKColors.White },
                new[] { 0f, 0.42f, 0.5f, 0.56f, 0.82f, 1f }, SKShaderTileMode.Clamp),
        };
        c.DrawPath(path, chrome);
        using var outline = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f, Color = Ink, StrokeJoin = SKStrokeJoin.Round };
        c.DrawPath(path, outline);

        // A glint on the W.
        Sparkle(c, x + width * 0.36f, bounds.Top + 10, 13);
        Sparkle(c, x + width * 0.93f, bounds.Top + 40, 8);

        // "THE WORD PROCESSOR", spaced, on a black bar with a cyan edge.
        var bar = new SKRect(108, 262, Width - 108, 292);
        using (var black = new SKPaint { Color = Ink, IsAntialias = true }) c.DrawRoundRect(bar, 3, 3, black);
        using (var rim = new SKPaint { Color = Cyan, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f }) c.DrawRoundRect(bar, 3, 3, rim);
        Spaced(c, "THE WORD PROCESSOR", Face("Arial Black"), 15, bar.MidX, bar.MidY + 5.5f, 4.2f, SKColors.White);

        // And under it, in a script that slants.
        using var gold = Lettering(Face("Georgia", bold: true, italic: true), 22, Yellow);
        using var shade = Lettering(Face("Georgia", bold: true, italic: true), 22, Ink.WithAlpha(200));
        const string tag = "for today's Windows, in the spirit of 1991";
        var tagWidth = gold.MeasureText(tag);

        // On a dark plate of its own, so the swoosh's edge never runs through it.
        var plate = new SKRect((Width - tagWidth) / 2 - 14, 302, (Width + tagWidth) / 2 + 14, 331);
        using (var dark = new SKPaint { Color = Night.WithAlpha(235), IsAntialias = true }) c.DrawRoundRect(plate, 14, 14, dark);
        using (var rim = new SKPaint { Color = Yellow, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f }) c.DrawRoundRect(plate, 14, 14, rim);
        c.DrawText(tag, (Width - tagWidth) / 2 + 1.5f, 322 + 1.5f, shade);
        c.DrawText(tag, (Width - tagWidth) / 2, 322, gold);
    }

    static void Sparkle(SKCanvas c, float x, float y, float r)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var path = new SKPath();
        path.MoveTo(x, y - r);
        path.QuadTo(x, y, x + r, y);
        path.QuadTo(x, y, x, y + r);
        path.QuadTo(x, y, x - r, y);
        path.QuadTo(x, y, x, y - r);
        path.Close();
        c.DrawPath(path, paint);
    }

    /// <summary>Letters spaced out, centred on <paramref name="centre"/>.</summary>
    static void Spaced(SKCanvas c, string text, SKTypeface face, float size, float centre, float baseline, float spacing, SKColor colour)
    {
        using var paint = Lettering(face, size, colour);
        var widths = text.Select(ch => paint.MeasureText(ch.ToString())).ToArray();
        var total = widths.Sum() + spacing * (text.Length - 1);
        var x = centre - total / 2;
        for (var i = 0; i < text.Length; i++)
        {
            c.DrawText(text[i].ToString(), x, baseline, paint);
            x += widths[i] + spacing;
        }
    }

    // ---- the window, in a bevelled frame ----

    static void Window(SKCanvas c, string screenshot)
    {
        using var bitmap = File.Exists(screenshot) ? SKBitmap.Decode(screenshot) : null;
        var width = 400f;
        var height = bitmap == null ? 260f : width * bitmap.Height / bitmap.Width;
        height = Math.Min(height, 262);

        c.Save();
        c.Translate(Width / 2 + 6, 500);
        c.RotateDegrees(-4);
        var frame = new SKRect(-width / 2 - 8, -height / 2 - 8, width / 2 + 8, height / 2 + 8);

        // A hard drop shadow, as the 90s drew them: offset, no blur.
        using (var shadow = new SKPaint { Color = Ink.WithAlpha(170), IsAntialias = true })
            c.DrawRect(SKRect.Create(frame.Left + 12, frame.Top + 12, frame.Width, frame.Height), shadow);

        // Bevel: light on the top and left, dark on the bottom and right, grey between.
        using (var grey = new SKPaint { Color = SKColor.Parse("#C0C0C0"), IsAntialias = true }) c.DrawRect(frame, grey);
        using (var light = new SKPaint { Color = SKColors.White, StrokeWidth = 2.5f, IsAntialias = true })
        {
            c.DrawLine(frame.Left, frame.Top, frame.Right, frame.Top, light);
            c.DrawLine(frame.Left, frame.Top, frame.Left, frame.Bottom, light);
        }
        using (var dark = new SKPaint { Color = SKColor.Parse("#404040"), StrokeWidth = 2.5f, IsAntialias = true })
        {
            c.DrawLine(frame.Left, frame.Bottom, frame.Right, frame.Bottom, dark);
            c.DrawLine(frame.Right, frame.Top, frame.Right, frame.Bottom, dark);
        }

        var screen = new SKRect(-width / 2, -height / 2, width / 2, height / 2);
        if (bitmap != null)
        {
            // The top of the window, as much as fits: its title, menus and page.
            var sourceHeight = bitmap.Width * height / width;
            using var image = SKImage.FromBitmap(bitmap);
            using var smooth = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
            c.DrawImage(image, new SKRect(0, 0, bitmap.Width, Math.Min(bitmap.Height, sourceHeight)), screen, smooth);
        }
        else using (var blank = new SKPaint { Color = SKColors.White }) c.DrawRect(screen, blank);
        using (var edge = new SKPaint { Color = Ink, Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true }) c.DrawRect(screen, edge);
        c.Restore();
    }

    // ---- the starburst ----

    static void Burst(SKCanvas c, string version)
    {
        c.Save();
        c.Translate(500, 392);
        c.RotateDegrees(14);
        using var path = new SKPath();
        const int points = 18;
        for (var k = 0; k < points * 2; k++)
        {
            var r = k % 2 == 0 ? 70f : 52f;
            var a = Math.PI * k / points;
            var p = new SKPoint((float)(Math.Cos(a) * r), (float)(Math.Sin(a) * r));
            if (k == 0) path.MoveTo(p); else path.LineTo(p);
        }
        path.Close();
        using (var shadow = new SKPaint { Color = Ink.WithAlpha(150), IsAntialias = true })
        {
            c.Save(); c.Translate(5, 5); c.DrawPath(path, shadow); c.Restore();
        }
        using (var fill = new SKPaint { Color = Yellow, IsAntialias = true }) c.DrawPath(path, fill);
        using (var rim = new SKPaint { Color = SKColor.Parse("#E0001B"), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3, StrokeJoin = SKStrokeJoin.Miter })
            c.DrawPath(path, rim);

        var red = SKColor.Parse("#E0001B");
        using var big = Lettering(Face("Arial Black"), 24, red);
        using var small = Lettering(Face("Arial Black"), 11, red);
        void Centre(string text, SKPaint font, float y) => c.DrawText(text, -font.MeasureText(text) / 2, y, font);
        Centre("NEW!", big, -6);
        Centre("VERSION", small, 10);
        Centre(version, small, 24);
        c.Restore();
    }

    // ---- a floppy disk, in the corner ----

    static void Floppy(SKCanvas c)
    {
        c.Save();
        c.Translate(78, 392);
        c.RotateDegrees(-12);
        var body = new SKRect(-34, -36, 34, 36);
        using (var shadow = new SKPaint { Color = Ink.WithAlpha(150), IsAntialias = true })
            c.DrawRoundRect(SKRect.Create(body.Left + 5, body.Top + 5, body.Width, body.Height), 3, 3, shadow);
        using (var plastic = new SKPaint { Color = SKColor.Parse("#222233"), IsAntialias = true }) c.DrawRoundRect(body, 3, 3, plastic);
        using (var metal = new SKPaint { Color = SKColor.Parse("#C9CED6"), IsAntialias = true })
        {
            c.DrawRect(new SKRect(-18, -36, 16, -12), metal);
            using var slot = new SKPaint { Color = SKColor.Parse("#222233") };
            c.DrawRect(new SKRect(2, -32, 10, -16), slot);
        }
        using (var label = new SKPaint { Color = SKColors.White, IsAntialias = true }) c.DrawRect(new SKRect(-26, -4, 26, 32), label);
        using (var line = new SKPaint { Color = SKColor.Parse("#4D7CFF"), StrokeWidth = 0.8f })
            for (var y = 14f; y < 32; y += 5) c.DrawLine(-24, y, 24, y, line);
        using var ink = Lettering(Face("Arial Black"), 12, Ink);
        c.DrawText("#W", -ink.MeasureText("#W") / 2, 9, ink);
        using var tiny = Lettering(Face("Arial", bold: false), 5.5f, SKColor.Parse("#333344"));
        c.DrawText("DISK 1 OF 1", -tiny.MeasureText("DISK 1 OF 1") / 2, 27, tiny);
        c.Restore();
    }

    // ---- the band along the foot ----

    static void Band(SKCanvas c, string version, string date)
    {
        var top = 668f;
        using (var black = new SKPaint { Color = Ink }) c.DrawRect(0, top, Width, Height - top, black);
        // Three stripes above it, the box's trim.
        var stripes = new[] { Magenta, Yellow, Cyan };
        for (var k = 0; k < 3; k++)
            using (var paint = new SKPaint { Color = stripes[k] })
                c.DrawRect(0, top - 12 + k * 4, Width, 3, paint);

        using var manual = Lettering(Face("Arial Black"), 30, SKColors.White);
        c.DrawText("USER MANUAL", 36, top + 56, manual);

        using var pale = Lettering(Face("Arial", bold: false), 10.5f, SKColor.Parse("#B8C2D6"));
        c.DrawText($"Version {version}  ·  {date}", 38, top + 76, pale);

        // The features, two columns of yellow ticks, as the back of the box listed them.
        var features = new[]
        {
            "Styles, tables and pictures", "Equations and footnotes", "Word, RTF, LaTeX, Markdown",
            "Mail merge and templates", "Version history", "80 × 25 text screen",
        };
        using var item = Lettering(Face("Arial", bold: true), 9f, SKColors.White);
        using var tick = new SKPaint { IsAntialias = true, Color = Yellow, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f, StrokeCap = SKStrokeCap.Round };
        for (var i = 0; i < features.Length; i++)
        {
            var x = 284 + (i / 3) * 170f;
            var y = top + 42 + (i % 3) * 18f;
            using (var path = new SKPath())
            {
                path.MoveTo(x, y - 3); path.LineTo(x + 3, y); path.LineTo(x + 9, y - 8);
                c.DrawPath(path, tick);
            }
            c.DrawText(features[i], x + 14, y, item);
        }
    }
}

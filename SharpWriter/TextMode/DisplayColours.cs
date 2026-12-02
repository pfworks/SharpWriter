using System;
using System.Collections.Generic;
using System.Globalization;

namespace SharpWriter.TextMode;

/// <summary>What colours a theme's screen can show.</summary>
public enum DisplayColours
{
    /// <summary>Any colour: a modern display.</summary>
    Full,

    /// <summary>The sixteen CGA colours: DOS Blue.</summary>
    Cga,

    /// <summary>One phosphor at varying brightness: the amber and green monitors.</summary>
    Monochrome,

    /// <summary>
    /// Any colour, on a dark page: Modern Dark. Lightness is turned over so
    /// what read dark on white reads light on the dark page, keeping its hue.
    /// </summary>
    Dark,

    /// <summary>
    /// A machine with a few fixed colours — the black and white of a classic
    /// Mac, NeXT's four greys, the Atari ST's and Amiga's four. Each colour is
    /// shown as the nearest the screen has, never vanishing into the page.
    /// </summary>
    Limited,
}

/// <summary>
/// A document colour as a given screen would show it.
///
/// Display only: the document keeps the colour it was given, and every export
/// and printout uses that. What changes is what the retro themes can claim to
/// show — a DOS Blue screen has sixteen colours, and an amber monitor cannot
/// show red at all, only brighter or dimmer amber — and what Modern Dark's dark
/// page needs, where navy text would vanish. UI-free, so tested.
/// </summary>
public static class DisplayColourMap
{
    /// <summary>
    /// The dimmest a coloured run gets on a phosphor screen, as a share of full
    /// brightness. Darker document colours come out dimmer, but never so dim
    /// they cannot be read against the screen.
    /// </summary>
    public const double MonochromeFloor = 0.45;

    public static string Foreground(string hex, DisplayColours mode, string phosphor) => mode switch
    {
        DisplayColours.Cga => TextModePalette.Cga[TextModePalette.Nearest(hex)],
        DisplayColours.Monochrome => Scale(phosphor, MonochromeFloor + (1 - MonochromeFloor) * Luminance(hex)),
        DisplayColours.Dark => InvertLightness(hex),
        _ => hex,
    };

    /// <summary>
    /// A highlight: the nearest of the sixteen on a CGA screen; on a phosphor
    /// screen a faint wash of the phosphor itself, since a highlight there can
    /// only be "lit", not a colour. On a dark page a highlight keeps its own
    /// colour, as a highlighter pen would; the text over it is darkened instead
    /// (<see cref="OnLightHighlight"/>).
    /// </summary>
    public static string Highlight(string hex, DisplayColours mode, string phosphor) => mode switch
    {
        DisplayColours.Cga => TextModePalette.Cga[TextModePalette.Nearest(hex)],
        DisplayColours.Monochrome => "#4D" + phosphor.TrimStart('#')[^6..],
        _ => hex,
    };

    /// <summary>
    /// Whether text over this highlight, on a dark page, should keep the
    /// colour it has on paper: the highlight stays light, so text lightened
    /// for the dark page would not read on it.
    /// </summary>
    public static bool OnLightHighlight(string? highlight, DisplayColours mode) =>
        mode == DisplayColours.Dark && !string.IsNullOrEmpty(highlight) && Luminance(highlight) > 0.4;

    /// <summary>
    /// Table shading, a table border or the line between columns. On a dark
    /// page their lightness turns over like text, so a light grey heading row
    /// becomes a dark grey one under light text, and black borders show.
    /// Other screens show them as the document has them.
    /// </summary>
    public static string PageInk(string hex, DisplayColours mode) =>
        mode == DisplayColours.Dark ? InvertLightness(hex) : hex;

    /// <summary>
    /// The nearest of a screen's few colours to a colour, by the "redmean"
    /// weighting of RGB distance, which follows the eye better than plain
    /// distance. <paramref name="avoid"/>, when given, is never the answer:
    /// text must not come out the colour of the page or highlight behind it,
    /// so it takes the next nearest instead.
    /// </summary>
    public static string NearestOf(string hex, IReadOnlyList<string> screen, string? avoid = null)
    {
        var (r, g, b) = Rgb(hex);
        var skip = avoid == null ? -1 : IndexOfColour(screen, avoid);
        var best = screen.Count > 0 ? screen[0] : hex;
        var bestDistance = double.MaxValue;

        for (var i = 0; i < screen.Count; i++)
        {
            if (i == skip && screen.Count > 1) continue;
            var (r2, g2, b2) = Rgb(screen[i]);
            var mean = (r + r2) / 2.0;
            var dr = r - r2; var dg = g - g2; var db = b - b2;
            var distance = (2 + mean / 256) * dr * dr + 4 * dg * dg + (2 + (255 - mean) / 256) * db * db;
            if (distance < bestDistance) { bestDistance = distance; best = screen[i]; }
        }
        return best;
    }

    private static int IndexOfColour(IReadOnlyList<string> screen, string hex)
    {
        var target = Rgb(hex);
        for (var i = 0; i < screen.Count; i++)
            if (Rgb(screen[i]) == target) return i;
        return -1;
    }

    /// <summary>The same hue and saturation at the opposite lightness: black to white, navy to sky blue.</summary>
    public static string InvertLightness(string hex)
    {
        var (r, g, b) = Rgb(hex);
        var (h, s, l) = ToHsl(r / 255.0, g / 255.0, b / 255.0);
        var (r2, g2, b2) = FromHsl(h, s, 1 - l);
        int C(double c) => (int)Math.Round(Math.Clamp(c, 0, 1) * 255);
        return $"#{C(r2):X2}{C(g2):X2}{C(b2):X2}";
    }

    private static (double H, double S, double L) ToHsl(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max == min) return (0, 0, l);

        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        return (h / 6, s, l);
    }

    private static (double R, double G, double B) FromHsl(double h, double s, double l)
    {
        if (s == 0) return (l, l, l);
        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        return (Hue(p, q, h + 1 / 3.0), Hue(p, q, h), Hue(p, q, h - 1 / 3.0));

        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1 / 6.0) return p + (q - p) * 6 * t;
            if (t < 1 / 2.0) return q;
            if (t < 2 / 3.0) return p + (q - p) * (2 / 3.0 - t) * 6;
            return p;
        }
    }

    /// <summary>Perceived brightness, 0 to 1, by the Rec. 709 weights.</summary>
    public static double Luminance(string hex)
    {
        var (r, g, b) = Rgb(hex);
        return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255;
    }

    private static string Scale(string hex, double factor)
    {
        var (r, g, b) = Rgb(hex);
        int S(int c) => (int)Math.Round(Math.Clamp(c * factor, 0, 255));
        return $"#{S(r):X2}{S(g):X2}{S(b):X2}";
    }

    private static (int R, int G, int B) Rgb(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length == 8) h = h[2..];
        if (h.Length != 6) return (0, 0, 0);
        return (int.Parse(h[..2], NumberStyles.HexNumber),
                int.Parse(h[2..4], NumberStyles.HexNumber),
                int.Parse(h[4..], NumberStyles.HexNumber));
    }
}

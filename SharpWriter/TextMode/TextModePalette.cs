using System;
using System.Collections.Generic;
using System.Globalization;

namespace SharpWriter.TextMode;

/// <summary>
/// The colours text mode may use, and how a character's formatting becomes a
/// display attribute.
///
/// A text-mode screen could not show a font, a size or an italic glyph; it had
/// sixteen colours (or, on a monochrome monitor, two intensities, underline and
/// reverse video), and a word processor signalled emphasis with those. Bold was
/// the bright version of the colour — the CGA intensity bit — and italic a
/// colour of its own. This maps SharpWriter's formatting the same way.
/// UI-free, so the mapping is unit tested.
/// </summary>
public sealed class TextModePalette
{
    /// <summary>The sixteen CGA colours, in hardware order: 0-7 normal, 8-15 bright.</summary>
    public static readonly IReadOnlyList<string> Cga = new[]
    {
        "#000000", "#0000AA", "#00AA00", "#00AAAA", "#AA0000", "#AA00AA", "#AA5500", "#AAAAAA",
        "#555555", "#5555FF", "#55FF55", "#55FFFF", "#FF5555", "#FF55FF", "#FFFF55", "#FFFFFF",
    };

    /// <summary>
    /// True for a monochrome monitor: any colour the document asks for is shown
    /// as plain or bright text, and italic as underline — the only emphasis an
    /// MDA screen had besides intensity and reverse.
    /// </summary>
    public bool Monochrome { get; init; }

    public string Background { get; init; } = Cga[0];
    public string Normal { get; init; } = Cga[7];
    public string Bright { get; init; } = Cga[15];
    public string Italic { get; init; } = Cga[11];

    public string SelectionBackground { get; init; } = Cga[7];
    public string SelectionForeground { get; init; } = Cga[0];

    /// <summary>Table rules and the page-break marker row.</summary>
    public string Rule { get; init; } = Cga[8];

    public string Cursor { get; init; } = Cga[7];

    // The rest of the screen: menu bar, status line, dialogs (Phase 5.2b/c).
    public string BarBackground { get; init; } = Cga[7];
    public string BarForeground { get; init; } = Cga[0];
    public string BarHotkey { get; init; } = Cga[4];
    public string DialogBackground { get; init; } = Cga[7];
    public string DialogForeground { get; init; } = Cga[0];

    /// <summary>
    /// Access keys in a dialog. Not the bar's colour: a monochrome bar is bright
    /// and its dialogs dark, so one colour cannot stand out on both.
    /// </summary>
    public string DialogHotkey { get; init; } = Cga[4];
    public string Shadow { get; init; } = Cga[8];

    /// <summary>The CGA greys, darkest first: black, dark grey, light grey, white.</summary>
    private static readonly int[] Greys = { 0, 8, 7, 15 };

    /// <summary>
    /// The nearest of the sixteen to any colour.
    ///
    /// Hue first, not distance in RGB: by plain distance a dark green such as
    /// #205020 is nearer dark grey than CGA green, and the colour a user chose
    /// would come out as no colour at all. So a colour with real saturation is
    /// matched among the twelve chromatic entries by hue, then brightness and
    /// saturation; only a near-grey falls to the grey ramp, by brightness.
    /// </summary>
    public static int Nearest(string hex)
    {
        var (h, s, v) = Hsv(hex);

        if (s < 0.35 || v < 0.15)
        {
            // Black, dark grey, light grey, white sit at value 0, ⅓, ⅔ and 1.
            var step = (int)Math.Round(v * 3);
            return Greys[Math.Clamp(step, 0, 3)];
        }

        var best = 1;
        var bestScore = double.MaxValue;
        for (var i = 1; i < Cga.Count; i++)
        {
            if (i is 7 or 8 or 15) continue;   // the greys

            var (ch, cs, cv) = Hsv(Cga[i]);
            var hue = Math.Abs(h - ch);
            hue = Math.Min(hue, 360 - hue);

            var score = hue / 30 + Math.Abs(v - cv) * 2 + Math.Abs(s - cs);
            if (score < bestScore) { bestScore = score; best = i; }
        }

        return best;
    }

    private static (double H, double S, double V) Hsv(string hex)
    {
        var (ri, gi, bi) = Rgb(hex);
        double r = ri / 255.0, g = gi / 255.0, b = bi / 255.0;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        double h = 0;
        if (delta > 0)
        {
            if (max == r) h = 60 * (((g - b) / delta) % 6);
            else if (max == g) h = 60 * ((b - r) / delta + 2);
            else h = 60 * ((r - g) / delta + 4);
        }
        if (h < 0) h += 360;

        return (h, max == 0 ? 0 : delta / max, max);
    }

    private static (int R, int G, int B) Rgb(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length == 8) h = h[2..];   // drop alpha
        if (h.Length != 6) return (0, 0, 0);
        return (int.Parse(h[..2], NumberStyles.HexNumber),
                int.Parse(h[2..4], NumberStyles.HexNumber),
                int.Parse(h[4..], NumberStyles.HexNumber));
    }

    /// <summary>
    /// The attribute a run is displayed with: foreground, background (null for
    /// the screen's own), and whether it is underlined.
    /// </summary>
    public (string Foreground, string? Background, bool Underline) AttributeFor(
        string? foreground, string? highlight, bool bold, bool italic, bool underline)
    {
        if (Monochrome)
        {
            // Two intensities and reverse video are all there is.
            var fg = bold ? Bright : Normal;
            return string.IsNullOrEmpty(highlight)
                ? (fg, null, underline || italic)
                : (Background, fg, underline || italic);
        }

        string colour;
        if (!string.IsNullOrEmpty(foreground))
        {
            // The document's own colour, held to the sixteen; bold sets the
            // intensity bit, as the hardware did.
            var index = Nearest(foreground);
            if (bold) index |= 8;
            colour = Cga[index];
        }
        else
        {
            colour = bold ? Bright : italic ? Italic : Normal;
        }

        var background = string.IsNullOrEmpty(highlight) ? null : Cga[Nearest(highlight) & 7];
        return (colour, background, underline);
    }
}

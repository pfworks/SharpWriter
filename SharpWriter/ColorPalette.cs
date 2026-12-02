using System;
using System.Globalization;

namespace SharpWriter;

/// <summary>
/// The swatches offered by the colour pickers, and the hex handling they need.
///
/// Kept UI-free and separate from the flyout that shows it: the model stores
/// colours as hex strings, so normalising what a user types — "fff", "FFF",
/// "#ffffff" — is model-facing work that is worth testing on its own.
/// </summary>
public static class ColorPalette
{
    /// <summary>Swatches per row, so the grid and the palette agree.</summary>
    public const int Columns = 10;

    /// <summary>
    /// Four rows: greyscale, saturated, light tint, dark shade. The same set
    /// serves text colour and highlight — a highlighter wants pale colours and
    /// a pen wants dark ones, but which is which is the user's business.
    /// </summary>
    public static readonly string[] Standard =
    {
        "#000000", "#434343", "#666666", "#999999", "#B7B7B7",
        "#CCCCCC", "#D9D9D9", "#EFEFEF", "#F3F3F3", "#FFFFFF",

        "#980000", "#FF0000", "#FF9900", "#FFFF00", "#00FF00",
        "#00FFFF", "#4A86E8", "#0000FF", "#9900FF", "#FF00FF",

        "#E6B8AF", "#F4CCCC", "#FCE5CD", "#FFF2CC", "#D9EAD3",
        "#D0E0E3", "#C9DAF8", "#CFE2F3", "#D9D2E9", "#EAD1DC",

        "#85200C", "#CC0000", "#E69138", "#F1C232", "#6AA84F",
        "#45818E", "#3C78D8", "#3D85C6", "#674EA7", "#A64D79",
    };

    /// <summary>
    /// Turns anything plausible into "#RRGGBB", or returns null if it isn't a
    /// colour. Null also means "automatic" / "no highlight" throughout the UI,
    /// which is why every caller can treat a rejected entry as a no-op.
    /// </summary>
    public static string? Normalize(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;

        var text = hex.Trim();
        if (text.StartsWith('#')) text = text[1..];

        // #RGB is a shorthand people type; expand each nibble.
        if (text.Length == 3)
        {
            text = string.Concat(text[0], text[0], text[1], text[1], text[2], text[2]);
        }

        if (text.Length != 6) return null;

        foreach (var c in text)
        {
            if (!Uri.IsHexDigit(c)) return null;
        }

        return "#" + text.ToUpperInvariant();
    }

    public static bool IsValid(string? hex) => Normalize(hex) != null;

    /// <summary>
    /// Whether a swatch needs a light tick drawn on it rather than a dark one.
    /// Uses perceived luminance, so yellow counts as light and navy as dark.
    /// </summary>
    public static bool IsDark(string hex)
    {
        if (!TryParse(hex, out var r, out var g, out var b)) return false;

        var luminance = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
        return luminance < 0.55;
    }

    public static bool TryParse(string? hex, out int r, out int g, out int b)
    {
        r = g = b = 0;

        var normalized = Normalize(hex);
        if (normalized == null) return false;

        r = int.Parse(normalized.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        g = int.Parse(normalized.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        b = int.Parse(normalized.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return true;
    }
}

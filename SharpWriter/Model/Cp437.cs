using System;
using System.Globalization;

namespace SharpWriter.Model;

/// <summary>
/// The 256 characters of the IBM PC's code page 437, as the text screen's
/// symbol box shows them: the glyphs a DOS screen drew, the low 32 as the
/// faces, suits and arrows it showed rather than as controls.
/// </summary>
public static class Cp437
{
    private const string Low = "☺☻♥♦♣♠•◘○◙♂♀♪♫☼►◄↕‼¶§▬↨↑↓→←∟↔▲▼";   // 01 to 1F
    private const string High =                                          // 80 to FE
        "ÇüéâäàåçêëèïîìÄÅ" +
        "ÉæÆôöòûùÿÖÜ¢£¥₧ƒ" +
        "áíóúñÑªº¿⌐¬½¼¡«»" +
        "░▒▓│┤╡╢╖╕╣║╗╝╜╛┐" +
        "└┴┬├─┼╞╟╚╔╩╦╠═╬╧" +
        "╨╤╥╙╘╒╓╫╪┘┌█▄▌▐▀" +
        "αßΓπΣσµτΦΘΩδ∞φε∩" +
        "≡±≥≤⌠⌡÷≈°∙·√ⁿ²■";

    /// <summary>The character at a byte; byte 0 is none (0), byte FF the no-break space it was.</summary>
    public static char At(int code) => code switch
    {
        0 => '\0',
        < 0x20 => Low[code - 1],
        0x7F => '⌂',
        < 0x80 => (char)code,
        0xFF => (char)0xA0,
        _ => High[code - 0x80],
    };
}

/// <summary>
/// Word's Alt+X: hex digits typed before the caret become their character,
/// and a character becomes its code. Pure, so it is tested without a window.
/// </summary>
public static class AltX
{
    /// <summary>
    /// The replacement Alt+X makes, or null when there is nothing to convert.
    /// With a selection: the selection, when it is a code or one character.
    /// Without: up to six hex digits before the caret (an optional U+ before
    /// them is taken too) when they make a character that can be typed;
    /// otherwise the character before the caret becomes U+XXXX.
    /// </summary>
    public static (int Start, int Length, string Replacement)? Convert(string text, int start, int length)
    {
        if (length > 0)
        {
            var selected = text.Substring(start, length);
            if (FromCode(selected) is { } fromSelection) return (start, length, fromSelection);
            return UnicodeCatalog.SingleCodePoint(selected) is { } single ? (start, length, ToCode(single)) : null;
        }

        // The longest run of hex digits (up to six) ending at the caret that makes a character.
        var digits = 0;
        while (digits < 6 && start - digits > 0 && Uri.IsHexDigit(text[start - digits - 1])) digits++;
        for (var n = digits; n > 0; n--)
        {
            var from = start - n;
            if (FromCode(text.Substring(from, n)) is not { } character) continue;
            var withPrefix = from >= 2 && (text[from - 2] is 'U' or 'u') && text[from - 1] == '+';
            return withPrefix ? (from - 2, n + 2, character) : (from, n, character);
        }

        // No code: the character before the caret, a surrogate pair whole.
        if (start == 0 || text[start - 1] == '\n') return null;
        var pair = start >= 2 && char.IsSurrogatePair(text[start - 2], text[start - 1]);
        var at = pair ? start - 2 : start - 1;
        var code = pair ? char.ConvertToUtf32(text[at], text[at + 1]) : text[at];
        return (at, pair ? 2 : 1, ToCode(code));
    }

    /// <summary>"U+2192", at least four digits.</summary>
    public static string ToCode(int codePoint) => "U+" + codePoint.ToString("X4", CultureInfo.InvariantCulture);

    /// <summary>The character a code ("2192", "U+2192") stands for, when one that can be typed; else null.</summary>
    public static string? FromCode(string code)
    {
        var hex = code.StartsWith("U+", StringComparison.OrdinalIgnoreCase) ? code[2..] : code;
        if (hex.Length is 0 or > 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)) return null;
        if (value < 0x20 || value is >= 0x7F and < 0xA0 || value is >= 0xD800 and <= 0xDFFF || value > 0x10FFFF) return null;
        return char.ConvertFromUtf32(value);
    }
}

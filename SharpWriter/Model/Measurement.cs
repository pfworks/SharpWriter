using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SharpWriter.Model;

/// <summary>
/// A length as a person types it, for the dialogs that take one: inches
/// unless it says otherwise ("1.5", "1.5in", "1.5\"", "3.8 cm", "38mm",
/// "108 pt"), in this culture's numbers or with a point. Points out, as the
/// model keeps every length.
/// </summary>
public static class Measurement
{
    private static readonly Regex Shape = new(@"^\s*(?<n>[-+]?\d*(?:[.,]\d+)?)\s*(?<u>in(?:ch(?:es)?)?|""|cm|mm|pt|points?)?\s*$",
                                              RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A length where a bare number is points, as spacing is given: "6", "6pt", "0.1in".</summary>
    public static double? ParsePoints(string? text) => Parse(text, inches: false);

    /// <summary>The length in points, or null when it is not one. A bare number is inches, unless <paramref name="inches"/> is false.</summary>
    public static double? Parse(string? text, bool inches = true)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = Shape.Match(text);
        if (!match.Success || match.Groups["n"].Value.Trim('+', '-').Length == 0) return null;

        var number = match.Groups["n"].Value;
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) &&
            !double.TryParse(number.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return null;

        return match.Groups["u"].Value.ToLowerInvariant() switch
        {
            "cm" => value * 72 / 2.54,
            "mm" => value * 72 / 25.4,
            "pt" or "point" or "points" => value,
            "" when !inches => value,
            _ => value * 72,
        };
    }

    /// <summary>Points as inches, the way the dialogs show a length: "1.25\"".</summary>
    public static string Inches(double points) =>
        (points / 72).ToString("0.##", CultureInfo.CurrentCulture) + "\"";
}

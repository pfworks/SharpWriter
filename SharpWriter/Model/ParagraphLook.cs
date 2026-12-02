using System;

namespace SharpWriter.Model;

/// <summary>
/// The Paragraph dialog's change to the paragraphs a selection touches: each
/// setting the user changed from what the dialog showed (the first
/// paragraph's) is set on all of them; every other stays each one's own. So
/// paragraphs of different spacing, given a new indent, keep their spacing.
/// </summary>
public static class ParagraphLook
{
    public static ParagraphFormat Apply(ParagraphFormat paragraph, ParagraphFormat shown, ParagraphFormat chosen)
    {
        static bool Moved(double a, double b) => Math.Abs(a - b) >= 0.01;
        return paragraph with
        {
            Alignment = chosen.Alignment != shown.Alignment ? chosen.Alignment : paragraph.Alignment,
            IndentLeft = Moved(chosen.IndentLeft, shown.IndentLeft) ? chosen.IndentLeft : paragraph.IndentLeft,
            IndentRight = Moved(chosen.IndentRight, shown.IndentRight) ? chosen.IndentRight : paragraph.IndentRight,
            FirstLineIndent = Moved(chosen.FirstLineIndent, shown.FirstLineIndent) ? chosen.FirstLineIndent : paragraph.FirstLineIndent,
            SpaceBefore = Moved(chosen.SpaceBefore, shown.SpaceBefore) ? chosen.SpaceBefore : paragraph.SpaceBefore,
            SpaceAfter = Moved(chosen.SpaceAfter, shown.SpaceAfter) ? chosen.SpaceAfter : paragraph.SpaceAfter,

            // Line spacing is one setting, its rule and its amount together.
            LineSpacing = LineMoved(chosen, shown) ? chosen.LineSpacing : paragraph.LineSpacing,
            LineRule = LineMoved(chosen, shown) ? chosen.LineRule : paragraph.LineRule,
            LinePoints = LineMoved(chosen, shown) ? chosen.LinePoints : paragraph.LinePoints,

            WidowControl = chosen.WidowControl != shown.WidowControl ? chosen.WidowControl : paragraph.WidowControl,
            KeepWithNext = chosen.KeepWithNext != shown.KeepWithNext ? chosen.KeepWithNext : paragraph.KeepWithNext,
            KeepTogether = chosen.KeepTogether != shown.KeepTogether ? chosen.KeepTogether : paragraph.KeepTogether,
            SuppressLineNumbers = chosen.SuppressLineNumbers != shown.SuppressLineNumbers ? chosen.SuppressLineNumbers : paragraph.SuppressLineNumbers,
            NoHyphenation = chosen.NoHyphenation != shown.NoHyphenation ? chosen.NoHyphenation : paragraph.NoHyphenation,
            BreakBefore = chosen.BreakBefore != shown.BreakBefore ? chosen.BreakBefore : paragraph.BreakBefore,
            Tabs = chosen.Tabs != shown.Tabs ? chosen.Tabs : paragraph.Tabs,
        };
    }

    private static bool LineMoved(ParagraphFormat chosen, ParagraphFormat shown) =>
        chosen.LineRule != shown.LineRule || Math.Abs(chosen.LineSpacing - shown.LineSpacing) >= 0.001 || Math.Abs(chosen.LinePoints - shown.LinePoints) >= 0.01;

    /// <summary>Line spacing as Word's dialog names it: its choice, and the amount shown beside it.</summary>
    public static (string Choice, string Amount) DescribeLine(ParagraphFormat f) => f.LineRule switch
    {
        LineSpacingRule.AtLeast => ("At least", Points(f.LinePoints)),
        LineSpacingRule.Exactly => ("Exactly", Points(f.LinePoints)),
        _ when Math.Abs(f.LineSpacing - 1) < 0.001 => ("Single", ""),
        _ when Math.Abs(f.LineSpacing - 1.5) < 0.001 => ("1.5 lines", ""),
        _ when Math.Abs(f.LineSpacing - 2) < 0.001 => ("Double", ""),
        _ => ("Multiple", f.LineSpacing.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture)),
    };

    /// <summary>The line choices, in the dialog's order.</summary>
    public static readonly string[] LineChoices = { "Single", "1.5 lines", "Double", "At least", "Exactly", "Multiple" };

    /// <summary>A format with a line choice and its amount (points for at least and exactly, a multiple for multiple), as the dialog sets them.</summary>
    public static ParagraphFormat WithLine(ParagraphFormat f, string choice, string amount)
    {
        var points = Measurement.ParsePoints(amount);
        var multiple = double.TryParse(amount, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var m) ? m : 1;
        return choice switch
        {
            "1.5 lines" => f with { LineRule = LineSpacingRule.Multiple, LineSpacing = 1.5, LinePoints = 0 },
            "Double" => f with { LineRule = LineSpacingRule.Multiple, LineSpacing = 2, LinePoints = 0 },
            "At least" => f with { LineRule = LineSpacingRule.AtLeast, LineSpacing = 1, LinePoints = Math.Clamp(points ?? 12, 1, 1584) },
            "Exactly" => f with { LineRule = LineSpacingRule.Exactly, LineSpacing = 1, LinePoints = Math.Clamp(points ?? 12, 1, 1584) },
            "Multiple" => f with { LineRule = LineSpacingRule.Multiple, LineSpacing = Math.Clamp(multiple, 0.5, 4), LinePoints = 0 },
            _ => f with { LineRule = LineSpacingRule.Multiple, LineSpacing = 1, LinePoints = 0 },
        };
    }

    public static string Points(double points) => points.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + " pt";
}

using System;

namespace SharpWriter.Model;

/// <summary>When line numbers start again (Phase 54), as Word's: each page, each section, or never.</summary>
public enum LineNumberRestart
{
    EachPage,
    EachSection,
    Continuous,
}

/// <summary>
/// Line numbers down the left of a section's text, as Word's Line Numbers:
/// the first number, how far from the text, which ones are shown (every
/// <see cref="CountBy"/>th), and when they start again. Word numbers the body's
/// lines, blank ones too, but not a table's, nor a paragraph that suppresses
/// them, nor headers, footers or notes; nor are they shown in draft view.
/// </summary>
public sealed record LineNumbering
{
    /// <summary>Word's Auto distance from the text: a quarter of an inch.</summary>
    public const double AutoDistance = 18;

    /// <summary>The first line's number.</summary>
    public int Start { get; init; } = 1;

    /// <summary>Only every so many lines' numbers are shown; they are all counted.</summary>
    public int CountBy { get; init; } = 1;

    /// <summary>From the text to the number's right-hand edge, in points; 0 for Auto.</summary>
    public double Distance { get; init; }

    public LineNumberRestart Restart { get; init; }

    /// <summary>The distance in force: its own, or Auto's.</summary>
    public double EffectiveDistance => Distance > 0 ? Distance : AutoDistance;

    /// <summary>Kept to what Word allows: numbers from 1 to 32767, counting by 1 to 100, 0 to 22 inches out.</summary>
    public LineNumbering Sanitized() => this with
    {
        Start = Math.Clamp(Start, 1, 32767),
        CountBy = Math.Clamp(CountBy, 1, 100),
        Distance = Math.Clamp(Distance, 0, 1584),
    };

    /// <summary>
    /// The numbers the lines take, in order: <paramref name="lines"/> give each
    /// counted line's page and section, in the order they come; each line's
    /// number, or null for one not shown (between the counts).
    /// </summary>
    public static int?[] Number(System.Collections.Generic.IReadOnlyList<(int Page, int Section, LineNumbering Numbering)> lines)
    {
        var shown = new int?[lines.Count];
        var number = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var (page, section, numbering) = lines[i];
            var restart = i == 0
                || (numbering.Restart == LineNumberRestart.EachPage && page != lines[i - 1].Page)
                || (numbering.Restart != LineNumberRestart.Continuous && section != lines[i - 1].Section);
            number = restart ? numbering.Start : number + 1;
            shown[i] = number % Math.Max(1, numbering.CountBy) == 0 ? number : null;
        }
        return shown;
    }
}

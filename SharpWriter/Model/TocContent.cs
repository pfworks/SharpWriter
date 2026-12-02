namespace SharpWriter.Model;

/// <summary>
/// A table of contents, as one object in the text: what it is called and how
/// deep it goes. Its entries are never stored — they are the document's
/// headings, read afresh at every layout — so it is always live, and being a
/// single character it never moves the text after it as headings come and go.
/// </summary>
public sealed record TocContent
{
    /// <summary>The heading drawn above the entries.</summary>
    public string Title { get; init; } = "Contents";

    /// <summary>Headings down to this outline level are listed (1–9).</summary>
    public int Levels { get; init; } = 3;

    /// <summary>
    /// A table of figures instead (Insert ▸ Table of Figures): the captions of
    /// this label, in order, each with its page; null for the headings.
    /// </summary>
    public string? Caption { get; init; }

    /// <summary>A Word TOC field's caption label: its \c "Figure" switch, or null.</summary>
    public static string? CaptionOfField(string instruction)
    {
        var match = System.Text.RegularExpressions.Regex.Match(instruction, @"\\c\s*""([^""]+)""");
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    /// How deep a Word TOC field goes: its \o "1-N" switch, clamped to 1–3;
    /// 3 when it has none (built from \t styles or the like).
    /// </summary>
    public static int LevelsOfField(string instruction)
    {
        var match = System.Text.RegularExpressions.Regex.Match(instruction, @"\\o\s*""?\s*\d+\s*-\s*(\d+)");
        return match.Success && int.TryParse(match.Groups[1].Value, out var deepest) ? System.Math.Clamp(deepest, 1, 3) : 3;
    }
}

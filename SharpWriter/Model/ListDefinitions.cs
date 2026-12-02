using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SharpWriter.Model;

/// <summary>How a list level writes its number, or that it is a bullet.</summary>
public enum ListNumberStyle
{
    Decimal,        // 1, 2, 3
    DecimalZero,    // 01, 02, 03
    LowerLetter,    // a, b, c
    UpperLetter,    // A, B, C
    LowerRoman,     // i, ii, iii
    UpperRoman,     // I, II, III
    Bullet,         // the pattern is the bullet itself
    None,           // the pattern alone, no number
}

/// <summary>Where a level's number stands against its position: Word's lvlJc.</summary>
public enum ListNumberAlign
{
    Left,
    Center,
    Right,
}

/// <summary>
/// One level of a list definition, as Word's w:lvl: how its number is
/// written, the pattern it stands in ("%1.%2." shows level 1's number, a
/// dot, level 2's and a dot), where it starts counting, and where the
/// number and the text stand, in points from the paragraph's left indent.
/// </summary>
public sealed record ListLevelFormat
{
    public ListNumberStyle Style { get; init; } = ListNumberStyle.Decimal;

    /// <summary>What the marker shows: %1 to %9 are the levels' numbers; for a bullet, the bullet.</summary>
    public string Pattern { get; init; } = "%1.";

    /// <summary>The marker's font, for a bullet symbol from a symbol font; null for the text's own.</summary>
    public string? Font { get; init; }

    /// <summary>The number the level starts at.</summary>
    public int Start { get; init; } = 1;

    /// <summary>Where the number stands, in points from the paragraph's left indent: its left edge, centre or right edge, by <see cref="Align"/>.</summary>
    public double NumberAt { get; init; }

    public ListNumberAlign Align { get; init; } = ListNumberAlign.Left;

    /// <summary>Where the text starts, in points from the paragraph's left indent.</summary>
    public double TextAt { get; init; } = 18;

    /// <summary>Word's legal numbering: the higher levels' numbers in this level's marker written as 1, 2, 3 whatever their own style.</summary>
    public bool Legal { get; init; }

    /// <summary>The paragraph style this level numbers (numbered headings: "Heading 1"), or null.</summary>
    public string? LinkedStyle { get; init; }

    public bool IsBullet => Style == ListNumberStyle.Bullet;
}

/// <summary>
/// A multilevel list definition, as Word's abstract numbering: nine levels.
/// Paragraphs name it by <see cref="Id"/> (ParagraphFormat.ListId). A named
/// one (<see cref="Name"/>) is a list style, offered by name.
/// </summary>
public sealed record ListDefinition
{
    public string Id { get; init; } = "";

    /// <summary>Its name as a list style, or null for a list that is just a list.</summary>
    public string? Name { get; init; }

    public IReadOnlyList<ListLevelFormat> Levels { get; init; } = Array.Empty<ListLevelFormat>();

    /// <summary>A level, the last one standing in for any deeper.</summary>
    public ListLevelFormat Level(int level) =>
        Levels.Count == 0 ? new ListLevelFormat() : Levels[Math.Clamp(level, 0, Levels.Count - 1)];

    public bool Equivalent(ListDefinition other) => Levels.SequenceEqual(other.Levels);

    public bool IsBulleted => Level(0).IsBullet;
}

/// <summary>A list item's marker as worked out for the editor and the exporters.</summary>
public sealed record ListMarker(string Text, string? Font, double? NumberAt, ListNumberAlign Align)
{
    public static readonly ListMarker None = new("", null, null, ListNumberAlign.Right);

    /// <summary>A marker as lists without a definition draw it: right-aligned just before the text.</summary>
    public static ListMarker Plain(string text) => new(text, null, null, ListNumberAlign.Right);
}

/// <summary>The built-in definitions: today's look as the default, and Word's gallery.</summary>
public static class ListLibrary
{
    public const int Levels = 9;

    /// <summary>The number a level shows, in its style: 3 as "3", "03", "c", "C", "iii" or "III".</summary>
    public static string Format(int value, ListNumberStyle style) => style switch
    {
        ListNumberStyle.DecimalZero => value is >= 0 and < 10 ? "0" + value : value.ToString(),
        ListNumberStyle.LowerLetter => ListNumbering.ToAlpha(value),
        ListNumberStyle.UpperLetter => ListNumbering.ToAlpha(value).ToUpperInvariant(),
        ListNumberStyle.LowerRoman => ListNumbering.ToRoman(value),
        ListNumberStyle.UpperRoman => ListNumbering.ToRoman(value).ToUpperInvariant(),
        ListNumberStyle.Bullet or ListNumberStyle.None => "",
        _ => value.ToString(),
    };

    private static IReadOnlyList<ListLevelFormat> Build(Func<int, ListLevelFormat> level) => Enumerable.Range(0, Levels).Select(level).ToList();

    /// <summary>
    /// The numbers every list without a definition of its own has always
    /// shown: 1. a. i. repeating, each level 24 points in, the number
    /// right-aligned 6 points before the text.
    /// </summary>
    public static readonly ListDefinition DefaultNumbers = new()
    {
        Id = "sw-numbers",
        Levels = Build(l => new ListLevelFormat
        {
            Style = (l % 3) switch { 0 => ListNumberStyle.Decimal, 1 => ListNumberStyle.LowerLetter, _ => ListNumberStyle.LowerRoman },
            Pattern = $"%{l + 1}.",
            TextAt = (l + 1) * ParagraphFormat.ListIndentPerLevel,
            NumberAt = (l + 1) * ParagraphFormat.ListIndentPerLevel - ParagraphFormat.ListMarkerGap,
            Align = ListNumberAlign.Right,
        }),
    };

    /// <summary>The bullets every list without a definition has always shown: • ◦ ▪ repeating.</summary>
    public static readonly ListDefinition DefaultBullets = new()
    {
        Id = "sw-bullets",
        Levels = Build(l => new ListLevelFormat
        {
            Style = ListNumberStyle.Bullet,
            Pattern = new[] { "•", "◦", "▪" }[l % 3],
            TextAt = (l + 1) * ParagraphFormat.ListIndentPerLevel,
            NumberAt = (l + 1) * ParagraphFormat.ListIndentPerLevel - ParagraphFormat.ListMarkerGap,
            Align = ListNumberAlign.Right,
        }),
    };

    /// <summary>Word's 1. a. i. ("1) a) i)" style indents): a quarter inch a level, the number at the left.</summary>
    public static readonly ListDefinition Outline = new()
    {
        Id = "word-1ai",
        // Roman numerals, being wide, stand right-aligned just before the text, as Word sets them.
        Levels = Build(l => (l % 3) == 2
            ? new ListLevelFormat { Style = ListNumberStyle.LowerRoman, Pattern = $"%{l + 1}.", NumberAt = (l + 1) * 18 - 4, Align = ListNumberAlign.Right, TextAt = (l + 1) * 18 }
            : new ListLevelFormat
            {
                Style = (l % 3) == 0 ? ListNumberStyle.Decimal : ListNumberStyle.LowerLetter,
                Pattern = $"%{l + 1}.",
                NumberAt = l * 18,
                TextAt = (l + 1) * 18,
            }),
    };

    /// <summary>Word's 1. 1.1. 1.1.1.: each level all the numbers above it, a little further in each time.</summary>
    public static readonly ListDefinition Legal = new()
    {
        Id = "word-1.1.1",
        // Word's own: each number a quarter inch further in, the hanging indent growing with the number.
        Levels = Build(l => new ListLevelFormat
        {
            Style = ListNumberStyle.Decimal,
            Pattern = string.Concat(Enumerable.Range(1, l + 1).Select(n => $"%{n}.")),
            NumberAt = l * 18,
            TextAt = l * 18 + new[] { 18, 21.6, 25.2, 32.4, 39.6, 46.8, 54, 61.2, 72 }[l],
        }),
    };

    /// <summary>Word's Article I. / Section 1.01 / (a) / (i) / 1. / a. / i. / ...</summary>
    public static readonly ListDefinition Articles = new()
    {
        Id = "word-article",
        Levels = new[]
        {
            new ListLevelFormat { Style = ListNumberStyle.UpperRoman, Pattern = "Article %1.", NumberAt = 0, TextAt = 72 },
            new ListLevelFormat { Style = ListNumberStyle.DecimalZero, Pattern = "Section %1.%2", Legal = true, NumberAt = 0, TextAt = 72 },
            new ListLevelFormat { Style = ListNumberStyle.LowerLetter, Pattern = "(%3)", NumberAt = 36, TextAt = 72 },
            new ListLevelFormat { Style = ListNumberStyle.LowerRoman, Pattern = "(%4)", NumberAt = 72, Align = ListNumberAlign.Right, TextAt = 86.4 },
            new ListLevelFormat { Style = ListNumberStyle.Decimal, Pattern = "%5)", NumberAt = 72, TextAt = 90 },
            new ListLevelFormat { Style = ListNumberStyle.LowerLetter, Pattern = "%6)", NumberAt = 86.4, TextAt = 104.4 },
            new ListLevelFormat { Style = ListNumberStyle.LowerRoman, Pattern = "%7)", NumberAt = 100.8, Align = ListNumberAlign.Right, TextAt = 118.8 },
            new ListLevelFormat { Style = ListNumberStyle.LowerLetter, Pattern = "%8.", NumberAt = 115.2, TextAt = 133.2 },
            new ListLevelFormat { Style = ListNumberStyle.LowerRoman, Pattern = "%9.", NumberAt = 129.6, Align = ListNumberAlign.Right, TextAt = 147.6 },
        },
    };

    /// <summary>Word's bullets: • o ▪ in their fonts' places, a quarter inch a level.</summary>
    public static readonly ListDefinition WordBullets = new()
    {
        Id = "word-bullets",
        Levels = Build(l => new ListLevelFormat
        {
            Style = ListNumberStyle.Bullet,
            Pattern = new[] { "•", "o", "▪" }[l % 3],
            Font = (l % 3) == 1 ? "Courier New" : null,
            NumberAt = l * 36 + 18,
            TextAt = l * 36 + 36,
        }),
    };

    /// <summary>Arrows and squares: ➢ ▪ •, for a bullet list that stands out.</summary>
    public static readonly ListDefinition ArrowBullets = new()
    {
        Id = "word-arrows",
        Levels = Build(l => new ListLevelFormat
        {
            Style = ListNumberStyle.Bullet,
            Pattern = new[] { "➢", "▪", "•" }[l % 3],
            NumberAt = l * 18,
            TextAt = (l + 1) * 18,
        }),
    };

    /// <summary>The style a level of a heading scheme numbers: Heading 1 to 9.</summary>
    private static string HeadingOf(int level) => $"Heading {level + 1}";

    /// <summary>Word's "1 Heading 1": 1, 1.1, 1.1.1 on the headings, the number at the margin, the text a little further in each level.</summary>
    public static readonly ListDefinition NumberedHeadings = new()
    {
        Id = "word-headings",
        Levels = Build(l => new ListLevelFormat
        {
            Style = ListNumberStyle.Decimal,
            Pattern = string.Join(".", Enumerable.Range(1, l + 1).Select(n => $"%{n}")),
            NumberAt = 0,
            TextAt = 21.6 + 7.2 * l,
            LinkedStyle = HeadingOf(l),
        }),
    };

    /// <summary>Word's "Chapter 1 Heading 1": Chapter 1 on the first level, 1.1 and on below it.</summary>
    public static readonly ListDefinition ChapterHeadings = NumberedHeadings with
    {
        Id = "word-chapters",
        Levels = NumberedHeadings.Levels.Select((l, i) => i == 0 ? l with { Pattern = "Chapter %1", TextAt = 72 } : l).ToList(),
    };

    /// <summary>Word's "I. Heading 1": I. A. 1. a) (1) (a) (i) (a) (i) on the headings.</summary>
    public static readonly ListDefinition OutlineHeadings = new()
    {
        Id = "word-outline-headings",
        Levels = new (ListNumberStyle Style, string Pattern)[]
        {
            (ListNumberStyle.UpperRoman, "%1."), (ListNumberStyle.UpperLetter, "%2."), (ListNumberStyle.Decimal, "%3."),
            (ListNumberStyle.LowerLetter, "%4)"), (ListNumberStyle.Decimal, "(%5)"), (ListNumberStyle.LowerLetter, "(%6)"),
            (ListNumberStyle.LowerRoman, "(%7)"), (ListNumberStyle.LowerLetter, "(%8)"), (ListNumberStyle.LowerRoman, "(%9)"),
        }.Select((x, l) => new ListLevelFormat { Style = x.Style, Pattern = x.Pattern, NumberAt = 0, TextAt = 36, LinkedStyle = HeadingOf(l) }).ToList(),
    };

    /// <summary>The gallery's None: no list, taking numbering away from the list at the caret.</summary>
    public static readonly ListDefinition None = new() { Id = "none" };

    /// <summary>The gallery Format ▸ Multilevel List offers, by the name it shows.</summary>
    public static readonly IReadOnlyList<(string Name, ListDefinition Definition)> Gallery = new[]
    {
        ("None", None),
        ("1. a. i. (#Writer)", DefaultNumbers),
        ("1. a. i.", Outline),
        ("1. 1.1. 1.1.1.", Legal),
        ("Article I. Section 1.01 (a)", Articles),
        ("• ◦ ▪ (#Writer)", DefaultBullets),
        ("• o ▪", WordBullets),
        ("➢ ▪ •", ArrowBullets),
        ("1 Heading 1, 1.1 Heading 2", NumberedHeadings),
        ("Chapter 1 Heading 1", ChapterHeadings),
        ("I. Heading 1, A. Heading 2", OutlineHeadings),
    };

    /// <summary>The id a named list style's own definition has: its name after this. Its lists are copies, "liststyle:Name~1" and on.</summary>
    public const string StylePrefix = "liststyle:";

    /// <summary>Whether a definition is a list style itself (not one of its lists).</summary>
    public static bool IsListStyle(ListDefinition definition) => definition.Id.StartsWith(StylePrefix, StringComparison.Ordinal) && !definition.Id.Contains('~');

    /// <summary>Whether a scheme numbers headings: some level linked to a style.</summary>
    public static bool NumbersHeadings(ListDefinition definition) => definition.Levels.Any(l => l.LinkedStyle != null);

    /// <summary>A built-in definition by its id, or null.</summary>
    public static ListDefinition? BuiltIn(string? id) => Gallery.Select(g => g.Definition).FirstOrDefault(d => d.Id == id);
}

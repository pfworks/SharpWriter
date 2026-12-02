using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SharpWriter.Model;

/// <summary>
/// Works out the marker each list paragraph shows.
///
/// Numbers are never stored on the paragraphs — they are derived by walking the
/// document — so inserting, deleting or re-ordering items cannot leave stale
/// numbering behind.
/// </summary>
public static class ListNumbering
{
    private static readonly string[] Bullets = { "•", "◦", "▪" };

    /// <summary>
    /// A marker per paragraph, empty for paragraphs that are not list items.
    /// </summary>
    public static IReadOnlyList<string> ComputeMarkers(IReadOnlyList<Paragraph> paragraphs, StyleSheet? sheet = null) =>
        Compute(paragraphs, sheet).Select(m => m.Text).ToList();

    /// <summary>
    /// Each paragraph's marker, with its font and where it stands. Items of a
    /// list definition (ParagraphFormat.ListId) count as Word counts them:
    /// per definition, on across other paragraphs, from a level's start, a
    /// deeper level starting again under each item above it, an item with
    /// ListStartAt taking that number; and show their level's pattern, each
    /// %n the number of level n. Items with no definition count as #Writer
    /// always has (<see cref="PlainMarkers"/>).
    /// </summary>
    public static IReadOnlyList<ListMarker> Compute(IReadOnlyList<Paragraph> paragraphs, StyleSheet? sheet = null)
    {
        ListDefinition? DefinitionOf(ParagraphFormat f) => f.IsList && f.ListId != null ? sheet?.List(f.ListId) ?? ListLibrary.BuiltIn(f.ListId) : null;

        var plain = PlainMarkers(paragraphs, i => DefinitionOf(paragraphs[i].Format) == null);
        var markers = plain.Select(ListMarker.Plain).ToArray();
        var counts = new Dictionary<string, int[]>(StringComparer.Ordinal);
        for (var i = 0; i < paragraphs.Count; i++)
        {
            var format = paragraphs[i].Format;
            if (DefinitionOf(format) is not { } definition) continue;
            var level = Math.Clamp(format.ListLevel, 0, ListLibrary.Levels - 1);
            if (!counts.TryGetValue(definition.Id, out var count))
                counts[definition.Id] = count = Enumerable.Range(0, ListLibrary.Levels).Select(l => definition.Level(l).Start - 1).ToArray();

            count[level] = format.ListStartAt is { } at ? at : count[level] + 1;
            for (var deeper = level + 1; deeper < ListLibrary.Levels; deeper++) count[deeper] = definition.Level(deeper).Start - 1;

            var own = definition.Level(level);
            markers[i] = new ListMarker(MarkerText(definition, level, count), own.Font, own.NumberAt, own.Align);
        }
        return markers;
    }

    /// <summary>A level's pattern with its numbers in: "%1.%2." at 3 and 2 is "3.2."; a bullet, the bullet.</summary>
    public static string MarkerText(ListDefinition definition, int level, IReadOnlyList<int> count)
    {
        var own = definition.Level(level);
        if (own.IsBullet) return own.Pattern;
        var sb = new StringBuilder();
        var pattern = own.Pattern;
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '%' && i + 1 < pattern.Length && pattern[i + 1] is >= '1' and <= '9')
            {
                var of = pattern[i + 1] - '1';
                i++;
                if (of > level) continue;   // a deeper level's number means nothing here, as in Word
                var style = own.Legal && of < level ? ListNumberStyle.Decimal : definition.Level(of).Style;
                sb.Append(ListLibrary.Format(Math.Max(0, count[of]), style));
            }
            else sb.Append(pattern[i]);
        }
        return sb.ToString();
    }

    /// <summary>
    /// A paragraph format made an item of a definition at a level: its kind
    /// (bullet or number) and where its text starts, from the level.
    /// </summary>
    public static ParagraphFormat Stamp(ParagraphFormat format, ListDefinition definition, int level)
    {
        level = Math.Clamp(level, 0, ListLibrary.Levels - 1);
        var own = definition.Level(level);
        return format with
        {
            List = own.IsBullet ? ListKind.Bullet : ListKind.Number,
            ListId = definition.Id,
            ListLevel = level,
            ListTextAt = own.TextAt,
        };
    }

    /// <summary>A paragraph format no longer an item of any list.</summary>
    public static ParagraphFormat Unlisted(ParagraphFormat format) =>
        format with { List = ListKind.None, ListLevel = 0, ListId = null, ListStartAt = null, ListTextAt = null, ListFromStyle = false };

    /// <summary>
    /// The markers of items with no definition, as #Writer has always counted
    /// them: a list ends at the first paragraph that is not an item (or is an
    /// item of a definition), and a list in a table cell is the cell's own.
    /// </summary>
    private static string[] PlainMarkers(IReadOnlyList<Paragraph> paragraphs, Func<int, bool> plain)
    {
        var markers = new string[paragraphs.Count];

        // counters[level] is the number reached at that depth; kinds[level]
        // remembers what sort of list it was, so bullet/number switches restart.
        var counters = new List<int>();
        var kinds = new List<ListKind>();
        string? place = null;

        for (var i = 0; i < paragraphs.Count; i++)
        {
            var format = paragraphs[i].Format;

            // A list in a table cell is the cell's own: one in the next cell, or
            // after the table, starts again, as separate lists do in Word.
            var here = PlaceOf(format);
            if (here != place)
            {
                counters.Clear();
                kinds.Clear();
                place = here;
            }

            if (!format.IsList || !plain(i))
            {
                // Ordinary text between items ends the list.
                counters.Clear();
                kinds.Clear();
                markers[i] = "";
                continue;
            }

            var level = Math.Max(0, format.ListLevel);

            while (counters.Count <= level) { counters.Add(0); kinds.Add(ListKind.None); }

            // Coming back out to a shallower level abandons the deeper counts.
            if (counters.Count > level + 1)
            {
                counters.RemoveRange(level + 1, counters.Count - level - 1);
                kinds.RemoveRange(level + 1, kinds.Count - level - 1);
            }

            if (kinds[level] != format.List)
            {
                counters[level] = 0;
                kinds[level] = format.List;
            }

            if (format.List == ListKind.Number)
            {
                counters[level]++;
                markers[i] = NumberMarker(counters[level], level);
            }
            else
            {
                markers[i] = Bullets[level % Bullets.Length];
            }
        }

        return markers;
    }

    /// <summary>The cell a paragraph is in, innermost table included, as a key; the body's is empty.</summary>
    public static string PlaceOf(ParagraphFormat format)
    {
        if (!format.InTable) return "";
        var sb = new StringBuilder();
        foreach (var level in format.TableLevels()) sb.Append(level.Table.Id).Append(':').Append(level.Cell.Row).Append(',').Append(level.Cell.Column).Append('/');
        return sb.ToString();
    }

    /// <summary>The marker for a single paragraph, given the whole document.</summary>
    public static string MarkerFor(IReadOnlyList<Paragraph> paragraphs, int index)
    {
        if (index < 0 || index >= paragraphs.Count) return "";
        return ComputeMarkers(paragraphs)[index];
    }

    /// <summary>Numbering alternates 1. / a. / i. as levels nest, then repeats.</summary>
    public static string NumberMarker(int value, int level) => (level % 3) switch
    {
        0 => $"{value}.",
        1 => $"{ToAlpha(value)}.",
        _ => $"{ToRoman(value)}.",
    };

    /// <summary>1 -> a, 26 -> z, 27 -> aa.</summary>
    public static string ToAlpha(int value)
    {
        if (value <= 0) return "a";

        var sb = new StringBuilder();
        while (value > 0)
        {
            value--;                                  // make it 0-based for the modulo
            sb.Insert(0, (char)('a' + value % 26));
            value /= 26;
        }
        return sb.ToString();
    }

    private static readonly (int Value, string Numeral)[] Romans =
    {
        (1000, "m"), (900, "cm"), (500, "d"), (400, "cd"),
        (100, "c"), (90, "xc"), (50, "l"), (40, "xl"),
        (10, "x"), (9, "ix"), (5, "v"), (4, "iv"), (1, "i"),
    };

    public static string ToRoman(int value)
    {
        if (value <= 0) return "i";

        var sb = new StringBuilder();
        foreach (var (amount, numeral) in Romans)
        {
            while (value >= amount)
            {
                sb.Append(numeral);
                value -= amount;
            }
        }
        return sb.ToString();
    }
}

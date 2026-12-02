using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// Formatting for Find and Replace (Phase 62.2), as Word's Format button sets
/// it: each property null for "any" (Find) or "leave as it is" (Replace),
/// else what the text must have, or is to be given. The style is a paragraph's.
/// </summary>
public sealed record FindFormat
{
    public bool? Bold { get; init; }
    public bool? Italic { get; init; }
    public bool? Underline { get; init; }
    public bool? Strikethrough { get; init; }
    public bool? SmallCaps { get; init; }
    public bool? AllCaps { get; init; }
    public bool? Hidden { get; init; }
    public VerticalPosition? Position { get; init; }
    public string? FontFamily { get; init; }
    public double? FontSize { get; init; }
    public string? Foreground { get; init; }

    /// <summary>Word's Highlight: true for any highlight, false for none.</summary>
    public bool? Highlighted { get; init; }

    /// <summary>A highlight's colour, for Replace; null for Word's yellow.</summary>
    public string? HighlightColour { get; init; }

    public string? StyleName { get; init; }

    public bool IsEmpty => this == new FindFormat();

    /// <summary>Whether text in this lettering, in a paragraph of this style, has everything the format asks.</summary>
    public bool Matches(CharacterFormat f, string paragraphStyle)
    {
        if (Bold is { } b && f.Bold != b) return false;
        if (Italic is { } i && f.Italic != i) return false;
        if (Underline is { } u && f.Underline != u) return false;
        if (Strikethrough is { } s && f.Strikethrough != s) return false;
        if (SmallCaps is { } sc && f.SmallCaps != sc) return false;
        if (AllCaps is { } ac && f.AllCaps != ac) return false;
        if (Hidden is { } h && f.Hidden != h) return false;
        if (Position is { } p && f.Position != p) return false;
        if (FontFamily is { } family && !string.Equals(f.FontFamily, family, StringComparison.OrdinalIgnoreCase)) return false;
        if (FontSize is { } size && Math.Abs(f.FontSize - size) > 0.01) return false;
        if (Foreground is { } colour && !string.Equals(f.Foreground ?? "", colour, StringComparison.OrdinalIgnoreCase)) return false;
        if (Highlighted is { } lit && string.IsNullOrEmpty(f.Highlight) == lit) return false;
        if (StyleName is { } style && !string.Equals(paragraphStyle, style, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>Lettering given what the format says, the rest as it was.</summary>
    public CharacterFormat Apply(CharacterFormat f) => f with
    {
        Bold = Bold ?? f.Bold,
        Italic = Italic ?? f.Italic,
        Underline = Underline ?? f.Underline,
        Strikethrough = Strikethrough ?? f.Strikethrough,
        SmallCaps = SmallCaps ?? f.SmallCaps,
        AllCaps = AllCaps ?? f.AllCaps,
        Hidden = Hidden ?? f.Hidden,
        Position = Position ?? f.Position,
        FontFamily = FontFamily ?? f.FontFamily,
        FontSize = FontSize ?? f.FontSize,
        Foreground = Foreground ?? f.Foreground,
        Highlight = Highlighted switch { true => HighlightColour ?? "#FFFF00", false => null, _ => f.Highlight },
    };

    /// <summary>What it is, as Word writes under the box: "Format: Font: Bold, Not Italic, 12 pt, Style: Heading 1".</summary>
    public string Describe()
    {
        var parts = new List<string>();
        void Say(bool? on, string name) { if (on is { } v) parts.Add(v ? name : "Not " + name); }
        if (FontFamily != null) parts.Add(FontFamily);
        if (FontSize is { } size) parts.Add(size.ToString("0.#", CultureInfo.CurrentCulture) + " pt");
        Say(Bold, "Bold");
        Say(Italic, "Italic");
        Say(Underline, "Underline");
        Say(Strikethrough, "Strikethrough");
        Say(SmallCaps, "Small caps");
        Say(AllCaps, "All caps");
        Say(Hidden, "Hidden");
        if (Position is { } p) parts.Add(p == VerticalPosition.Superscript ? "Superscript" : p == VerticalPosition.Subscript ? "Subscript" : "Not Superscript/ Subscript");
        if (Foreground != null) parts.Add("Font color: " + Foreground);
        var font = parts.Count > 0 ? "Font: " + string.Join(", ", parts) : null;
        var rest = new List<string>();
        if (font != null) rest.Add(font);
        if (Highlighted is { } lit) rest.Add(lit ? "Highlight" : "Not Highlight");
        if (StyleName != null) rest.Add("Style: " + StyleName);
        return rest.Count == 0 ? "" : "Format: " + string.Join(", ", rest);
    }
}

/// <summary>Where the document's text has a format (Phase 62.2), for Find's formatting.</summary>
public static class FormatSearch
{
    /// <summary>
    /// The stretches of text with everything the format asks, as offsets into
    /// <see cref="TextDocument.GetText"/>: each run of runs that has it within
    /// a paragraph, in order. An empty paragraph's mark is not text to find.
    /// </summary>
    public static List<(int Start, int Length)> Spans(TextDocument document, FindFormat format)
    {
        var spans = new List<(int, int)>();
        var offset = 0;
        foreach (var paragraph in document.Paragraphs)
        {
            var style = paragraph.Format.StyleName;
            int? open = null;
            var at = offset;
            foreach (var run in paragraph.Runs)
            {
                if (run.Length > 0 && format.Matches(run.Format, style)) open ??= at;
                else if (run.Length > 0 && open is { } start) { spans.Add((start, at - start)); open = null; }
                at += run.Length;
            }
            if (open is { } last && at > last) spans.Add((last, at - last));
            offset += paragraph.Length + 1;
        }
        return spans;
    }
}

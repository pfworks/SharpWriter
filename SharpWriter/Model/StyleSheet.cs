using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// A named paragraph style: the character and paragraph formatting it stamps,
/// plus an outline level so headings can later drive a navigation pane and a
/// table of contents.
/// </summary>
public sealed record ParagraphStyle
{
    public string Name { get; init; } = StyleSheet.NormalStyle;

    public CharacterFormat Character { get; init; } = CharacterFormat.Default;
    public ParagraphFormat Paragraph { get; init; } = ParagraphFormat.Default;

    /// <summary>0 for body text, 1-3 for headings. Drives outline and TOC.</summary>
    public int OutlineLevel { get; init; }

    /// <summary>
    /// The style a new paragraph takes when Enter is pressed at the end of one
    /// of these — so a heading is followed by body text, not another heading.
    /// </summary>
    public string? NextStyle { get; init; }

    public bool IsHeading => OutlineLevel > 0;
}

/// <summary>
/// The document's named styles.
///
/// Applying a style stamps its formatting onto a paragraph. Editing a style
/// re-stamps every paragraph using it, and does so by <em>delta</em>: a run
/// whose value differs from the old style kept direct formatting and keeps it,
/// while a run that matched the old style follows the new one. That is what
/// stops "make Heading 1 bigger" from also throwing away the one italic word
/// inside a heading.
/// </summary>
public sealed class StyleSheet
{
    public const string NormalStyle = "Normal";

    private readonly Dictionary<string, ParagraphStyle> _styles;

    private readonly IReadOnlyList<ListDefinition> _lists;

    public StyleSheet(IEnumerable<ParagraphStyle> styles, IEnumerable<ListDefinition>? lists = null)
    {
        _styles = styles.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
        if (!_styles.ContainsKey(NormalStyle))
            _styles[NormalStyle] = new ParagraphStyle();
        _lists = lists?.GroupBy(l => l.Id).Select(g => g.Last()).ToList() ?? new List<ListDefinition>();
    }

    /// <summary>
    /// The document's list definitions (Phase 46): those its paragraphs name
    /// by ListId, beside the built-in ones (<see cref="ListLibrary"/>), which
    /// need not be here. Kept with the styles so undo, versions and files carry them.
    /// </summary>
    public IReadOnlyList<ListDefinition> Lists => _lists;

    /// <summary>A list definition by its id: the document's own, else a built-in one; null for none.</summary>
    public ListDefinition? List(string? id) =>
        id == null ? null : _lists.FirstOrDefault(l => l.Id == id) ?? ListLibrary.BuiltIn(id);

    /// <summary>The sheet with a list definition added, or put in place of the one with its id.</summary>
    public StyleSheet WithList(ListDefinition list) =>
        new(_styles.Values, _lists.Where(l => l.Id != list.Id).Append(list));

    public StyleSheet WithoutList(string id) => new(_styles.Values, _lists.Where(l => l.Id != id));

    public IReadOnlyCollection<ParagraphStyle> Styles => _styles.Values;

    /// <summary>Style names in a stable, presentable order: Normal, headings, then the rest.</summary>
    public IReadOnlyList<string> Names =>
        _styles.Values
            .OrderBy(s => s.Name == NormalStyle ? 0 : s.IsHeading ? 1 : 2)
            .ThenBy(s => s.OutlineLevel)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Select(s => s.Name)
            .ToList();

    /// <summary>Unknown names resolve to Normal rather than throwing.</summary>
    public ParagraphStyle Get(string? name) =>
        name != null && _styles.TryGetValue(name, out var style) ? style : _styles[NormalStyle];

    public bool Contains(string name) => _styles.ContainsKey(name);

    public StyleSheet With(ParagraphStyle style)
    {
        var updated = _styles.Values.Where(s => !string.Equals(s.Name, style.Name, StringComparison.OrdinalIgnoreCase));
        return new StyleSheet(updated.Append(style), _lists);
    }

    /// <summary>The sheet without a style (Normal is always kept).</summary>
    public StyleSheet Without(string name) =>
        new(_styles.Values.Where(s => !string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)), _lists);

    /// <summary>The styles #Writer has of its own: they cannot be deleted or renamed, only changed.</summary>
    public static bool IsBuiltIn(string name) =>
        name is NormalStyle or "Title" or "Quote" or Captions.CaptionStyle ||
        name.StartsWith("Heading ", StringComparison.Ordinal) && int.TryParse(name.AsSpan(8), out var level) && level is >= 1 and <= 9;

    /// <summary>
    /// Why a name cannot be a style's, or null when it can: not empty, not
    /// another style's (<paramref name="current"/> is the style's own name
    /// when it is being renamed), and a built-in style keeps its name.
    /// </summary>
    public string? NameProblem(string name, string? current = null)
    {
        name = name.Trim();
        if (name.Length == 0) return "A style needs a name.";
        if (name.Length > 60) return "That name is too long.";
        if (current != null && !string.Equals(name, current, StringComparison.OrdinalIgnoreCase) && IsBuiltIn(current))
            return $"\"{current}\" is one of #Writer's own styles: it can be changed, but keeps its name.";
        if (Contains(name) && !string.Equals(name, current, StringComparison.OrdinalIgnoreCase))
            return $"There is already a style called \"{Get(name).Name}\".";
        return null;
    }

    // ========================================
    // CHANGING THE STYLES
    // ========================================

    /// <summary>
    /// A style redefined, and perhaps renamed (<paramref name="oldName"/> its
    /// name before): the sheet, and the paragraphs with every one that used it
    /// re-stamped by delta, lettering and paragraph formatting alike, and
    /// renamed with it. Styles that were followed by it are followed by its
    /// new name. Paragraphs are returned unchanged where nothing changed.
    /// </summary>
    public static (StyleSheet Sheet, List<Paragraph> Paragraphs) Redefine(
        StyleSheet sheet, IReadOnlyList<Paragraph> paragraphs, string oldName, ParagraphStyle updated)
    {
        var previous = sheet.Get(oldName);
        var renamed = !string.Equals(oldName, updated.Name, StringComparison.OrdinalIgnoreCase);
        var next = renamed ? sheet.Without(oldName) : sheet;
        if (renamed)
            foreach (var s in next.Styles.Where(s => string.Equals(s.NextStyle, oldName, StringComparison.OrdinalIgnoreCase)).ToList())
                next = next.With(s with { NextStyle = updated.Name });
        if (string.Equals(updated.NextStyle, oldName, StringComparison.OrdinalIgnoreCase)) updated = updated with { NextStyle = updated.Name };
        next = next.With(updated with { Paragraph = updated.Paragraph with { StyleName = updated.Name } });

        return (next, Restyled(paragraphs, oldName, previous, updated));
    }

    /// <summary>
    /// A style taken out: its paragraphs become Normal, re-stamped by delta
    /// from it to Normal, and styles it followed are followed by Normal. A
    /// built-in style cannot be (the sheet is returned as it was).
    /// </summary>
    public static (StyleSheet Sheet, List<Paragraph> Paragraphs) Delete(StyleSheet sheet, IReadOnlyList<Paragraph> paragraphs, string name)
    {
        if (IsBuiltIn(name) || !sheet.Contains(name)) return (sheet, paragraphs.ToList());
        var previous = sheet.Get(name);
        var next = sheet.Without(name);
        foreach (var s in next.Styles.Where(s => string.Equals(s.NextStyle, name, StringComparison.OrdinalIgnoreCase)).ToList())
            next = next.With(s with { NextStyle = NormalStyle });
        return (next, Restyled(paragraphs, name, previous, next.Get(NormalStyle)));
    }

    /// <summary>The paragraphs of one style moved to another definition (and name), by delta.</summary>
    private static List<Paragraph> Restyled(IReadOnlyList<Paragraph> paragraphs, string oldName, ParagraphStyle previous, ParagraphStyle updated) =>
        paragraphs.Select(p =>
        {
            if (!string.Equals(p.Format.StyleName, oldName, StringComparison.OrdinalIgnoreCase)) return p;
            var runs = p.Runs.Select(r => r.WithFormat(Restamp(r.Format, previous.Character, updated.Character))).ToList();
            var format = RestampParagraph(p.Format, previous.Paragraph, updated.Paragraph) with { StyleName = updated.Name };
            return new Paragraph(runs, format);
        }).ToList();

    /// <summary>
    /// A style made of a paragraph's look, as Word's "New Style from
    /// Formatting" and "Update to Match Selection": the lettering and the
    /// paragraph formatting, without what belongs to that one place (a link,
    /// a tracked change, a comment, a list, a table, a break, a section).
    /// The outline level and the style after it are <paramref name="basis"/>'s.
    /// </summary>
    public static ParagraphStyle FromFormatting(string name, CharacterFormat lettering, ParagraphFormat paragraph, ParagraphStyle basis) => basis with
    {
        Name = name,
        Character = lettering with { Revision = null, Comments = null, Link = null, Bookmarks = null },
        Paragraph = paragraph with
        {
            StyleName = name,
            List = ListKind.None,
            ListLevel = 0,
            Table = null,
            Cell = null,
            Nested = null,
            SectionEnd = null,
            BreakBefore = BreakKind.None,
            MarkRevision = null,
            MarkFormat = null,
        },
    };

    /// <summary>A style in words, as Word's Modify Style describes one: "Segoe UI, 20 pt, bold; centred; space before 14 pt; keep with next".</summary>
    public static string Describe(ParagraphStyle style)
    {
        var c = style.Character;
        var p = style.Paragraph;
        var parts = new List<string> { $"{c.FontFamily}, {c.FontSize:0.#} pt" + (c.Bold ? ", bold" : "") + (c.Italic ? ", italic" : "") + (c.Underline ? ", underlined" : "") + (c.SmallCaps ? ", small caps" : "") + (c.AllCaps ? ", all caps" : "") + (c.Foreground.Length > 0 ? ", " + c.Foreground : "") };
        if (p.Alignment != ParagraphAlignment.Left) parts.Add(p.Alignment switch { ParagraphAlignment.Center => "centred", ParagraphAlignment.Right => "right", _ => "justified" });
        if (p.IndentLeft > 0 || p.IndentRight > 0) parts.Add($"indented {Measurement.Inches(p.IndentLeft)}" + (p.IndentRight > 0 ? $" and {Measurement.Inches(p.IndentRight)} right" : ""));
        if (p.FirstLineIndent > 0) parts.Add($"first line {Measurement.Inches(p.FirstLineIndent)}");
        if (p.FirstLineIndent < 0) parts.Add($"hanging {Measurement.Inches(-p.FirstLineIndent)}");
        if (p.SpaceBefore > 0) parts.Add($"space before {p.SpaceBefore:0.#} pt");
        if (p.SpaceAfter > 0) parts.Add($"after {p.SpaceAfter:0.#} pt");
        if (!p.SingleSpaced) parts.Add("line spacing " + string.Join(" ", new[] { ParagraphLook.DescribeLine(p).Choice.ToLowerInvariant(), ParagraphLook.DescribeLine(p).Amount }.Where(s => s.Length > 0)));
        if (p.KeepWithNext) parts.Add("keep with next");
        if (p.Box != null) parts.Add("boxed");
        if (style.OutlineLevel > 0) parts.Add($"outline level {style.OutlineLevel}");
        return string.Join("; ", parts);
    }

    // ========================================
    // THE BUILT-IN SET
    // ========================================

    private const string HeadingFont = "Segoe UI";

    /// <summary>
    /// The built-in styles.
    ///
    /// Normal must equal <see cref="CharacterFormat.Default"/> (or whatever
    /// <paramref name="bodyFormat"/> new text is created with). If it does not,
    /// every run in a fresh document reads as directly formatted relative to
    /// its own style, and <see cref="Restamp"/> then refuses to let a style
    /// change touch it.
    /// </summary>
    public static StyleSheet CreateDefault(CharacterFormat? bodyFormat = null)
    {
        var body = bodyFormat ?? CharacterFormat.Default;

        CharacterFormat Heading(double size) => body with
        {
            FontFamily = HeadingFont,
            FontSize = size,
            Bold = true,
        };

        ParagraphStyle Deeper(int level, double size, bool italic) => new()
        {
            Name = "Heading " + level,
            Character = Heading(size) with { Italic = italic },
            Paragraph = ParagraphFormat.Default with { SpaceBefore = 8, SpaceAfter = 3, KeepWithNext = true, KeepTogether = true },
            OutlineLevel = level,
            NextStyle = NormalStyle,
        };

        return new StyleSheet(new[]
        {
            new ParagraphStyle
            {
                Name = NormalStyle,
                Character = body,
                Paragraph = ParagraphFormat.Default with { SpaceAfter = 6 },
            },
            new ParagraphStyle
            {
                Name = "Title",
                Character = Heading(26),
                Paragraph = ParagraphFormat.Default with
                {
                    Alignment = ParagraphAlignment.Center,
                    SpaceAfter = 14,
                },
                OutlineLevel = 1,
                NextStyle = NormalStyle,
            },
            new ParagraphStyle
            {
                Name = "Heading 1",
                Character = Heading(20),
                Paragraph = ParagraphFormat.Default with { SpaceBefore = 14, SpaceAfter = 6, KeepWithNext = true, KeepTogether = true },
                OutlineLevel = 1,
                NextStyle = NormalStyle,
            },
            new ParagraphStyle
            {
                Name = "Heading 2",
                Character = Heading(16),
                Paragraph = ParagraphFormat.Default with { SpaceBefore = 12, SpaceAfter = 4, KeepWithNext = true, KeepTogether = true },
                OutlineLevel = 2,
                NextStyle = NormalStyle,
            },
            new ParagraphStyle
            {
                Name = "Heading 3",
                Character = Heading(13),
                Paragraph = ParagraphFormat.Default with { SpaceBefore = 10, SpaceAfter = 4, KeepWithNext = true, KeepTogether = true },
                OutlineLevel = 3,
                NextStyle = NormalStyle,
            },
            // Heading 4 to 9, as Word's: smaller, the odd ones italic, each body text after it.
            Deeper(4, 12, italic: false), Deeper(5, 12, italic: true), Deeper(6, 11, italic: false),
            Deeper(7, 11, italic: true), Deeper(8, 10.5, italic: false), Deeper(9, 10.5, italic: true),
            // Word's Caption: smaller and italic, a little space after; its number counts itself (Captions).
            new ParagraphStyle
            {
                Name = Captions.CaptionStyle,
                Character = body with { Italic = true, FontSize = Math.Max(8, Math.Round(body.FontSize * 0.85 * 2) / 2) },
                Paragraph = ParagraphFormat.Default with { SpaceBefore = 2, SpaceAfter = 10 },
                NextStyle = NormalStyle,
            },
            new ParagraphStyle
            {
                Name = "Quote",
                Character = body with { Italic = true },
                Paragraph = ParagraphFormat.Default with
                {
                    IndentLeft = 36,
                    IndentRight = 36,
                    SpaceBefore = 6,
                    SpaceAfter = 6,
                },
                NextStyle = NormalStyle,
            },
        });
    }

    /// <summary>
    /// Re-stamps <paramref name="format"/> with a style, keeping the paragraph
    /// properties the user set directly rather than blanket-overwriting.
    /// List membership in particular is the user's choice, not the style's.
    /// </summary>
    public static ParagraphFormat ApplyTo(ParagraphFormat format, ParagraphStyle style)
    {
        var applied = style.Paragraph with { StyleName = style.Name };
        // A style with a list of its own (a numbered heading): the paragraph is its item, from the style.
        if (style.Paragraph.IsList)
            return applied with { ListFromStyle = true, ListStartAt = format.ListFromStyle ? format.ListStartAt : null };
        // A list of the paragraph's own stays, all of it; one that came from the old style goes.
        return format.IsList && !format.ListFromStyle
            ? applied with { List = format.List, ListLevel = format.ListLevel, ListId = format.ListId, ListStartAt = format.ListStartAt, ListTextAt = format.ListTextAt, ListFromStyle = false }
            : applied with { List = ListKind.None, ListLevel = 0, ListId = null, ListStartAt = null, ListTextAt = null, ListFromStyle = false };
    }

    /// <summary>
    /// A paragraph's format moved from one definition of its style to another,
    /// by the same delta as <see cref="Restamp"/>: what matched the old style
    /// follows the new, what the user set stays. Its style name, list, table,
    /// section and break are its own and are kept.
    /// </summary>
    public static ParagraphFormat RestampParagraph(ParagraphFormat format, ParagraphFormat previous, ParagraphFormat next)
    {
        static bool Same(double a, double b) => Math.Abs(a - b) < 0.01;
        return format with
        {
            Alignment = format.Alignment == previous.Alignment ? next.Alignment : format.Alignment,
            LineSpacing = Same(format.LineSpacing, previous.LineSpacing) ? next.LineSpacing : format.LineSpacing,
            LineRule = format.LineRule == previous.LineRule ? next.LineRule : format.LineRule,
            LinePoints = Same(format.LinePoints, previous.LinePoints) ? next.LinePoints : format.LinePoints,
            SpaceBefore = Same(format.SpaceBefore, previous.SpaceBefore) ? next.SpaceBefore : format.SpaceBefore,
            SpaceAfter = Same(format.SpaceAfter, previous.SpaceAfter) ? next.SpaceAfter : format.SpaceAfter,
            IndentLeft = Same(format.IndentLeft, previous.IndentLeft) ? next.IndentLeft : format.IndentLeft,
            IndentRight = Same(format.IndentRight, previous.IndentRight) ? next.IndentRight : format.IndentRight,
            FirstLineIndent = Same(format.FirstLineIndent, previous.FirstLineIndent) ? next.FirstLineIndent : format.FirstLineIndent,
            Box = format.Box == previous.Box ? next.Box : format.Box,
            KeepWithNext = format.KeepWithNext == previous.KeepWithNext ? next.KeepWithNext : format.KeepWithNext,
            KeepTogether = format.KeepTogether == previous.KeepTogether ? next.KeepTogether : format.KeepTogether,
            SuppressLineNumbers = format.SuppressLineNumbers == previous.SuppressLineNumbers ? next.SuppressLineNumbers : format.SuppressLineNumbers,
            NoHyphenation = format.NoHyphenation == previous.NoHyphenation ? next.NoHyphenation : format.NoHyphenation,
            WidowControl = format.WidowControl == previous.WidowControl ? next.WidowControl : format.WidowControl,
            Tabs = format.Tabs == previous.Tabs ? next.Tabs : format.Tabs,
            Frame = format.Frame == previous.Frame ? next.Frame : format.Frame,
        };
    }

    /// <summary>
    /// Merges a style's character format into a run's, keeping whatever the run
    /// had set differently from <paramref name="previous"/> — the delta that
    /// makes editing a style safe for direct formatting inside it.
    /// </summary>
    public static CharacterFormat Restamp(
        CharacterFormat run, CharacterFormat previous, CharacterFormat next) => run with
        {
            FontFamily = run.FontFamily == previous.FontFamily ? next.FontFamily : run.FontFamily,
            FontSize = Math.Abs(run.FontSize - previous.FontSize) < 0.01 ? next.FontSize : run.FontSize,
            Bold = run.Bold == previous.Bold ? next.Bold : run.Bold,
            Italic = run.Italic == previous.Italic ? next.Italic : run.Italic,
            Underline = run.Underline == previous.Underline ? next.Underline : run.Underline,
            Strikethrough = run.Strikethrough == previous.Strikethrough
                ? next.Strikethrough
                : run.Strikethrough,
            Foreground = run.Foreground == previous.Foreground ? next.Foreground : run.Foreground,
            Position = run.Position == previous.Position ? next.Position : run.Position,
            SmallCaps = run.SmallCaps == previous.SmallCaps ? next.SmallCaps : run.SmallCaps,
            AllCaps = run.AllCaps == previous.AllCaps ? next.AllCaps : run.AllCaps,
            UnderlineStyle = run.UnderlineStyle == previous.UnderlineStyle ? next.UnderlineStyle : run.UnderlineStyle,
            UnderlineColour = run.UnderlineColour == previous.UnderlineColour ? next.UnderlineColour : run.UnderlineColour,
            Hidden = run.Hidden == previous.Hidden ? next.Hidden : run.Hidden,
        };
}

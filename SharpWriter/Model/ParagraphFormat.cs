using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>Word's line spacing rules.</summary>
public enum LineSpacingRule
{
    /// <summary>A multiple of the font's own line: single, 1.5, double, or any.</summary>
    Multiple,

    /// <summary>At least a height: taller where the text needs it.</summary>
    AtLeast,

    /// <summary>Exactly a height, whatever the text's size.</summary>
    Exactly,
}

public enum ParagraphAlignment
{
    Left,
    Center,
    Right,
    Justify,
}

/// <summary>Where a paragraph starts, when not straight after the one before.</summary>
public enum BreakKind
{
    None,

    /// <summary>At the top of the next page: a page break before it.</summary>
    Page,

    /// <summary>At the top of the next column, or page if it is in the last: a column break.</summary>
    Column,
}

/// <summary>Where a drop cap stands, as Word's Drop Cap dialog: in the text, its first lines wrapping it, or in the margin beside them.</summary>
public enum DropCapKind
{
    Dropped,
    InMargin,
}

/// <summary>
/// A paragraph's drop cap (Phase 48), as Word's: how many lines it drops
/// (its height), its distance from the text in points, and its font (null
/// for the paragraph's own).
/// </summary>
public sealed record DropCap(DropCapKind Kind = DropCapKind.Dropped, int Lines = 3, double Distance = 0, string? Font = null)
{
    public const int MaximumLines = 10;
}

public enum ListKind
{
    None,
    Bullet,
    Number,
}

/// <summary>
/// Paragraph-level formatting. Indents and spacing are in device-independent
/// pixels at 100% zoom; the editor scales them when rendering.
/// </summary>
public sealed record ParagraphFormat
{
    public static readonly ParagraphFormat Default = new();

    public ParagraphAlignment Alignment { get; init; } = ParagraphAlignment.Left;

    /// <summary>Multiple of the natural line height. 1.0 = single spaced. Only for <see cref="LineSpacingRule.Multiple"/>.</summary>
    public double LineSpacing { get; init; } = 1.0;

    /// <summary>How the line height is set: a multiple of the font's (<see cref="LineSpacing"/>), or at least or exactly <see cref="LinePoints"/>.</summary>
    public LineSpacingRule LineRule { get; init; }

    /// <summary>The line height in points, for "at least" and "exactly".</summary>
    public double LinePoints { get; init; }

    /// <summary>Whether the lines are single spaced, as the font sets them.</summary>
    public bool SingleSpaced => LineRule == LineSpacingRule.Multiple && Math.Abs(LineSpacing - 1.0) <= 0.001;

    public double SpaceBefore { get; init; }
    public double SpaceAfter { get; init; }
    public double IndentLeft { get; init; }
    public double IndentRight { get; init; }

    /// <summary>Extra indent on the first line. Negative gives a hanging indent.</summary>
    public double FirstLineIndent { get; init; }

    /// <summary>The paragraph's own tab stops, or null for the default ones only.</summary>
    public TabStops? Tabs { get; init; }

    /// <summary>
    /// How far the first line starts from the others, in points, as it is laid
    /// out: none in a list, whose marker takes that place, and a hanging indent
    /// no further left than the margin.
    /// </summary>
    public double FirstLineLead => IsList ? 0 : Math.Max(FirstLineIndent, -EffectiveIndentLeft);

    /// <summary>Where a hanging indent's text starts on the first line, from the margin: Word's implicit tab stop.</summary>
    public double? HangingStop => !IsList && FirstLineIndent < 0 ? EffectiveIndentLeft : null;

    /// <summary>
    /// Word's "Keep with next": the paragraph goes on the page (or column) the
    /// next one starts on, so a heading is never left at a page's foot. A run of
    /// such paragraphs keeps together with the paragraph after the last.
    /// </summary>
    public bool KeepWithNext { get; init; }

    /// <summary>Word's "Keep lines together": the paragraph is never split across pages or columns.</summary>
    public bool KeepTogether { get; init; }

    /// <summary>Word's "Suppress line numbers" (Phase 54): its lines are neither numbered nor counted.</summary>
    public bool SuppressLineNumbers { get; init; }

    /// <summary>Word's "Don't hyphenate" (Phase 55): no word of it broken at a line's end, whatever the document's setting.</summary>
    public bool NoHyphenation { get; init; }

    /// <summary>
    /// Word's "Widow/Orphan control", on unless turned off, as in Word: a
    /// paragraph split by a page (or column) leaves at least two lines on each
    /// side, so neither its first line stands alone at a page's foot (an
    /// orphan) nor its last alone at the head of the next (a widow). A file
    /// from before it existed reads as on.
    /// </summary>
    public bool WidowControl { get; init; } = true;

    /// <summary>
    /// The lettering of an empty paragraph's mark, which sets how tall its one
    /// line is, as Word sets an empty paragraph by its mark's font: read from a
    /// Word document's empty paragraphs. Null for the default; a paragraph with
    /// text is as tall as its text, whatever this says.
    /// </summary>
    public CharacterFormat? MarkFormat { get; init; }

    /// <summary>
    /// The named style this paragraph carries. Stored here rather than on
    /// <see cref="Paragraph"/> so it rides along with every existing mechanism —
    /// MapParagraphFormat, undo fragments and serialisation all handle it for
    /// free.
    /// </summary>
    public string StyleName { get; init; } = StyleSheet.NormalStyle;

    /// <summary>
    /// The table this paragraph belongs to, identical across every paragraph of
    /// that table. Null for ordinary body text.
    /// </summary>
    public TableFormat? Table { get; init; }

    /// <summary>This paragraph's position in <see cref="Table"/>.</summary>
    public TableCellRef? Cell { get; init; }

    public bool InTable => Table != null && Cell != null;

    /// <summary>
    /// Tables inside the cell <see cref="Table"/>/<see cref="Cell"/> place
    /// this paragraph in, outermost first: a paragraph in a table nested in a
    /// cell has the outer table there, and the inner one here. Null for a
    /// paragraph in no nested table. Like the outer level, the nesting is
    /// carried by every paragraph, so the document stays a flat list.
    /// </summary>
    public IReadOnlyList<TableLevel>? Nested { get; init; }

    /// <summary>How many tables deep the paragraph is: 0 outside any.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int TableDepth => InTable ? 1 + (Nested?.Count ?? 0) : 0;

    /// <summary>Every table the paragraph is in, outermost first.</summary>
    public IReadOnlyList<TableLevel> TableLevels()
    {
        if (!InTable) return Array.Empty<TableLevel>();
        var levels = new List<TableLevel> { new(Table!, Cell!) };
        if (Nested != null) levels.AddRange(Nested);
        return levels;
    }

    /// <summary>The table and cell at a depth (0 outermost), or null.</summary>
    public TableLevel? TableLevelAt(int depth) =>
        depth < 0 || depth >= TableDepth ? null : depth == 0 ? new(Table!, Cell!) : Nested![depth - 1];

    /// <summary>The same paragraph format, in exactly these tables (outermost first); none for an empty list.</summary>
    public ParagraphFormat WithTableLevels(IReadOnlyList<TableLevel> levels) => levels.Count == 0
        ? this with { Table = null, Cell = null, Nested = null }
        : this with
        {
            Table = levels[0].Table,
            Cell = levels[0].Cell,
            Nested = levels.Count > 1 ? levels.Skip(1).ToArray() : null,
        };

    /// <summary>
    /// When set, this paragraph's mark ends a section, which has these
    /// properties. It belongs to the mark, not the text: an edit that removes
    /// the mark removes the break (see <see cref="TextDocument.Replace"/>).
    /// </summary>
    public SectionFormat? SectionEnd { get; init; }

    /// <summary>
    /// A page or column break before this paragraph. Like a section break it
    /// is no character, so offsets still index <c>GetText()</c>. It belongs to
    /// the paragraph's start, as <see cref="SectionEnd"/> belongs to its mark:
    /// an edit keeps the break of the paragraph it starts in (see
    /// <see cref="TextDocument.Replace"/>), and a new paragraph made by Enter
    /// or typing never has one.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public BreakKind BreakBefore { get; init; } = BreakKind.None;

    /// <summary>
    /// A tracked change to this paragraph's mark: inserted (the paragraph was
    /// split by a tracked Enter), or deleted (it joins the next when accepted).
    /// </summary>
    public Revision? MarkRevision { get; init; }

    /// <summary>Shading and a border around the paragraph, shared with neighbours that have an equal one. Null for none.</summary>
    public ParagraphBox? Box { get; init; }

    public ListKind List { get; init; } = ListKind.None;

    /// <summary>0-based nesting depth; only meaningful when <see cref="List"/> is set.</summary>
    public int ListLevel { get; init; }

    public bool IsList => List != ListKind.None;

    /// <summary>
    /// The list definition the item belongs to (StyleSheet.Lists), or null for
    /// #Writer's plain bullets and numbers, which end at the first paragraph
    /// that is not an item. Items of one definition count on across other
    /// paragraphs, as Word's do.
    /// </summary>
    public string? ListId { get; init; }

    /// <summary>Restart Numbering and Set Numbering Value: this item's number, the count going on from it. Null to count on.</summary>
    public int? ListStartAt { get; init; }

    /// <summary>
    /// Where the item's text starts, in points from <see cref="IndentLeft"/>,
    /// as its definition's level says: stamped on the paragraph when the list
    /// or its level is set, so the indent is known without the definition.
    /// Null for the plain lists' 24 points a level.
    /// </summary>
    public double? ListTextAt { get; init; }

    /// <summary>
    /// The item's list came from its style (numbered headings: Heading 1 is
    /// level 1 of the heading list), not from the paragraph: another style
    /// takes it away, and the style's list follows the style.
    /// </summary>
    public bool ListFromStyle { get; init; }

    /// <summary>
    /// A drop cap (Phase 48): the paragraph's first letter large, dropped
    /// into its first lines or standing in the margin beside them. Null for none.
    /// </summary>
    public DropCap? DropCap { get; init; }

    /// <summary>A frame (Phase 60): the paragraph placed on the page, out of the flow (<see cref="ParagraphFrame"/>). Null for none.</summary>
    public ParagraphFrame? Frame { get; init; }

    /// <summary>Indent added per list level, in points.</summary>
    public const double ListIndentPerLevel = 24;

    /// <summary>Gap between a list marker and the text it labels, in points.</summary>
    public const double ListMarkerGap = 6;

    /// <summary>Total left indent including any list nesting.</summary>
    public double EffectiveIndentLeft =>
        IndentLeft + (IsList ? ListTextAt ?? (ListLevel + 1) * ListIndentPerLevel : 0);
}

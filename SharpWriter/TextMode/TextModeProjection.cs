using System;
using System.Collections.Generic;
using System.Linq;
using SharpWriter.Model;

namespace SharpWriter.TextMode;

/// <summary>
/// The document as a text-mode screen shows it: the same characters at the
/// same offsets, with every format snapped to a grid of character cells.
///
/// The editor lays out this projection instead of the document when it is in
/// text mode. Because only formats change — never the text — every offset
/// means the same thing in both, so the caret, the selection, hit-testing,
/// Find, undo and every keymap work on the real document unchanged, and the
/// projection is simply rebuilt with the layout after each edit.
///
/// The grid is 10 characters and 6 lines to the inch: a cell is
/// <see cref="CellWidth"/> × <see cref="LineHeight"/> points, the pitch of a
/// typewriter and of the printers DOS word processors drove. So a 6.5-inch
/// line of text is 65 columns on screen, as it was in WordPerfect.
/// </summary>
public static class TextModeProjection
{
    /// <summary>Points per character cell: 10 to the inch.</summary>
    public const double CellWidth = 7.2;

    /// <summary>Points per line: 6 to the inch.</summary>
    public const double LineHeight = 12;

    /// <summary>The label a picture shows as; it is still one character of the document.</summary>
    public const string PictureLabel = "[Picture]";

    /// <summary>The longest stretch of an equation's source a text screen shows before eliding it.</summary>
    public const int EquationLabelLimit = 30;

    /// <summary>
    /// What an equation shows as on a text screen: its LaTeX between dollars,
    /// as it would be typed, shortened with "..." if long. Still one
    /// character of the document.
    /// </summary>
    public static string EquationLabel(Model.EquationContent equation)
    {
        var source = string.Join(" ", (equation.Latex ?? "").Split((char[]?)null, System.StringSplitOptions.RemoveEmptyEntries));
        if (source.Length > EquationLabelLimit) source = source[..(EquationLabelLimit - 3)] + "...";
        return equation.Display ? $"$${source}$$" : $"${source}$";
    }

    /// <summary>Columns of text for a line length in points, held to what an 80-column screen can show.</summary>
    public static int ColumnsFor(double contentWidthPoints) =>
        Math.Clamp((int)Math.Round(contentWidthPoints / CellWidth), 20, 78);

    /// <summary>Lines on a page for a text height in points.</summary>
    public static int LinesFor(double contentHeightPoints) =>
        Math.Max(4, (int)Math.Floor(contentHeightPoints / LineHeight));

    /// <summary>A length in points rounded to whole cells.</summary>
    public static double Cells(double points) =>
        Math.Round(points / CellWidth) * CellWidth;

    /// <summary>
    /// Vertical spacing rounded to whole lines. A quarter of a line or less is
    /// nothing: Normal's 6pt after each paragraph must not double-space the
    /// whole document, but a heading's 14pt before it is a blank line.
    /// </summary>
    public static double Lines(double points) =>
        Math.Floor((points + LineHeight / 4) / LineHeight) * LineHeight;

    /// <summary>Single or double: the only spacings a screen of lines can show.</summary>
    public static double Spacing(double lineSpacing) => lineSpacing >= 1.75 ? 2 : 1;

    public static IReadOnlyList<Paragraph> Project(
        IReadOnlyList<Paragraph> paragraphs, TextModePalette palette,
        string fontFamily, double fontSize, double contentWidthPoints) =>
        Project(paragraphs, palette, fontFamily, fontSize, _ => contentWidthPoints);

    /// <summary>
    /// The same, with each paragraph's line length given separately — a
    /// document in sections can have a different page width in each, and a
    /// table is fitted to the one it is in.
    /// </summary>
    public static IReadOnlyList<Paragraph> Project(
        IReadOnlyList<Paragraph> paragraphs, TextModePalette palette,
        string fontFamily, double fontSize, Func<int, double> contentWidthPointsOf)
    {
        var tables = new Dictionary<int, TableFormat>();

        var result = new List<Paragraph>(paragraphs.Count);
        for (var i = 0; i < paragraphs.Count; i++)
        {
            var paragraph = paragraphs[i];
            var runs = paragraph.Runs.Select(run => ProjectRun(run, palette, fontFamily, fontSize)).ToList();
            var columns = ColumnsFor(contentWidthPointsOf(i));
            result.Add(new Paragraph(runs, ProjectParagraph(paragraph.Format, tables, columns)));
        }

        return result;
    }

    private static Run ProjectRun(Run run, TextModePalette palette, string fontFamily, double fontSize)
    {
        var f = run.Format;
        var (foreground, background, underline) =
            palette.AttributeFor(f.Foreground, f.Highlight, f.Bold, f.Italic, f.Underline);

        var format = f with
        {
            FontFamily = fontFamily,
            FontSize = fontSize,
            Bold = false,       // shown as intensity, not as a heavier glyph
            Italic = false,     // shown as a colour, or underline on a mono screen
            Underline = underline,
            Foreground = foreground,
            Highlight = background ?? "",
        };

        // A picture keeps its one character but sits in the line as a label:
        // a text screen cannot float anything, so it is always inline.
        return run.Image is { } image
            ? new Run(run.Text, format, image with { Wrap = ImageWrap.None })
            : run.WithFormat(format);
    }

    private static ParagraphFormat ProjectParagraph(
        ParagraphFormat pf, Dictionary<int, TableFormat> tables, int columns)
    {
        // Indents land on whole cells. A list's own indent is fixed per level
        // and not a whole number of cells, so the level's share is taken back
        // out of IndentLeft to leave the total on the grid.
        var effective = Cells(pf.EffectiveIndentLeft);
        var listShare = pf.EffectiveIndentLeft - pf.IndentLeft;

        var projected = pf with
        {
            // Text screens of the day showed justified text ragged: spreading
            // the gaps would take the words off the grid.
            Alignment = pf.Alignment == ParagraphAlignment.Justify ? ParagraphAlignment.Left : pf.Alignment,
            IndentLeft = effective - listShare,
            IndentRight = Cells(pf.IndentRight),
            FirstLineIndent = Cells(pf.FirstLineIndent),
            SpaceBefore = Lines(pf.SpaceBefore),
            SpaceAfter = Lines(pf.SpaceAfter),
            LineSpacing = Spacing(pf.LineSpacing),
        };

        if (pf.Table is { } table)
        {
            if (!tables.TryGetValue(table.Id, out var snapped))
            {
                snapped = SnapTable(table, columns);
                tables[table.Id] = snapped;
            }
            projected = projected with { Table = snapped };

            // A table nested in a cell snaps to the cells of the one around
            // it: its line length is that cell's width, less a rule.
            if (pf.Nested is { Count: > 0 } nested)
            {
                var levels = new List<TableLevel>();
                var (parent, parentCell) = (snapped, pf.Cell!);
                foreach (var level in nested)
                {
                    var span = parent.ColumnWidths.Skip(parentCell.Column).Take(parentCell.ColumnSpan).Sum();
                    var inside = Math.Max(5, (int)Math.Round(span / CellWidth) - 1);
                    if (!tables.TryGetValue(level.Table.Id, out var inner))
                    {
                        inner = SnapTable(level.Table, inside);
                        tables[level.Table.Id] = inner;
                    }
                    levels.Add(level with { Table = inner });
                    (parent, parentCell) = (inner, level.Cell);
                }
                projected = projected with { Nested = levels };
            }
        }

        return projected;
    }

    /// <summary>
    /// Column widths in whole cells, at least four each (a rule and three
    /// characters), and no wider in total than the text column less the
    /// table's closing rule.
    /// </summary>
    public static TableFormat SnapTable(TableFormat table, int columns)
    {
        var available = (columns - 1) * CellWidth;
        var widths = table.ResolveWidths(available)
            .Select(w => Math.Max(4, Math.Round(w / CellWidth)))
            .ToList();

        // Rounding can overshoot: take the excess from the widest columns.
        var budget = columns - 1;
        while (widths.Sum() > budget && widths.Max() > 4)
        {
            var widest = widths.IndexOf(widths.Max());
            widths[widest]--;
        }

        return table with { ColumnWidths = widths.Select(w => w * CellWidth).ToArray() };
    }
}

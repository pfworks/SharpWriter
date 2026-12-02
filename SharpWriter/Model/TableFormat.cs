using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// Where a paragraph sits inside a table.
///
/// A table is not a nested block: it is a run of consecutive paragraphs that
/// all carry the same <see cref="TableFormat.Id"/>, each tagged with its row
/// and column. That keeps the document a flat paragraph list, so absolute
/// offsets still index <c>GetText()</c> and Find/Replace, word counting and
/// undo all reach inside cells with no extra machinery. RTF models tables the
/// same way.
///
/// The cost is no nested tables, which v1 does not support.
///
/// A merged cell is the same idea once more: its paragraphs sit at its top-left
/// grid position and carry the span. The positions it covers hold no
/// paragraphs at all, so there is no hidden text for the caret, Find or the
/// word count to stumble into — the merge is purely a matter of layout.
/// </summary>
public sealed record TableCellRef
{
    public int Row { get; init; }
    public int Column { get; init; }

    /// <summary>Grid rows this cell covers, downwards from <see cref="Row"/>.</summary>
    public int RowSpan { get; init; } = 1;

    /// <summary>Grid columns this cell covers, rightwards from <see cref="Column"/>.</summary>
    public int ColumnSpan { get; init; } = 1;

    public bool IsMerged => RowSpan > 1 || ColumnSpan > 1;

    public int LastRow => Row + RowSpan - 1;
    public int LastColumn => Column + ColumnSpan - 1;

    public bool Covers(int row, int column) =>
        row >= Row && row <= LastRow && column >= Column && column <= LastColumn;

    public override string ToString() =>
        IsMerged ? $"r{Row}c{Column}[{RowSpan}x{ColumnSpan}]" : $"r{Row}c{Column}";
}

/// <summary>One table a paragraph is in, and its cell there.</summary>
public sealed record TableLevel(TableFormat Table, TableCellRef Cell);

/// <summary>
/// Table-wide properties. Every paragraph of a table carries an identical copy
/// rather than pointing at a shared dictionary: redundant, but it means table
/// geometry travels inside undo fragments and serialised documents for free,
/// with nothing to keep in sync.
/// </summary>
public sealed record TableFormat
{
    /// <summary>Distinguishes this table from an adjacent one.</summary>
    public int Id { get; init; }

    public int RowCount { get; init; }
    public int ColumnCount { get; init; }

    /// <summary>Column widths in points. Empty means distribute evenly.</summary>
    public IReadOnlyList<double> ColumnWidths { get; init; } = Array.Empty<double>();

    /// <summary>
    /// Each row's height in points, as RTF's <c>\trrh</c> gives it: 0 (or a
    /// row past the list's end) for as tall as its text, a positive height for
    /// at least that, a negative one for exactly its size, the text beyond it
    /// cut off, as Word's "exactly" rows are (a sheet of labels has them).
    /// Empty for every row as tall as its text.
    /// </summary>
    public IReadOnlyList<double> RowHeights { get; init; } = Array.Empty<double>();

    /// <summary>
    /// How the columns take their widths (Phase 61, Table ▸ AutoFit): fixed;
    /// to the contents, measured as the editor lays it out (the widths last
    /// fitted are kept in <see cref="ColumnWidths"/> for the files); or to the
    /// window, the text's full width in proportion.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public TableFit Fit { get; init; }

    /// <summary>
    /// The table's style (Phase 61.2): a name in Word's gallery
    /// (<see cref="TableStyles.Gallery"/>) or among the document's own, its
    /// rules, fills and lettering drawn in place of the table's own border and
    /// header shading. Null for none: the table's own, as before.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? StyleName { get; init; }

    /// <summary>Which of the style's parts show: Word's Table Style Options, its first row, banded rows and first column on by default.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TableLook? Look { get; init; }

    /// <summary>The look options in force: the table's, else Word's default.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public TableLook ShownLook => Look ?? TableLook.Default;

    /// <summary>A row's height rule: 0 for auto, positive at least, negative exactly.</summary>
    public double RowHeightOf(int row) => row >= 0 && row < RowHeights.Count ? RowHeights[row] : 0;

    public double BorderWidth { get; init; } = 0.75;
    public string BorderColor { get; init; } = "#808080";
    public double CellPadding { get; init; } = 4;

    /// <summary>
    /// The room above and below a cell's text, in points; null for the same as
    /// at its sides. Word's tables have none unless they say so: a row is only
    /// as tall as its text. #Writer's own tables keep it all round.
    /// </summary>
    public double? CellPaddingVertical { get; init; }

    /// <summary>The room above and below a cell's text: its own, or as at the sides.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double VerticalPadding => CellPaddingVertical ?? CellPadding;

    /// <summary>
    /// How many rows, from the top, are the table's header: shaded, repeated
    /// at the top of each page (or column) the table continues onto — in page
    /// view, on the text screen and in PDF — and marked as header rows in DOCX
    /// and RTF, so Word repeats them too. Not repeated when a merged cell ties
    /// the last of them to the rows below. 0 for none.
    /// </summary>
    public int HeaderRows { get; init; }

    /// <summary>
    /// Whether the table has a header. Also how files before 9.4 said so —
    /// a single header row — so setting it true gives one if none are set;
    /// it is still written, for older versions to read.
    /// </summary>
    public bool HeaderRow
    {
        get => HeaderRows > 0;
        init
        {
            if (value && HeaderRows == 0) HeaderRows = 1;
            else if (!value) HeaderRows = 0;
        }
    }

    /// <summary>Whether a row is one of the header's.</summary>
    public bool IsHeaderRow(int row) => row >= 0 && row < HeaderRows;

    public string HeaderShading { get; init; } = "#EFEFEF";

    /// <summary>Column widths, filled in evenly across <paramref name="available"/> if unset.</summary>
    public IReadOnlyList<double> ResolveWidths(double available)
    {
        if (ColumnCount <= 0) return Array.Empty<double>();

        if (ColumnWidths.Count == ColumnCount && ColumnWidths.All(w => w > 0))
        {
            // AutoFit to Window: the text's full width, the columns in their proportions.
            if (Fit == TableFit.Window && available > 0)
            {
                var total = ColumnWidths.Sum();
                return ColumnWidths.Select(w => w * available / total).ToList();
            }
            return ColumnWidths;
        }

        var each = available / ColumnCount;
        return Enumerable.Repeat(each, ColumnCount).ToList();
    }

    /// <summary>
    /// Replaces the widths, scaling so the total still fits. Used when a column
    /// is dragged: its neighbours give up what it takes.
    /// </summary>
    public TableFormat WithColumnWidth(int column, double width, double available)
    {
        var widths = ResolveWidths(available).ToList();
        if (column < 0 || column >= widths.Count) return this;

        const double minimum = 18;   // a quarter inch; narrower is unusable
        width = Math.Max(minimum, width);

        // Take the difference from the column to the right, or the left at the edge.
        var neighbour = column + 1 < widths.Count ? column + 1 : column - 1;
        if (neighbour < 0) return this with { ColumnWidths = widths, Fit = Fit == TableFit.Contents ? TableFit.Fixed : Fit };

        var delta = width - widths[column];
        if (widths[neighbour] - delta < minimum)
            delta = widths[neighbour] - minimum;

        widths[column] += delta;
        widths[neighbour] -= delta;

        // A column dragged stays where it is put: no longer fitted to the contents.
        return this with { ColumnWidths = widths, Fit = Fit == TableFit.Contents ? TableFit.Fixed : Fit };
    }
}

/// <summary>
/// One table, recovered from the paragraph list: which paragraphs belong to it
/// and how they map onto the grid.
/// </summary>
public sealed class TableRegion
{
    public TableFormat Format { get; }

    /// <summary>Inclusive paragraph index range.</summary>
    public int FirstParagraph { get; }
    public int LastParagraph { get; }

    /// <summary>Paragraph indices per cell; a cell may hold several.</summary>
    private readonly List<int>[,] _cells;

    /// <summary>The cell owning each grid position — itself, or the merge covering it.</summary>
    private readonly TableCellRef[,] _owners;

    public int RowCount { get; }
    public int ColumnCount { get; }

    /// <summary>
    /// How deeply the table is nested: 0 for one in the body, 1 for one in a
    /// cell of that, and so on. Its paragraphs carry it at this level.
    /// </summary>
    public int Depth { get; }

    /// <summary>The tables and cells this one sits inside, outermost first; empty at depth 0.</summary>
    public IReadOnlyList<TableLevel> Outer { get; }

    internal TableRegion(TableFormat format, int first, int last, List<int>[,] cells,
                         TableCellRef[,] owners, int rows, int columns,
                         int depth = 0, IReadOnlyList<TableLevel>? outer = null)
    {
        Depth = depth;
        Outer = outer ?? Array.Empty<TableLevel>();
        Format = format;
        FirstParagraph = first;
        LastParagraph = last;
        _cells = cells;
        _owners = owners;
        RowCount = rows;
        ColumnCount = columns;
    }

    /// <summary>
    /// The paragraphs anchored at a grid position. A position covered by a
    /// merge has none: they all live at the merged cell's top-left.
    /// </summary>
    public IReadOnlyList<int> Cell(int row, int column) =>
        row >= 0 && row < RowCount && column >= 0 && column < ColumnCount
            ? _cells[row, column]
            : Array.Empty<int>();

    /// <summary>The cell occupying a grid position, spans included, or null outside the grid.</summary>
    public TableCellRef? CellAt(int row, int column) =>
        row >= 0 && row < RowCount && column >= 0 && column < ColumnCount
            ? _owners[row, column]
            : null;

    /// <summary>Whether a position is the top-left of its cell, rather than covered by a merge.</summary>
    public bool IsAnchor(int row, int column) =>
        CellAt(row, column) is { } cell && cell.Row == row && cell.Column == column;

    /// <summary>Every cell once, in reading order — the order Tab visits them.</summary>
    public IEnumerable<TableCellRef> Cells()
    {
        for (var row = 0; row < RowCount; row++)
            for (var column = 0; column < ColumnCount; column++)
                if (IsAnchor(row, column)) yield return _owners[row, column];
    }

    /// <summary>
    /// The rows from <paramref name="firstRow"/> that a vertical merge ties
    /// together, as a count. A band is the smallest run of rows no merged cell
    /// crosses the edge of, so it is what has to be placed — and kept on one
    /// page — as a unit.
    /// </summary>
    public int BandFrom(int firstRow)
    {
        var last = firstRow;
        for (var row = firstRow; row <= last && row < RowCount; row++)
        {
            for (var column = 0; column < ColumnCount; column++)
                last = Math.Max(last, _owners[row, column].LastRow);
        }
        return Math.Min(last, RowCount - 1) - firstRow + 1;
    }

    /// <summary>
    /// Grows a rectangle until no merged cell straddles its edge, so it can be
    /// merged without cutting a merge in half. Bounds are inclusive.
    /// </summary>
    public (int Top, int Left, int Bottom, int Right) Enclose(
        int top, int left, int bottom, int right)
    {
        (top, bottom) = (Math.Min(top, bottom), Math.Max(top, bottom));
        (left, right) = (Math.Min(left, right), Math.Max(left, right));

        top = Math.Clamp(top, 0, RowCount - 1);
        bottom = Math.Clamp(bottom, 0, RowCount - 1);
        left = Math.Clamp(left, 0, ColumnCount - 1);
        right = Math.Clamp(right, 0, ColumnCount - 1);

        bool grew;
        do
        {
            grew = false;
            for (var row = top; row <= bottom; row++)
            {
                for (var column = left; column <= right; column++)
                {
                    var cell = _owners[row, column];
                    if (cell.Row < top) { top = cell.Row; grew = true; }
                    if (cell.Column < left) { left = cell.Column; grew = true; }
                    if (cell.LastRow > bottom) { bottom = cell.LastRow; grew = true; }
                    if (cell.LastColumn > right) { right = cell.LastColumn; grew = true; }
                }
            }
        } while (grew);

        return (top, left, bottom, right);
    }

    public bool Contains(int paragraphIndex) =>
        paragraphIndex >= FirstParagraph && paragraphIndex <= LastParagraph;

    /// <summary>Total width the table wants, in points.</summary>
    public double TotalWidth(double available) => ResolveWidths(available).Sum();

    public IReadOnlyList<double> ResolveWidths(double available) =>
        Format.ResolveWidths(available);
}

public static class TableRegions
{
    /// <summary>
    /// Groups consecutive paragraphs sharing a table id into regions. A change
    /// of id, or any paragraph outside a table, ends the current one — which is
    /// what keeps two adjacent tables separate.
    /// </summary>
    public static IReadOnlyList<TableRegion> FindAll(IReadOnlyList<Paragraph> paragraphs) =>
        FindAt(paragraphs, 0, paragraphs.Count - 1, 0);

    /// <summary>
    /// Every table, at every depth: the body's, then — table by table, cell by
    /// cell — those nested in their cells, outer before inner.
    /// </summary>
    public static IReadOnlyList<TableRegion> FindNested(IReadOnlyList<Paragraph> paragraphs)
    {
        var all = new List<TableRegion>();
        void Visit(TableRegion region)
        {
            all.Add(region);
            foreach (var inner in InnerTables(paragraphs, region)) Visit(inner);
        }
        foreach (var region in FindAll(paragraphs)) Visit(region);
        return all;
    }

    /// <summary>The tables nested directly in a table's cells, in document order.</summary>
    public static IReadOnlyList<TableRegion> InnerTables(IReadOnlyList<Paragraph> paragraphs, TableRegion region)
    {
        var inner = new List<TableRegion>();
        foreach (var cell in region.Cells())
        {
            var indices = region.Cell(cell.Row, cell.Column);
            if (indices.Count == 0) continue;
            inner.AddRange(FindAt(paragraphs, indices[0], indices[^1], region.Depth + 1));
        }
        return inner;
    }

    /// <summary>
    /// The tables at one depth among a run of paragraphs: consecutive
    /// paragraphs carrying the same table at that depth, as
    /// <see cref="FindAll"/> does for the body.
    /// </summary>
    private static IReadOnlyList<TableRegion> FindAt(IReadOnlyList<Paragraph> paragraphs, int from, int to, int depth)
    {
        var regions = new List<TableRegion>();

        var index = Math.Max(0, from);
        while (index <= to && index < paragraphs.Count)
        {
            var level = paragraphs[index].Format.TableLevelAt(depth);
            if (level == null) { index++; continue; }
            var table = level.Table;
            var outer = paragraphs[index].Format.TableLevels().Take(depth).ToArray();

            var first = index;
            while (index <= to && index < paragraphs.Count &&
                   paragraphs[index].Format.TableLevelAt(depth) is { } l &&
                   l.Table.Id == table.Id)
            {
                index++;
            }
            var last = index - 1;

            var rows = Math.Max(1, table.RowCount);
            var columns = Math.Max(1, table.ColumnCount);

            var cells = new List<int>[rows, columns];
            for (var r = 0; r < rows; r++)
                for (var c = 0; c < columns; c++)
                    cells[r, c] = new List<int>();

            // The span a cell asks for, taken from its first paragraph.
            var requested = new TableCellRef?[rows, columns];

            for (var p = first; p <= last; p++)
            {
                var reference = paragraphs[p].Format.TableLevelAt(depth)?.Cell;
                if (reference == null) continue;

                var row = Math.Clamp(reference.Row, 0, rows - 1);
                var column = Math.Clamp(reference.Column, 0, columns - 1);
                cells[row, column].Add(p);
                requested[row, column] ??= reference;
            }

            var owners = ResolveMerges(cells, requested, rows, columns);
            regions.Add(new TableRegion(table, first, last, cells, owners, rows, columns, depth, outer));
        }

        return regions;
    }

    /// <summary>
    /// Works out which cell owns each grid position, trusting the requested
    /// spans only as far as they are consistent.
    ///
    /// The operations never produce an overlapping or out-of-range merge, but a
    /// file can say anything, and a merge that disagrees with the grid must not
    /// lose text. So spans are clipped to the table and to what earlier cells
    /// already own, and the paragraphs of any cell that ends up covered move
    /// into the cell covering it — the text survives, merely relocated.
    /// </summary>
    private static TableCellRef[,] ResolveMerges(
        List<int>[,] cells, TableCellRef?[,] requested, int rows, int columns)
    {
        var owners = new TableCellRef[rows, columns];

        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                if (owners[row, column] is { } owner)
                {
                    // Covered by an earlier merge: hand any text over to it.
                    if (cells[row, column].Count > 0)
                    {
                        var into = cells[owner.Row, owner.Column];
                        into.AddRange(cells[row, column]);
                        into.Sort();
                        cells[row, column].Clear();
                    }
                    continue;
                }

                var wanted = requested[row, column];
                var rowSpan = Math.Clamp(wanted?.RowSpan ?? 1, 1, rows - row);
                var columnSpan = Math.Clamp(wanted?.ColumnSpan ?? 1, 1, columns - column);

                // Stop short of anything already owned. Reading order means
                // only rows below this one can hold an earlier claim further
                // along, and the first row is free up to the first claim.
                for (var c = column + 1; c < column + columnSpan; c++)
                {
                    if (owners[row, c] != null) { columnSpan = c - column; break; }
                }
                for (var r = row + 1; r < row + rowSpan; r++)
                {
                    var blocked = false;
                    for (var c = column; c < column + columnSpan; c++)
                        if (owners[r, c] != null) { blocked = true; break; }
                    if (blocked) { rowSpan = r - row; break; }
                }

                var cell = new TableCellRef
                {
                    Row = row,
                    Column = column,
                    RowSpan = rowSpan,
                    ColumnSpan = columnSpan,
                };

                for (var r = row; r < row + rowSpan; r++)
                    for (var c = column; c < column + columnSpan; c++)
                        owners[r, c] = cell;
            }
        }

        return owners;
    }

    /// <summary>The region containing a paragraph, or null — the first, which for a nested list is the outermost.</summary>
    public static TableRegion? At(IReadOnlyList<TableRegion> regions, int paragraphIndex)
    {
        foreach (var region in regions)
            if (region.Contains(paragraphIndex)) return region;
        return null;
    }

    /// <summary>The deepest region containing a paragraph, from a list of tables at every depth, or null.</summary>
    public static TableRegion? InnermostAt(IReadOnlyList<TableRegion> nested, int paragraphIndex)
    {
        TableRegion? found = null;
        foreach (var region in nested)
            if (region.Contains(paragraphIndex) && (found == null || region.Depth > found.Depth)) found = region;
        return found;
    }
}

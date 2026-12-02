using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// Building and reshaping tables.
///
/// Every operation is expressed as a fragment replacing a span of paragraphs,
/// so the caller can push it through the undo stack exactly like a typing edit —
/// tables need no undo machinery of their own.
/// </summary>
public static class TableOperations
{
    /// <summary>An id not already used by a table in this document.</summary>
    public static int NextTableId(TextDocument document)
    {
        // Every table at every depth, so a nested one never shares an id.
        var highest = 0;
        foreach (var paragraph in document.Paragraphs)
            foreach (var level in paragraph.Format.TableLevels())
                if (level.Table.Id > highest) highest = level.Table.Id;
        return highest + 1;
    }

    /// <summary>
    /// A fragment holding an empty table, wrapped in an empty paragraph at each
    /// end.
    ///
    /// The trailing one gives the caret somewhere to land after the table —
    /// without it a table at the end of a document cannot be escaped. The
    /// leading one is what the destination paragraph merges with on insert, so
    /// the first cell keeps its table tagging; where the table lands at the very
    /// start of a document it survives as the paragraph before it, which is
    /// equally necessary.
    /// </summary>
    public static DocumentFragment BuildTable(
        int id, int rows, int columns,
        CharacterFormat? textFormat = null,
        TableFormat? template = null)
    {
        rows = Math.Clamp(rows, 1, MaxRows);
        columns = Math.Clamp(columns, 1, MaxColumns);

        var format = (template ?? new TableFormat()) with
        {
            Id = id,
            RowCount = rows,
            ColumnCount = columns,
            ColumnWidths = Array.Empty<double>(),   // distributed evenly on layout
        };

        var paragraphs = new List<Paragraph>
        {
            // Absorbed by the paragraph the table is inserted into.
            new(Array.Empty<Run>(), ParagraphFormat.Default),
        };

        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                paragraphs.Add(new Paragraph(
                    Array.Empty<Run>(),
                    new ParagraphFormat
                    {
                        Table = format,
                        Cell = new TableCellRef { Row = row, Column = column },
                    }));
            }
        }

        // The paragraph after the table.
        paragraphs.Add(new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default));

        return new DocumentFragment(paragraphs);
    }

    public const int MaxRows = 200;
    public const int MaxColumns = 30;

    // ----------------------------------------
    // The cell list structural edits work on
    // ----------------------------------------

    /// <summary>One cell, decoded from its paragraphs, while a table is reshaped.</summary>
    private sealed class GridCell
    {
        public int Row, Column, RowSpan = 1, ColumnSpan = 1;
        public List<Paragraph> Content = new();

        public int LastRow => Row + RowSpan - 1;
        public int LastColumn => Column + ColumnSpan - 1;

        public bool IsEmpty => Content.All(p => p.Length == 0);
    }

    /// <summary>
    /// A table as a list of cells plus its dimensions. Every structural edit is
    /// arithmetic on rows, columns and spans here, and <see cref="Encode"/> turns
    /// the result back into tagged paragraphs.
    /// </summary>
    private sealed class Grid
    {
        public TableFormat Format = new();
        public int Rows, Columns;

        /// <summary>The tables this one is nested in, outermost first, and so its depth.</summary>
        public IReadOnlyList<TableLevel> Outer = Array.Empty<TableLevel>();

        /// <summary>Concrete widths in points, or null to distribute evenly.</summary>
        public List<double>? Widths;

        /// <summary>Each row's height rule (<see cref="TableFormat.RowHeights"/>), one per row; null for all auto.</summary>
        public List<double>? Heights;

        /// <summary>A new row at <paramref name="at"/> takes the rule of the row it was made from, as Word's do.</summary>
        public void InsertHeight(int at, int from)
        {
            if (Heights == null) return;
            Heights.Insert(Math.Clamp(at, 0, Heights.Count), from >= 0 && from < Heights.Count ? Heights[from] : 0);
        }

        public List<GridCell> Cells = new();

        public GridCell? At(int row, int column) =>
            Cells.FirstOrDefault(c => row >= c.Row && row <= c.LastRow &&
                                      column >= c.Column && column <= c.LastColumn);
    }

    private static Grid Decode(TableRegion region, IReadOnlyList<Paragraph> paragraphs)
    {
        var grid = new Grid
        {
            Format = region.Format,
            Outer = region.Outer,
            Rows = region.RowCount,
            Columns = region.ColumnCount,
            Widths = region.Format.ColumnWidths.Count == region.ColumnCount &&
                     region.Format.ColumnWidths.All(w => w > 0)
                ? region.Format.ColumnWidths.ToList()
                : null,
            Heights = region.Format.RowHeights.Any(h => h != 0)
                ? Enumerable.Range(0, region.RowCount).Select(region.Format.RowHeightOf).ToList()
                : null,
        };

        foreach (var cell in region.Cells())
        {
            grid.Cells.Add(new GridCell
            {
                Row = cell.Row,
                Column = cell.Column,
                RowSpan = cell.RowSpan,
                ColumnSpan = cell.ColumnSpan,
                Content = region.Cell(cell.Row, cell.Column).Select(i => paragraphs[i]).ToList(),
            });
        }

        return grid;
    }

    /// <summary>
    /// Writes a grid back as paragraphs, re-tagging every one so rows, columns
    /// and spans stay consistent with the new dimensions. A position no cell
    /// covers gets an empty cell, so the grid is always whole.
    /// </summary>
    private static DocumentFragment Encode(Grid grid)
    {
        var format = grid.Format with
        {
            RowCount = grid.Rows,
            ColumnCount = grid.Columns,
            ColumnWidths = grid.Widths?.ToArray() ?? Array.Empty<double>(),
            RowHeights = grid.Heights is { } heights && heights.Any(h => h != 0)
                ? heights.Take(grid.Rows).ToArray()
                : Array.Empty<double>(),
        };

        for (var row = 0; row < grid.Rows; row++)
            for (var column = 0; column < grid.Columns; column++)
                if (grid.At(row, column) == null)
                    grid.Cells.Add(new GridCell { Row = row, Column = column });

        var rebuilt = new List<Paragraph>();

        var depth = grid.Outer.Count;

        foreach (var cell in grid.Cells.OrderBy(c => c.Row).ThenBy(c => c.Column))
        {
            // This table's level, under whatever it is nested in.
            var here = new TableLevel(format, new TableCellRef
            {
                Row = cell.Row,
                Column = cell.Column,
                RowSpan = cell.RowSpan,
                ColumnSpan = cell.ColumnSpan,
            });
            var levels = grid.Outer.Append(here).ToArray();
            var cellFormat = new ParagraphFormat().WithTableLevels(levels);

            if (cell.Content.Count == 0)
            {
                rebuilt.Add(new Paragraph(Array.Empty<Run>(), cellFormat));
                continue;
            }

            // Carry the old cell's content over — and any table nested in it,
            // whose own levels lie below this one's.
            foreach (var original in cell.Content)
            {
                var inner = original.Format.TableLevels().Skip(depth + 1);
                rebuilt.Add(new Paragraph(original.Runs, new ParagraphFormat
                {
                    Alignment = original.Format.Alignment,
                    StyleName = original.Format.StyleName,
                }.WithTableLevels(levels.Concat(inner).ToArray())));
            }
        }

        return Authoritative(rebuilt);
    }

    /// <summary>
    /// A fragment whose paragraph formats must win over the ones it replaces.
    ///
    /// A table that reshapes down to a single paragraph — one cell left, or a
    /// one-cell table re-formatted — would otherwise be inserted the way typed
    /// text is, keeping the destination's format: the old table's dimensions.
    /// </summary>
    private static DocumentFragment Authoritative(List<Paragraph> paragraphs) =>
        new(paragraphs) { FormatIsAuthoritative = true };

    /// <summary>
    /// Opens a new grid line before <paramref name="at"/> (a row when
    /// <paramref name="rows"/>, otherwise a column). Cells after it move along;
    /// a merged cell straddling it grows to span the new line, as in Word.
    /// </summary>
    private static void OpenLine(Grid grid, int at, bool rows)
    {
        foreach (var cell in grid.Cells)
        {
            var start = rows ? cell.Row : cell.Column;
            var last = rows ? cell.LastRow : cell.LastColumn;

            if (start >= at)
            {
                if (rows) cell.Row++; else cell.Column++;
            }
            else if (last >= at)
            {
                if (rows) cell.RowSpan++; else cell.ColumnSpan++;
            }
        }

        if (rows) { grid.InsertHeight(at, at > 0 ? at - 1 : 0); grid.Rows++; } else grid.Columns++;
    }

    /// <summary>
    /// Divides grid line <paramref name="line"/> in two. Unlike
    /// <see cref="OpenLine"/>, which adds a line between two others, every cell
    /// covering this one grows — including one that ends on it.
    /// </summary>
    private static void DivideLine(Grid grid, int line, bool rows)
    {
        foreach (var cell in grid.Cells)
        {
            var start = rows ? cell.Row : cell.Column;
            var last = rows ? cell.LastRow : cell.LastColumn;

            if (start > line)
            {
                if (rows) cell.Row++; else cell.Column++;
            }
            else if (last >= line)
            {
                if (rows) cell.RowSpan++; else cell.ColumnSpan++;
            }
        }

        if (rows) { grid.InsertHeight(line + 1, line); grid.Rows++; } else grid.Columns++;
    }

    /// <summary>
    /// Removes <paramref name="count"/> grid lines from <paramref name="first"/>.
    /// A cell wholly inside them goes; a merged cell reaching beyond them just
    /// loses those lines from its span, and keeps its content.
    /// </summary>
    private static void RemoveLines(Grid grid, int first, int count, bool rows)
    {
        var end = first + count;   // exclusive

        foreach (var cell in grid.Cells.ToList())
        {
            var start = rows ? cell.Row : cell.Column;
            var span = rows ? cell.RowSpan : cell.ColumnSpan;

            var overlap = Math.Max(0, Math.Min(start + span, end) - Math.Max(start, first));
            var newSpan = span - overlap;

            if (newSpan <= 0)
            {
                grid.Cells.Remove(cell);
                continue;
            }

            var newStart = start < first ? start : start >= end ? start - count : first;

            if (rows) { cell.Row = newStart; cell.RowSpan = newSpan; }
            else { cell.Column = newStart; cell.ColumnSpan = newSpan; }
        }

        if (rows && grid.Heights != null)
            grid.Heights.RemoveRange(Math.Min(first, grid.Heights.Count), Math.Max(0, Math.Min(count, grid.Heights.Count - first)));
        if (rows) grid.Rows -= count; else grid.Columns -= count;
    }

    // ----------------------------------------
    // Rows and columns
    // ----------------------------------------

    public static DocumentFragment InsertRow(
        TableRegion region, IReadOnlyList<Paragraph> paragraphs, int atRow)
    {
        var grid = Decode(region, paragraphs);
        OpenLine(grid, Math.Clamp(atRow, 0, region.RowCount), rows: true);
        return Encode(grid);   // the new row's free positions fill with empty cells
    }

    /// <summary>Deletes <paramref name="count"/> rows; deleting them all removes the table.</summary>
    /// <summary>
    /// The table's rows sorted (Phase 49), each by its cells' words in the
    /// key columns; header rows stay at the top. Null when a cell spans rows,
    /// which cannot be sorted, as Word says too.
    /// </summary>
    public static DocumentFragment? SortRows(TableRegion region, IReadOnlyList<Paragraph> paragraphs, SortOptions options, int headerRows)
    {
        var grid = Decode(region, paragraphs);
        if (grid.Cells.Any(c => c.RowSpan > 1)) return null;
        var head = Math.Clamp(headerRows, 0, grid.Rows);
        string Words(GridCell? cell) => cell == null ? "" :
            string.Join(" ", cell.Content.Select(p => p.Text.Replace(Run.ObjectReplacementText, "").Trim())).Trim();
        var rows = Enumerable.Range(head, grid.Rows - head)
            .Select(r => (IReadOnlyList<string>)Enumerable.Range(0, grid.Columns).Select(c => grid.Cells.FirstOrDefault(x => x.Row == r && x.Column == c) is { } cell ? Words(cell) : "").ToList())
            .ToList();
        var order = Sorting.Order(rows, options);
        var moved = new Dictionary<int, int>();   // old row -> new row
        for (var i = 0; i < order.Count; i++) moved[head + order[i]] = head + i;
        foreach (var cell in grid.Cells)
            if (moved.TryGetValue(cell.Row, out var to)) cell.Row = to;
        if (grid.Heights is { } heights)
        {
            var sorted = heights.ToList();
            foreach (var (from, to) in moved)
                if (from < heights.Count && to < sorted.Count) sorted[to] = heights[from];
            grid.Heights = sorted;
        }
        return Encode(grid);
    }

    public static DocumentFragment DeleteRow(
        TableRegion region, IReadOnlyList<Paragraph> paragraphs, int atRow, int count = 1)
    {
        atRow = Math.Clamp(atRow, 0, region.RowCount - 1);
        count = Math.Clamp(count, 1, region.RowCount - atRow);
        if (count >= region.RowCount) return BuildEmptyParagraph(region.Outer);

        var grid = Decode(region, paragraphs);
        RemoveLines(grid, atRow, count, rows: true);
        return Encode(grid);
    }

    public static DocumentFragment InsertColumn(
        TableRegion region, IReadOnlyList<Paragraph> paragraphs, int atColumn)
    {
        var grid = Decode(region, paragraphs);
        OpenLine(grid, Math.Clamp(atColumn, 0, region.ColumnCount), rows: false);

        // Widths are redistributed rather than guessed at.
        grid.Widths = null;
        return Encode(grid);
    }

    /// <summary>Deletes <paramref name="count"/> columns; deleting them all removes the table.</summary>
    public static DocumentFragment DeleteColumn(
        TableRegion region, IReadOnlyList<Paragraph> paragraphs, int atColumn, int count = 1)
    {
        atColumn = Math.Clamp(atColumn, 0, region.ColumnCount - 1);
        count = Math.Clamp(count, 1, region.ColumnCount - atColumn);
        if (count >= region.ColumnCount) return BuildEmptyParagraph(region.Outer);

        var grid = Decode(region, paragraphs);
        RemoveLines(grid, atColumn, count, rows: false);
        grid.Widths = null;
        return Encode(grid);
    }

    // ----------------------------------------
    // Merging and splitting
    // ----------------------------------------

    /// <summary>
    /// Merges a rectangle of cells into one, widening it first so it does not
    /// cut through an existing merge. Bounds are inclusive grid positions.
    ///
    /// Every non-empty cell's paragraphs are kept, in reading order, as Word
    /// does: merging should never be the way text gets lost. Returns null when
    /// the rectangle is a single cell, since there is nothing to merge.
    /// </summary>
    public static DocumentFragment? MergeCells(
        TableRegion region, IReadOnlyList<Paragraph> paragraphs,
        int top, int left, int bottom, int right)
    {
        (top, left, bottom, right) = region.Enclose(top, left, bottom, right);

        var grid = Decode(region, paragraphs);
        var inside = grid.Cells
            .Where(c => c.Row >= top && c.LastRow <= bottom &&
                        c.Column >= left && c.LastColumn <= right)
            .OrderBy(c => c.Row).ThenBy(c => c.Column)
            .ToList();

        if (inside.Count <= 1) return null;

        var content = inside.Where(c => !c.IsEmpty).SelectMany(c => c.Content).ToList();

        foreach (var cell in inside) grid.Cells.Remove(cell);

        grid.Cells.Add(new GridCell
        {
            Row = top,
            Column = left,
            RowSpan = bottom - top + 1,
            ColumnSpan = right - left + 1,
            Content = content,
        });

        return Encode(grid);
    }

    /// <summary>
    /// Whether a cell can be split into <paramref name="rows"/> × <paramref name="columns"/>.
    ///
    /// Word's rule: along each axis the cell's span and the requested count must
    /// divide one into the other. A merged cell three rows tall can come apart
    /// into three rows, or stay one, but not into two — there is no grid line
    /// for the halfway mark. Going the other way, a plain cell can be split into
    /// any count, because new grid lines are opened for it.
    /// </summary>
    public static bool CanSplit(TableRegion region, TableCellRef cell, int rows, int columns)
    {
        if (rows < 1 || columns < 1 || rows * columns == 1) return false;

        static bool Divides(int span, int count) => span % count == 0 || count % span == 0;
        if (!Divides(cell.RowSpan, rows) || !Divides(cell.ColumnSpan, columns)) return false;

        var addedRows = rows > cell.RowSpan ? rows - cell.RowSpan : 0;
        var addedColumns = columns > cell.ColumnSpan ? columns - cell.ColumnSpan : 0;

        return region.RowCount + addedRows <= MaxRows &&
               region.ColumnCount + addedColumns <= MaxColumns;
    }

    /// <summary>
    /// Splits one cell into <paramref name="rows"/> × <paramref name="columns"/>,
    /// keeping its content in the first of them. Returns null when
    /// <see cref="CanSplit"/> says no.
    ///
    /// Where the cell spans enough grid lines already, this only re-partitions
    /// the merge. Where it does not, each grid line it covers is divided into
    /// several, and every other cell crossing those lines widens to cover them
    /// — so the rest of the table looks exactly as it did. A divided column's
    /// width is shared out evenly, which is why <paramref name="available"/>
    /// (the text width in points) is needed: widths that were only ever implied
    /// have to become concrete before one column can be narrower than another.
    /// </summary>
    public static DocumentFragment? SplitCell(
        TableRegion region, IReadOnlyList<Paragraph> paragraphs,
        TableCellRef cell, int rows, int columns, double available)
    {
        if (!CanSplit(region, cell, rows, columns)) return null;

        var grid = Decode(region, paragraphs);
        var target = grid.At(cell.Row, cell.Column);
        if (target == null) return null;

        // Columns: divide each grid column under the cell into enough parts.
        if (columns > target.ColumnSpan)
        {
            var parts = columns / target.ColumnSpan;
            var widths = grid.Widths ?? region.Format.ResolveWidths(available).ToList();

            // Right to left, so the indices still to visit do not move.
            for (var column = target.LastColumn; column >= target.Column; column--)
            {
                var share = widths[column] / parts;
                widths[column] = share;

                for (var added = 1; added < parts; added++)
                {
                    DivideLine(grid, column, rows: false);
                    widths.Insert(column + 1, share);
                }
            }

            grid.Widths = widths;
        }

        // Rows have no stored heights, so dividing one is only a count.
        if (rows > target.RowSpan)
        {
            var parts = rows / target.RowSpan;

            for (var row = target.LastRow; row >= target.Row; row--)
            {
                for (var added = 1; added < parts; added++)
                    DivideLine(grid, row, rows: true);
            }
        }

        // The cell now spans a multiple of what was asked for: partition it.
        var rowStep = target.RowSpan / rows;
        var columnStep = target.ColumnSpan / columns;

        grid.Cells.Remove(target);

        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                grid.Cells.Add(new GridCell
                {
                    Row = target.Row + r * rowStep,
                    Column = target.Column + c * columnStep,
                    RowSpan = rowStep,
                    ColumnSpan = columnStep,
                    Content = r == 0 && c == 0 ? target.Content : new List<Paragraph>(),
                });
            }
        }

        return Encode(grid);
    }

    /// <summary>
    /// Deleting the last row or column removes the table entirely: one plain
    /// paragraph, whose formatting must override the table cell it replaces —
    /// still in the cell the table was nested in, if it was.
    /// </summary>
    private static DocumentFragment BuildEmptyParagraph(IReadOnlyList<TableLevel> outer) =>
        new(new[] { new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default.WithTableLevels(outer)) })
        {
            FormatIsAuthoritative = true,
        };

    /// <summary>
    /// A table built by <see cref="BuildTable"/>, moved inside the cell a
    /// paragraph is in: its own paragraphs nested a level below that cell, and
    /// the empty paragraphs around it left in the cell itself.
    /// </summary>
    public static DocumentFragment NestIn(DocumentFragment table, ParagraphFormat host)
    {
        var outer = host.TableLevels();
        if (outer.Count == 0) return table;

        return new DocumentFragment(table.Paragraphs.Select(p => p.WithFormat(
            p.Format.WithTableLevels(outer.Concat(p.Format.TableLevels()).ToArray()))).ToList());
    }

    /// <summary>Re-tags a table's paragraphs with an updated table-wide format.</summary>
    public static DocumentFragment WithFormat(
        TableRegion region, IReadOnlyList<Paragraph> paragraphs, TableFormat format)
    {
        var rebuilt = new List<Paragraph>();

        for (var index = region.FirstParagraph; index <= region.LastParagraph; index++)
        {
            // This table's level only: the tables it is nested in, and any
            // nested in it, keep theirs.
            var paragraph = paragraphs[index];
            var levels = paragraph.Format.TableLevels().ToArray();
            if (region.Depth < levels.Length) levels[region.Depth] = levels[region.Depth] with { Table = format };
            rebuilt.Add(new Paragraph(paragraph.Runs, paragraph.Format.WithTableLevels(levels)));
        }

        return Authoritative(rebuilt);
    }
}

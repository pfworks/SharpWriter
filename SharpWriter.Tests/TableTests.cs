using SharpWriter.Model;

namespace SharpWriter.Tests;

public class TableTests
{
    /// <summary>A document with a rows x columns table whose cells are numbered.</summary>
    private static TextDocument WithTable(int rows, int columns, string lead = "before")
    {
        var doc = TextDocument.FromText(lead);
        var fragment = TableOperations.BuildTable(1, rows, columns);
        doc.Insert(doc.Length, fragment);

        // Label each cell so moves are traceable.
        var region = doc.Tables()[0];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                var index = region.Cell(r, c)[0];
                var at = doc.StartOfParagraph(index);
                doc.Replace(at, 0, DocumentFragment.FromText($"r{r}c{c}"));
            }
        }
        return doc;
    }

    private static string Grid(TextDocument doc)
    {
        var region = doc.Tables()[0];
        var rows = new List<string>();

        for (var r = 0; r < region.RowCount; r++)
        {
            var cells = new List<string>();
            for (var c = 0; c < region.ColumnCount; c++)
            {
                // A covered position points at its owner: up, or left.
                if (!region.IsAnchor(r, c))
                {
                    cells.Add(region.CellAt(r, c)!.Row < r ? "^" : "<");
                    continue;
                }

                var text = string.Join("+", region.Cell(r, c).Select(i => doc.Paragraphs[i].Text));
                cells.Add(text.Length == 0 ? "-" : text);
            }
            rows.Add(string.Join(",", cells));
        }
        return string.Join(" | ", rows);
    }

    // ========================================
    // Building
    // ========================================

    [Fact]
    public void BuildingATableMakesOneParagraphPerCellWrappedInEmptyOnes()
    {
        var fragment = TableOperations.BuildTable(1, 2, 3);
        Assert.Equal(1 + 2 * 3 + 1, fragment.Paragraphs.Count);
    }

    [Fact]
    public void TheWrappingParagraphsAreOutsideTheTable()
    {
        var fragment = TableOperations.BuildTable(1, 2, 2);
        Assert.False(fragment.Paragraphs[0].Format.InTable);
        Assert.False(fragment.Paragraphs[^1].Format.InTable);
    }

    [Fact]
    public void CellsAreTaggedRowMajor()
    {
        var fragment = TableOperations.BuildTable(1, 2, 3);

        Assert.Equal(new TableCellRef { Row = 0, Column = 0 }, fragment.Paragraphs[1].Format.Cell);
        Assert.Equal(new TableCellRef { Row = 0, Column = 2 }, fragment.Paragraphs[3].Format.Cell);
        Assert.Equal(new TableCellRef { Row = 1, Column = 0 }, fragment.Paragraphs[4].Format.Cell);
    }

    [Fact]
    public void ARegionIsRecoveredFromTheTagging()
    {
        var doc = WithTable(2, 2);
        var tables = doc.Tables();

        Assert.Single(tables);
        Assert.Equal(2, tables[0].RowCount);
        Assert.Equal(2, tables[0].ColumnCount);
        Assert.Equal("r0c0,r0c1 | r1c0,r1c1", Grid(doc));
    }

    [Fact]
    public void TwoAdjacentTablesStaySeparate()
    {
        var doc = TextDocument.FromText("x");
        doc.Insert(doc.Length, TableOperations.BuildTable(1, 1, 1));
        doc.Insert(doc.Length, TableOperations.BuildTable(2, 1, 1));

        Assert.Equal(2, doc.Tables().Count);
    }

    [Fact]
    public void TableTextIsPartOfTheDocumentText()
    {
        var doc = WithTable(1, 2);

        // Offsets still index GetText(), which is what lets Find and the word
        // counter reach inside cells with no special handling.
        Assert.Contains("r0c0", doc.GetText());
        Assert.Contains("r0c1", doc.GetText());
        Assert.Equal(doc.GetText().Length, doc.Length);
    }

    [Fact]
    public void FindingATableByOffset()
    {
        var doc = WithTable(2, 2);
        var region = doc.Tables()[0];
        var (start, _) = doc.SpanOf(region);

        Assert.NotNull(doc.TableAt(start));
        Assert.Null(doc.TableAt(0));       // the lead paragraph is outside
    }

    // ========================================
    // Rows
    // ========================================

    [Fact]
    public void InsertingARowInTheMiddleShiftsTheRestDown()
    {
        var doc = WithTable(2, 2);
        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);

        doc.Replace(start, length, TableOperations.InsertRow(region, doc.Paragraphs, 1));

        Assert.Equal("r0c0,r0c1 | -,- | r1c0,r1c1", Grid(doc));
        Assert.Equal(3, doc.Tables()[0].RowCount);
    }

    [Fact]
    public void InsertingARowAtTheEndAppendsIt()
    {
        var doc = WithTable(2, 2);
        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);

        doc.Replace(start, length, TableOperations.InsertRow(region, doc.Paragraphs, 2));

        Assert.Equal("r0c0,r0c1 | r1c0,r1c1 | -,-", Grid(doc));
    }

    [Fact]
    public void DeletingARowRemovesItsCells()
    {
        var doc = WithTable(3, 2);
        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);

        doc.Replace(start, length, TableOperations.DeleteRow(region, doc.Paragraphs, 1));

        Assert.Equal("r0c0,r0c1 | r2c0,r2c1", Grid(doc));
        Assert.Equal(2, doc.Tables()[0].RowCount);
    }

    [Fact]
    public void DeletingTheLastRowRemovesTheTable()
    {
        var doc = WithTable(1, 2);
        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);

        doc.Replace(start, length, TableOperations.DeleteRow(region, doc.Paragraphs, 0));

        Assert.Empty(doc.Tables());
    }

    // ========================================
    // Columns
    // ========================================

    [Fact]
    public void InsertingAColumnShiftsTheRestRight()
    {
        var doc = WithTable(2, 2);
        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);

        doc.Replace(start, length, TableOperations.InsertColumn(region, doc.Paragraphs, 1));

        Assert.Equal("r0c0,-,r0c1 | r1c0,-,r1c1", Grid(doc));
        Assert.Equal(3, doc.Tables()[0].ColumnCount);
    }

    [Fact]
    public void DeletingAColumnRemovesItFromEveryRow()
    {
        var doc = WithTable(2, 3);
        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);

        doc.Replace(start, length, TableOperations.DeleteColumn(region, doc.Paragraphs, 1));

        Assert.Equal("r0c0,r0c2 | r1c0,r1c2", Grid(doc));
    }

    [Fact]
    public void DeletingTheLastColumnRemovesTheTable()
    {
        var doc = WithTable(2, 1);
        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);

        doc.Replace(start, length, TableOperations.DeleteColumn(region, doc.Paragraphs, 0));

        Assert.Empty(doc.Tables());
    }

    // ========================================
    // Structural edits are ordinary undoable edits
    // ========================================

    [Fact]
    public void InsertingARowIsUndoable()
    {
        var doc = WithTable(2, 2);
        var stack = new UndoStack { CoalesceWindow = TimeSpan.Zero };

        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);
        var before = Grid(doc);

        stack.Apply(doc, start, length,
            TableOperations.InsertRow(region, doc.Paragraphs, 1), caretBefore: start);

        Assert.Equal(3, doc.Tables()[0].RowCount);

        stack.Undo(doc);

        Assert.Equal(2, doc.Tables()[0].RowCount);
        Assert.Equal(before, Grid(doc));
    }

    [Fact]
    public void CellContentSurvivesAStructuralEdit()
    {
        var doc = WithTable(2, 2);
        var region = doc.Tables()[0];

        // Bold the first cell, then insert a column before it.
        var cellStart = doc.StartOfParagraph(region.Cell(0, 0)[0]);
        doc.MapCharacterFormat(cellStart, 4, f => f.WithBold(true));

        region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);
        doc.Replace(start, length, TableOperations.InsertColumn(region, doc.Paragraphs, 0));

        var moved = doc.Tables()[0].Cell(0, 1)[0];
        Assert.Equal("r0c0", doc.Paragraphs[moved].Text);
        Assert.True(doc.Paragraphs[moved].Runs[0].Format.Bold);
    }

    // ========================================
    // Column widths
    // ========================================

    [Fact]
    public void WidthsAreDistributedEvenlyWhenUnset()
    {
        var format = new TableFormat { ColumnCount = 4 };
        var widths = format.ResolveWidths(400);

        Assert.Equal(4, widths.Count);
        Assert.All(widths, w => Assert.Equal(100, w, 3));
    }

    [Fact]
    public void ResizingAColumnTakesFromItsNeighbour()
    {
        var format = new TableFormat { ColumnCount = 2 };
        var resized = format.WithColumnWidth(0, 300, available: 400);
        var widths = resized.ResolveWidths(400);

        Assert.Equal(300, widths[0], 3);
        Assert.Equal(100, widths[1], 3);
        Assert.Equal(400, widths.Sum(), 3);   // the total is preserved
    }

    [Fact]
    public void AColumnCannotBeSqueezedBelowAUsableWidth()
    {
        var format = new TableFormat { ColumnCount = 2 };
        var resized = format.WithColumnWidth(0, 395, available: 400);
        var widths = resized.ResolveWidths(400);

        Assert.True(widths[1] >= 18);
        Assert.Equal(400, widths.Sum(), 3);
    }

    // ========================================
    // Persistence
    // ========================================

    [Fact]
    public void ATableRoundTripsThroughTheNativeFormat()
    {
        var doc = WithTable(2, 3);
        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(doc));

        Assert.Single(reloaded.Tables());
        Assert.Equal(2, reloaded.Tables()[0].RowCount);
        Assert.Equal(3, reloaded.Tables()[0].ColumnCount);
        Assert.Equal(Grid(doc), Grid(reloaded));
    }

    [Fact]
    public void TableGeometryRoundTrips()
    {
        var doc = WithTable(2, 2);
        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);

        var styled = region.Format with
        {
            HeaderRow = true,
            HeaderShading = "#DDEEFF",
            BorderColor = "#FF0000",
            BorderWidth = 2,
            CellPadding = 9,
            ColumnWidths = new[] { 150.0, 250.0 },
        };
        doc.Replace(start, length, TableOperations.WithFormat(region, doc.Paragraphs, styled));

        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(doc));
        var format = reloaded.Tables()[0].Format;

        Assert.True(format.HeaderRow);
        Assert.Equal("#DDEEFF", format.HeaderShading);
        Assert.Equal("#FF0000", format.BorderColor);
        Assert.Equal(2, format.BorderWidth);
        Assert.Equal(9, format.CellPadding);
        Assert.Equal(new[] { 150.0, 250.0 }, format.ColumnWidths);
    }

    [Fact]
    public void TurningBordersOffSurvivesASave()
    {
        var doc = WithTable(2, 2);
        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);

        doc.Replace(start, length, TableOperations.WithFormat(
            region, doc.Paragraphs, region.Format with { BorderWidth = 0 }));

        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(doc));

        // Zero is a meaningful value here, not "unset".
        Assert.Equal(0, reloaded.Tables()[0].Format.BorderWidth);
    }

    // ========================================
    // Merging
    // ========================================

    /// <summary>Runs one structural edit against the document's only table.</summary>
    private static void Reshape(TextDocument doc,
        Func<TableRegion, IReadOnlyList<Paragraph>, DocumentFragment?> edit)
    {
        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);
        var fragment = edit(region, doc.Paragraphs);
        Assert.NotNull(fragment);
        doc.Replace(start, length, fragment!);
    }

    private static void Merge(TextDocument doc, int top, int left, int bottom, int right) =>
        Reshape(doc, (region, paragraphs) =>
            TableOperations.MergeCells(region, paragraphs, top, left, bottom, right));

    private static void Split(TextDocument doc, int row, int column, int rows, int columns) =>
        Reshape(doc, (region, paragraphs) =>
            TableOperations.SplitCell(region, paragraphs, region.CellAt(row, column)!,
                                      rows, columns, available: 400));

    [Fact]
    public void MergingAcrossARowKeepsBothCellsText()
    {
        var doc = WithTable(2, 2);
        Merge(doc, 0, 0, 0, 1);

        Assert.Equal("r0c0+r0c1,< | r1c0,r1c1", Grid(doc));
        Assert.Equal(new TableCellRef { Row = 0, Column = 0, ColumnSpan = 2 },
                     doc.Tables()[0].CellAt(0, 1));
    }

    [Fact]
    public void MergingDownAColumn()
    {
        var doc = WithTable(2, 2);
        Merge(doc, 0, 1, 1, 1);

        Assert.Equal("r0c0,r0c1+r1c1 | r1c0,^", Grid(doc));
    }

    [Fact]
    public void ACoveredPositionHoldsNoText()
    {
        var doc = WithTable(2, 2);
        Merge(doc, 0, 0, 1, 1);

        var region = doc.Tables()[0];
        Assert.Empty(region.Cell(0, 1));
        Assert.Empty(region.Cell(1, 0));
        Assert.Empty(region.Cell(1, 1));

        // No hidden paragraphs: the offsets still index the plain text.
        Assert.Equal(doc.GetText().Length, doc.Length);
        Assert.Single(region.Cells());
    }

    [Fact]
    public void EmptyCellsAddNoBlankLinesToAMerge()
    {
        var doc = WithTable(1, 3);
        var region = doc.Tables()[0];
        var middle = doc.StartOfParagraph(region.Cell(0, 1)[0]);
        doc.Replace(middle, 4, DocumentFragment.Empty);

        Merge(doc, 0, 0, 0, 2);

        Assert.Equal("r0c0+r0c2,<,<", Grid(doc));
    }

    [Fact]
    public void MergingASingleCellDoesNothing()
    {
        var doc = WithTable(2, 2);
        var region = doc.Tables()[0];

        Assert.Null(TableOperations.MergeCells(region, doc.Paragraphs, 1, 1, 1, 1));
    }

    [Fact]
    public void AMergeIsWidenedRatherThanCutInHalf()
    {
        var doc = WithTable(3, 3);
        Merge(doc, 0, 1, 1, 1);                 // a tall cell in the middle column

        // Asking for the top row only must take the whole tall cell with it.
        Merge(doc, 0, 0, 0, 1);

        Assert.Equal("r0c0+r0c1+r1c1+r1c0,<,r0c2 | ^,^,r1c2 | r2c0,r2c1,r2c2", Grid(doc));
    }

    [Fact]
    public void MergeSelectionCornersCanComeInAnyOrder()
    {
        var doc = WithTable(2, 2);
        Merge(doc, 1, 1, 0, 0);

        Assert.Equal("r0c0+r0c1+r1c0+r1c1,< | ^,^", Grid(doc));
    }

    [Fact]
    public void AMergeRoundTripsThroughTheNativeFormat()
    {
        var doc = WithTable(3, 3);
        Merge(doc, 0, 0, 1, 1);

        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(doc));

        Assert.Equal(Grid(doc), Grid(reloaded));
        Assert.Equal(new TableCellRef { Row = 0, Column = 0, RowSpan = 2, ColumnSpan = 2 },
                     reloaded.Tables()[0].CellAt(1, 1));
    }

    [Fact]
    public void AMergeIsUndoable()
    {
        var doc = WithTable(2, 2);
        var stack = new UndoStack { CoalesceWindow = TimeSpan.Zero };
        var before = Grid(doc);

        var region = doc.Tables()[0];
        var (start, length) = doc.SpanOf(region);
        stack.Apply(doc, start, length,
            TableOperations.MergeCells(region, doc.Paragraphs, 0, 0, 1, 1)!, caretBefore: start);

        Assert.NotEqual(before, Grid(doc));

        stack.Undo(doc);

        Assert.Equal(before, Grid(doc));
    }

    // ========================================
    // Rows and columns through a merge
    // ========================================

    [Fact]
    public void InsertingARowThroughATallCellGrowsIt()
    {
        var doc = WithTable(2, 2);
        Merge(doc, 0, 0, 1, 0);

        Reshape(doc, (region, paragraphs) => TableOperations.InsertRow(region, paragraphs, 1));

        Assert.Equal("r0c0+r1c0,r0c1 | ^,- | ^,r1c1", Grid(doc));
    }

    [Fact]
    public void InsertingARowAtTheEdgeOfATallCellLeavesItAlone()
    {
        var doc = WithTable(2, 2);
        Merge(doc, 0, 0, 1, 0);

        Reshape(doc, (region, paragraphs) => TableOperations.InsertRow(region, paragraphs, 2));

        Assert.Equal("r0c0+r1c0,r0c1 | ^,r1c1 | -,-", Grid(doc));
    }

    [Fact]
    public void DeletingTheTopRowOfATallCellKeepsItsText()
    {
        var doc = WithTable(3, 2);
        Merge(doc, 0, 0, 1, 0);

        Reshape(doc, (region, paragraphs) => TableOperations.DeleteRow(region, paragraphs, 0));

        // The merged cell lost a row, not its content.
        Assert.Equal("r0c0+r1c0,r1c1 | r2c0,r2c1", Grid(doc));
    }

    [Fact]
    public void DeletingAColumnThroughAWideCellNarrowsIt()
    {
        var doc = WithTable(2, 3);
        Merge(doc, 0, 0, 0, 2);

        Reshape(doc, (region, paragraphs) => TableOperations.DeleteColumn(region, paragraphs, 1));

        Assert.Equal("r0c0+r0c1+r0c2,< | r1c0,r1c2", Grid(doc));
    }

    [Fact]
    public void ATableReducedToOneCellForgetsItsOldSize()
    {
        // One paragraph left: it used to be inserted like typed text, keeping
        // the destination's format — a table that still claimed two rows.
        var doc = WithTable(2, 1);

        Reshape(doc, (region, paragraphs) => TableOperations.DeleteRow(region, paragraphs, 0));

        Assert.Equal(1, doc.Tables()[0].RowCount);
        Assert.Equal("r1c0", Grid(doc));
    }

    [Fact]
    public void DeletingEveryRowATallCellSpansLeavesOneCell()
    {
        var doc = WithTable(4, 2);
        Merge(doc, 1, 0, 3, 0);
        Merge(doc, 0, 0, 0, 1);
        Merge(doc, 1, 1, 3, 1);

        Reshape(doc, (region, paragraphs) => TableOperations.DeleteRow(region, paragraphs, 1, 3));

        Assert.Equal(1, doc.Tables()[0].RowCount);
        Assert.Equal("r0c0+r0c1,<", Grid(doc));
    }

    [Fact]
    public void ReformattingAOneCellTableSticks()
    {
        var doc = WithTable(1, 1);

        Reshape(doc, (region, paragraphs) =>
            TableOperations.WithFormat(region, paragraphs, region.Format with { HeaderRow = true }));

        Assert.True(doc.Tables()[0].Format.HeaderRow);
    }

    [Fact]
    public void DeletingSeveralRowsAtOnce()
    {
        var doc = WithTable(4, 1);

        Reshape(doc, (region, paragraphs) => TableOperations.DeleteRow(region, paragraphs, 1, 2));

        Assert.Equal("r0c0 | r3c0", Grid(doc));
    }

    // ========================================
    // Splitting
    // ========================================

    [Fact]
    public void SplittingAMergeBackRestoresTheGrid()
    {
        var doc = WithTable(2, 2);
        Merge(doc, 0, 0, 1, 1);
        Split(doc, 0, 0, 2, 2);

        // Content stays in the first cell; the grid is whole again.
        Assert.Equal("r0c0+r0c1+r1c0+r1c1,- | -,-", Grid(doc));
        Assert.Equal(2, doc.Tables()[0].RowCount);
        Assert.Equal(2, doc.Tables()[0].ColumnCount);
    }

    [Fact]
    public void SplittingAPlainCellIntoColumnsWidensItsNeighbours()
    {
        var doc = WithTable(2, 2);
        Split(doc, 0, 0, 1, 2);

        var region = doc.Tables()[0];
        Assert.Equal(3, region.ColumnCount);
        Assert.Equal("r0c0,-,r0c1 | r1c0,<,r1c1", Grid(doc));

        // The split column's width is shared out; the table is no wider.
        var widths = region.Format.ColumnWidths;
        Assert.Equal(new[] { 100.0, 100.0, 200.0 }, widths);
    }

    [Fact]
    public void SplittingAPlainCellIntoRowsGrowsTheRestOfTheRow()
    {
        var doc = WithTable(2, 2);
        Split(doc, 0, 1, 3, 1);

        Assert.Equal("r0c0,r0c1 | ^,- | ^,- | r1c0,r1c1", Grid(doc));
    }

    [Fact]
    public void SplittingAWideCellIntoMoreColumnsThanItSpans()
    {
        var doc = WithTable(1, 2);
        Merge(doc, 0, 0, 0, 1);
        Split(doc, 0, 0, 1, 4);   // two grid columns, each divided in two

        var region = doc.Tables()[0];
        Assert.Equal(4, region.ColumnCount);
        Assert.Equal("r0c0+r0c1,-,-,-", Grid(doc));
        Assert.All(region.Format.ColumnWidths, w => Assert.Equal(100, w, 3));
    }

    [Fact]
    public void SplittingInBothDirectionsAtOnce()
    {
        var doc = WithTable(1, 1);
        Split(doc, 0, 0, 2, 3);

        Assert.Equal("r0c0,-,- | -,-,-", Grid(doc));
    }

    [Fact]
    public void ACellCannotSplitWhereThereIsNoGridLine()
    {
        var doc = WithTable(3, 1);
        Merge(doc, 0, 0, 2, 0);

        var region = doc.Tables()[0];
        var cell = region.CellAt(0, 0)!;

        // Three rows can become three, but not two.
        Assert.True(TableOperations.CanSplit(region, cell, 3, 1));
        Assert.False(TableOperations.CanSplit(region, cell, 2, 1));
        Assert.Null(TableOperations.SplitCell(region, doc.Paragraphs, cell, 2, 1, 400));
    }

    [Fact]
    public void SplittingIntoOneCellIsNotASplit()
    {
        var doc = WithTable(1, 1);
        var region = doc.Tables()[0];

        Assert.False(TableOperations.CanSplit(region, region.CellAt(0, 0)!, 1, 1));
    }

    [Fact]
    public void ASplitMayNotGrowTheTablePastItsLimits()
    {
        var doc = WithTable(1, TableOperations.MaxColumns);
        var region = doc.Tables()[0];

        Assert.False(TableOperations.CanSplit(region, region.CellAt(0, 0)!, 1, 2));
    }

    // ========================================
    // Spans read from a file are not trusted blindly
    // ========================================

    /// <summary>Re-tags one cell's paragraphs with a span, as a hand-edited file might.</summary>
    private static void ForceSpan(TextDocument doc, int row, int column, int rowSpan, int columnSpan)
    {
        var region = doc.Tables()[0];
        foreach (var index in region.Cell(row, column))
        {
            var at = doc.StartOfParagraph(index);
            doc.MapParagraphFormat(at, 0, f => f with
            {
                Cell = f.Cell! with { RowSpan = rowSpan, ColumnSpan = columnSpan },
            });
        }
    }

    [Fact]
    public void ASpanPastTheEdgeIsClipped()
    {
        var doc = WithTable(2, 2);
        ForceSpan(doc, 0, 1, 5, 5);

        var cell = doc.Tables()[0].CellAt(0, 1)!;
        Assert.Equal(2, cell.RowSpan);
        Assert.Equal(1, cell.ColumnSpan);
    }

    [Fact]
    public void TextUnderAnOverlappingSpanIsNotLost()
    {
        var doc = WithTable(2, 2);
        ForceSpan(doc, 0, 0, 2, 2);   // claims r0c1, r1c0 and r1c1, which all have text

        var region = doc.Tables()[0];
        var everything = string.Concat(region.Cells()
            .SelectMany(c => region.Cell(c.Row, c.Column))
            .Select(i => doc.Paragraphs[i].Text));

        Assert.Equal("r0c0r0c1r1c0r1c1", everything);
    }

    // ========================================
    // Bands: rows a tall cell ties together
    // ========================================

    [Fact]
    public void ATallCellTiesItsRowsIntoOneBand()
    {
        var doc = WithTable(4, 2);
        Merge(doc, 1, 0, 2, 0);

        var region = doc.Tables()[0];
        Assert.Equal(1, region.BandFrom(0));
        Assert.Equal(2, region.BandFrom(1));
        Assert.Equal(1, region.BandFrom(3));
    }

    [Fact]
    public void OverlappingTallCellsChainIntoOneBand()
    {
        var doc = WithTable(4, 2);
        Merge(doc, 0, 0, 1, 0);
        Merge(doc, 1, 1, 2, 1);   // starts inside the first, ends below it

        Assert.Equal(3, doc.Tables()[0].BandFrom(0));
    }

    [Fact]
    public void ResizingTheLastColumnTakesFromTheOneBefore()
    {
        var format = new TableFormat { ColumnCount = 2 };
        var resized = format.WithColumnWidth(1, 300, available: 400);
        var widths = resized.ResolveWidths(400);

        Assert.Equal(300, widths[1], 3);
        Assert.Equal(400, widths.Sum(), 3);
    }
}

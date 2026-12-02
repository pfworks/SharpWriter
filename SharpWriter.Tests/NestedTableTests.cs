using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Tables nested in table cells: the flat model at depth, and the operations on it.</summary>
public class NestedTableTests
{
    /// <summary>"before", a 2×2 table, and in its first cell a 2×2 table nested, then "after".</summary>
    private static TextDocument Nested()
    {
        var d = TextDocument.FromText("before");
        d.Insert(d.Length, TableOperations.BuildTable(TableOperations.NextTableId(d), 2, 2));
        var cell = d.Tables()[0].Cell(0, 0)[0];
        var inner = TableOperations.NestIn(TableOperations.BuildTable(TableOperations.NextTableId(d), 2, 2), d.Paragraphs[cell].Format);
        d.Replace(d.StartOfParagraph(cell), 0, inner);
        d.Replace(d.Length, 0, DocumentFragment.FromText("after"));
        return d;
    }

    private static TableRegion Inner(TextDocument d) => d.AllTables().Single(t => t.Depth == 1);

    [Fact]
    public void ATableNestsInACellOneLevelDown()
    {
        var d = Nested();
        var all = d.AllTables();
        Assert.Equal(new[] { 0, 1 }, all.Select(t => t.Depth));
        Assert.Single(d.Tables());   // the body has one table, the nested one inside it

        var inner = Inner(d);
        Assert.Equal((2, 2), (inner.RowCount, inner.ColumnCount));
        Assert.All(Enumerable.Range(inner.FirstParagraph, inner.LastParagraph - inner.FirstParagraph + 1),
                   i => Assert.Equal(2, d.Paragraphs[i].Format.TableDepth));

        // The inner table sits wholly in the outer table's first cell.
        var outer = d.Tables()[0];
        Assert.Contains(inner.FirstParagraph, outer.Cell(0, 0));
        Assert.Contains(inner.LastParagraph, outer.Cell(0, 0));
        Assert.Equal(new TableCellRef { Row = 0, Column = 0 }, inner.Outer.Single().Cell);
        Assert.NotEqual(outer.Format.Id, inner.Format.Id);
    }

    [Fact]
    public void TheCaretsTableIsTheInnermost()
    {
        var d = Nested();
        var inner = Inner(d);
        Assert.Equal(1, d.TableAt(d.StartOfParagraph(inner.Cell(1, 1)[0]))!.Depth);
        Assert.Equal(0, d.TableAt(d.StartOfParagraph(d.Tables()[0].Cell(1, 1)[0]))!.Depth);
    }

    [Fact]
    public void ReshapingTheInnerTableLeavesTheOuterAsItWas()
    {
        var d = Nested();
        var inner = Inner(d);
        var (start, length) = d.SpanOf(inner);
        d.Replace(start, length, TableOperations.InsertRow(inner, d.Paragraphs, 2));

        var reshaped = Inner(d);
        Assert.Equal(3, reshaped.RowCount);
        Assert.Equal((2, 2), (d.Tables()[0].RowCount, d.Tables()[0].ColumnCount));
        Assert.All(Enumerable.Range(reshaped.FirstParagraph, reshaped.LastParagraph - reshaped.FirstParagraph + 1),
                   i => Assert.Equal(new TableCellRef { Row = 0, Column = 0 }, d.Paragraphs[i].Format.Cell));
    }

    [Fact]
    public void ReshapingTheOuterTableKeepsTheInnerNested()
    {
        var d = Nested();
        var outer = d.Tables()[0];
        var (start, length) = d.SpanOf(outer);
        d.Replace(start, length, TableOperations.InsertColumn(outer, d.Paragraphs, 2));

        Assert.Equal(3, d.Tables()[0].ColumnCount);
        var inner = Inner(d);
        Assert.Equal((2, 2), (inner.RowCount, inner.ColumnCount));
        Assert.Equal(3, inner.Outer.Single().Table.ColumnCount);   // its outer level follows the reshape
    }

    [Fact]
    public void ReformattingTheInnerTableTouchesOnlyItsOwnLevel()
    {
        var d = Nested();
        var inner = Inner(d);
        var (start, length) = d.SpanOf(inner);
        d.Replace(start, length, TableOperations.WithFormat(inner, d.Paragraphs, inner.Format with { BorderWidth = 3 }));

        Assert.Equal(3, Inner(d).Format.BorderWidth);
        Assert.Equal(0.75, d.Tables()[0].Format.BorderWidth);
    }

    [Fact]
    public void DeletingAllOfAnInnerTablesRowsLeavesAParagraphInTheOuterCell()
    {
        var d = Nested();
        var inner = Inner(d);
        var (start, length) = d.SpanOf(inner);
        d.Replace(start, length, TableOperations.DeleteRow(inner, d.Paragraphs, 0, 2));

        Assert.DoesNotContain(d.AllTables(), t => t.Depth == 1);
        Assert.Single(d.Tables());
        Assert.All(d.Tables()[0].Cell(0, 0), i => Assert.Equal(1, d.Paragraphs[i].Format.TableDepth));
    }

    [Fact]
    public void NewIdsAvoidNestedTablesToo()
    {
        var d = Nested();
        var ids = d.AllTables().Select(t => t.Format.Id).ToList();
        Assert.DoesNotContain(TableOperations.NextTableId(d), ids);
    }

    [Fact]
    public void NestingTravelsInTheFile()
    {
        var d = Nested();
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(d));
        Assert.Equal(new[] { 0, 1 }, back.AllTables().Select(t => t.Depth));
        Assert.Equal(d.Paragraphs.Select(p => p.Format.TableDepth), back.Paragraphs.Select(p => p.Format.TableDepth));
        Assert.DoesNotContain("Nested", DocumentFile.Serialize(TextDocument.FromText("plain")));
    }

    [Fact]
    public void ADocxTableInACellNests()
    {
        const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        static string Cell(string inside) => $"<w:tc>{inside}</w:tc>";
        static string P(string text) => $"<w:p><w:r><w:t>{text}</w:t></w:r></w:p>";
        static string Table(string rows) => $"<w:tbl><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid>{rows}</w:tbl>";

        var deepest = Table($"<w:tr>{Cell(P("d0"))}{Cell(P("d1"))}</w:tr>");
        var inner = Table($"<w:tr>{Cell(P("i0") + deepest + P(""))}{Cell(P("i1"))}</w:tr>");
        var xml = $"<w:document {ns}><w:body>" +
                  Table($"<w:tr>{Cell(P("before") + inner + P("after"))}{Cell(P("o1"))}</w:tr>") +
                  "<w:p/></w:body></w:document>";

        using var stream = new MemoryStream();
        using (var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            main.FeedData(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml)));
        }

        var d = SharpWriter.Import.DocxImporter.Read(stream.ToArray());
        Assert.Equal(new[] { 0, 1, 2 }, d.AllTables().Select(t => t.Depth));

        int DepthOf(string text) => d.Paragraphs.First(p => p.Text == text).Format.TableDepth;
        Assert.Equal((1, 2, 3, 1, 1), (DepthOf("before"), DepthOf("i0"), DepthOf("d1"), DepthOf("after"), DepthOf("o1")));
    }

    [Fact]
    public void AnRtfNestedTableAsWordWritesOneNests()
    {
        var d = SharpWriter.Import.RtfImporter.Read(
            @"{\rtf1\ansi\trowd\cellx3000\cellx6000" +
            @"\pard\intbl\itap1 before\par" +
            @"\pard\intbl\itap2 i0\nestcell\pard\intbl\itap2 i1\nestcell" +
            @"{\*\nesttableprops\trowd\cellx1500\cellx3000\nestrow}{\nonesttables flattened text\par}" +
            @"\pard\intbl\itap1 after\cell\pard\intbl o1\cell\row\pard end\par}");

        Assert.Equal(new[] { 0, 1 }, d.AllTables().Select(t => t.Depth));
        int DepthOf(string text) => d.Paragraphs.First(p => p.Text == text).Format.TableDepth;
        Assert.Equal((1, 2, 2, 1, 1, 0), (DepthOf("before"), DepthOf("i0"), DepthOf("i1"), DepthOf("after"), DepthOf("o1"), DepthOf("end")));
        Assert.DoesNotContain(d.Paragraphs, p => p.Text.Contains("flattened"));   // the fallback for old readers is not text

        var inner = d.AllTables().Single(t => t.Depth == 1);
        Assert.Equal((1, 2), (inner.RowCount, inner.ColumnCount));
    }

    [Fact]
    public void AnRtfTableThreeDeepAsWordWritesItNests()
    {
        // Word's own form: {\nonesttables\par } after every \nestcell, and each
        // nested row's definition in an empty paragraph of its level.
        static string Row(int level, string cells, int width) =>
            cells + $@"\pard\intbl\itap{level} {{{{\*\nesttableprops\trowd\trleft8\cellx{width}\cellx{2 * width}\nestrow}}{{\nonesttables\par }}}}";
        static string Cell(int level, string text) => $@"\pard\intbl\itap{level} {{{text}\nestcell{{\nonesttables\par }}}}";

        var third = Row(3, Cell(3, "d0") + Cell(3, "d1"), 1000);
        var second = Row(2, Cell(2, "i0") + Cell(2, "i1"), 2000) +
                     Row(2, Cell(2, "i2") + third + Cell(2, "") + Cell(2, "i3"), 2000);
        var d = SharpWriter.Import.RtfImporter.Read(
            @"{\rtf1\ansi\trowd\cellx4500\cellx9000" +
            @"\pard\intbl {before\par}" + second + @"\pard\intbl {after\cell}\pard\intbl {o1\cell}" +
            @"\trowd\cellx4500\cellx9000\row\pard end\par}");

        Assert.Equal(new[] { 0, 1, 2 }, d.AllTables().Select(t => t.Depth));
        int DepthOf(string text) => d.Paragraphs.First(p => p.Text == text).Format.TableDepth;
        Assert.Equal((1, 2, 2, 3, 1, 1, 0),
                     (DepthOf("before"), DepthOf("i0"), DepthOf("i2"), DepthOf("d1"), DepthOf("after"), DepthOf("o1"), DepthOf("end")));
        var inner = d.AllTables().Single(t => t.Depth == 1);
        Assert.Equal((2, 2), (inner.RowCount, inner.ColumnCount));
        var deepest = d.AllTables().Single(t => t.Depth == 2);
        Assert.Equal((1, 2), (deepest.RowCount, deepest.ColumnCount));
        Assert.Equal((1, 2), (d.Tables()[0].RowCount, d.Tables()[0].ColumnCount));
    }

    [Fact]
    public void TablesNestThreeDeep()
    {
        var d = Nested();
        var innerCell = Inner(d).Cell(1, 1)[0];
        var third = TableOperations.NestIn(TableOperations.BuildTable(TableOperations.NextTableId(d), 1, 2), d.Paragraphs[innerCell].Format);
        d.Replace(d.StartOfParagraph(innerCell), 0, third);

        Assert.Equal(new[] { 0, 1, 2 }, d.AllTables().Select(t => t.Depth));
        var deepest = d.AllTables().Single(t => t.Depth == 2);
        Assert.Equal((1, 2), (deepest.RowCount, deepest.ColumnCount));
        Assert.Equal(2, deepest.Outer.Count);
    }
}

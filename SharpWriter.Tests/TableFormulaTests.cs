using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// Table formulas (Phase 61.3), each held to what Word showed for the same
/// formula in the same table (hidden Word, Cell.Formula, the result read back).
/// </summary>
public class TableFormulaTests
{
    // Word's table: the formula in row 6 (Total), column B or C.
    static readonly string[][] Sales =
    {
        new[] { "Item", "Jan", "Feb" },
        new[] { "East", "7", "5" },
        new[] { "West", "", "4" },
        new[] { "North", "about 3 units", "$1,200.50" },
        new[] { "South", "8", "x" },
        new[] { "Total", "", "" },
    };

    static string In(string[][] cells, int row, int column, string formula, string picture = "") =>
        TableFormulas.Evaluate(formula, picture, new TableFormulas.Grid(cells.Select(r => (IReadOnlyList<string>)r).ToList(), row, column));

    static string Sale(string formula, string picture = "", int column = 1) => In(Sales, 5, column, formula, picture);

    [Theory]
    [InlineData("=SUM(ABOVE)", "", 1, "8")]                // stops at "about 3 units"
    [InlineData("=SUM(ABOVE)", "", 2, "$1,209.50")]        // skips "x", takes the money's format
    [InlineData("=AVERAGE(ABOVE)", "", 1, "8")]
    [InlineData("=COUNT(ABOVE)", "", 1, "1")]
    [InlineData("=MAX(ABOVE)", "", 1, "8")]
    [InlineData("=SUM(B2:B5)", "", 1, "18")]
    [InlineData("=SUM(B2,C2)", "", 1, "12")]
    [InlineData("=B2*C2+1", "", 1, "36")]
    [InlineData("=B2/C2", "0.00", 1, "1.40")]
    [InlineData("=SUM(ABOVE)", "#,##0.00", 1, "   8.00")]
    [InlineData("=SUM(ABOVE)", "$#,##0.00;($#,##0.00)", 1, "$   8.00")]
    [InlineData("=-5", "$#,##0.00;($#,##0.00)", 1, "($   5.00)")]
    [InlineData("=0.256", "0%", 1, "0%")]
    [InlineData("=0.256", "0.00%", 1, "0.26%")]
    [InlineData("=10/4", "", 1, "2.5")]
    [InlineData("=1/3", "", 1, "0.33")]
    [InlineData("=ROUND(2.567,2)", "", 1, "2.57")]
    [InlineData("=IF(B2>5,1,0)", "", 1, "1")]
    [InlineData("=MOD(7,3)", "", 1, "1")]
    [InlineData("=INT(7.9)", "", 1, "7")]
    [InlineData("=PRODUCT(B2,C2)", "", 1, "35")]
    [InlineData("=2^3", "", 1, "8")]
    [InlineData("=5%", "", 1, "0.05")]
    [InlineData("=AND(1,0)", "", 1, "0")]
    [InlineData("=SUM(Z9)", "", 1, "0")]
    [InlineData("=SUM(", "", 1, "!Unexpected End of Formula")]
    [InlineData("=1234567.891", "", 1, "1234567.891")]
    public void As_Word_shows_it(string formula, string picture, int column, string expected) =>
        Assert.Equal(expected, Sale(formula, picture, column));

    static readonly string[][] Small = { new[] { "1.5", "2,000", "" }, new[] { "", "", "" } };

    [Theory]
    [InlineData("=A1+B1", "", "2,001.5")]   // the grouping of 2,000 taken up
    [InlineData("=A1*2", "0", "3")]
    [InlineData("=2500", "#,##0", "2,500")]
    [InlineData("=1234.5", "#,##0.00", "1,234.50")]
    [InlineData("=7", "00.0", "07.0")]
    [InlineData("=SUM(A1:B1)", "", "2,001.5")]
    [InlineData("=AVERAGE(1,2)", "", "1.5")]
    [InlineData("=1/0", "", "!Zero Divide")]
    [InlineData("=SIGN(-3)", "", "-1")]
    [InlineData("=ABS(-3.5)", "", "3.5")]
    [InlineData("=MIN(4,2,9)", "", "2")]
    [InlineData("=OR(0,1)", "", "1")]
    [InlineData("=NOT(1)", "", "0")]
    [InlineData("=TRUE", "", "1")]
    [InlineData("=3=3", "", "1")]
    [InlineData("=2<>3", "", "1")]
    [InlineData("=1+", "", "!Unexpected End of Formula")]
    [InlineData("=)", "", "!Syntax Error, )")]
    public void As_Word_shows_it_too(string formula, string picture, string expected) =>
        Assert.Equal(expected, In(Small, 1, 0, formula, picture));

    [Fact]
    public void Left_and_above_stop_at_a_blank()
    {
        // Word: Row 3 4 (blank) 5 | =SUM(LEFT) is 5; Head 2 (blank) 3 | =SUM(ABOVE) is 3; Head 2 6 (blank) | 8.
        Assert.Equal("5", In(new[] { new[] { "Row", "3", "4", "", "5", "" } }, 0, 5, "=SUM(LEFT)"));
        Assert.Equal("3", In(new[] { new[] { "Head" }, new[] { "2" }, new[] { "" }, new[] { "3" }, new[] { "" } }, 4, 0, "=SUM(ABOVE)"));
        Assert.Equal("8", In(new[] { new[] { "Head" }, new[] { "2" }, new[] { "6" }, new[] { "" }, new[] { "" } }, 4, 0, "=SUM(ABOVE)"));
    }

    [Fact]
    public void The_dialog_s_guess()
    {
        var below = new TableFormulas.Grid(new[] { new[] { "a", "b" }, new[] { "1", "2" }, new[] { "", "" } }.Select(r => (IReadOnlyList<string>)r).ToList(), 2, 0);
        Assert.Equal("=SUM(ABOVE)", TableFormulas.Guess(below));
        var right = new TableFormulas.Grid(new[] { (IReadOnlyList<string>)new[] { "1", "2", "" } }.ToList(), 0, 2);
        Assert.Equal("=SUM(LEFT)", TableFormulas.Guess(right));
    }

    [Fact]
    public void The_field_as_Word_writes_and_reads_it()
    {
        var field = new DateFieldContent(DateFieldKind.Formula, "#,##0.00", "SUM(ABOVE)", "8.00");
        Assert.Equal("=SUM(ABOVE) \\# \"#,##0.00\"", field.FieldInstruction);
        Assert.Equal("8.00", DateFields.Shown(field, null));
        var read = DateFields.FromField(" =SUM(ABOVE) \\# \"#,##0.00\" \\* MERGEFORMAT ");
        Assert.Equal((DateFieldKind.Formula, "SUM(ABOVE)", "#,##0.00"), (read!.Kind, read.Formula, read.Picture));
    }

    [Fact]
    public void Formulas_are_worked_out_in_a_document_and_after_reading_one()
    {
        // A table of two numbers and a sum under them, read from RTF: the sum worked out from the table.
        var rtf = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}" +
                  @"\trowd\cellx2000\pard\intbl 7\cell\row" +
                  @"\trowd\cellx2000\pard\intbl 5\cell\row" +
                  @"\trowd\cellx2000\pard\intbl{\field{\*\fldinst { =SUM(ABOVE) }}{\fldrslt {0}}}\cell\row\pard\par}";
        var document = RtfImporter.Read(rtf);
        var field = document.Paragraphs.SelectMany(p => p.Runs).Select(r => r.DateField).OfType<DateFieldContent>().Single();
        Assert.Equal(("SUM(ABOVE)", "12"), (field.Formula, field.Result));

        // One feeding another, in the document's order: a formula's result is a number to the next.
        var format = new TableFormat { Id = 1, RowCount = 3, ColumnCount = 1 };
        ParagraphFormat At(int row) => ParagraphFormat.Default with { Table = format, Cell = new TableCellRef { Row = row } };
        var paragraphs = new List<Paragraph>
        {
            new(""),
            new("4", null, At(0)),
            new(new[] { Run.ForDateField(new DateFieldContent(DateFieldKind.Formula, "", "A1*2")) }, At(1)),
            new(new[] { Run.ForDateField(new DateFieldContent(DateFieldKind.Formula, "", "SUM(ABOVE)")) }, At(2)),
            new(""),
        };
        var updated = TableFormulas.UpdateAll(paragraphs)!;
        Assert.Equal("8", updated[2].Runs[0].DateField!.Result);
        Assert.Equal("12", updated[3].Runs[0].DateField!.Result);
        Assert.Null(TableFormulas.UpdateAll(updated));   // nothing more to change
    }
}

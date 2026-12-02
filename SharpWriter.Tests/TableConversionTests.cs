using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// Table ▸ Convert and AutoFit (Phase 61), held to Word (hidden Word:
/// ConvertToTable with each separator, AutoFitBehavior, ConvertToText):
/// short rows padded with empty cells, paragraphs filling rows of so many
/// columns, the dialog's guess, lettering kept; a table's rows back as text;
/// widths fitted to the window; the fit through the files.
/// </summary>
public class TableConversionTests
{
    static Paragraph P(string text) => new(text);

    static List<string> Cells(IEnumerable<Paragraph> table) =>
        table.Where(p => p.Format.InTable).Select(p => $"{p.Format.Cell!.Row}{p.Format.Cell.Column}:{p.Text}").ToList();

    [Fact]
    public void The_guess_is_Word_s_dialog_s()
    {
        Assert.Equal((TableSeparator.Tabs, 3), TableConversion.Guess(new[] { P("a\tb\tc"), P("d\te") }));
        Assert.Equal((TableSeparator.Paragraphs, 1), TableConversion.Guess(new[] { P("a,b"), P("c") }));
        Assert.Equal(4, TableConversion.ColumnsFor(new[] { P("a,b,c"), P("d,e"), P("f,g,h,i") }, TableSeparator.Commas, '-'));
        Assert.Equal(3, TableConversion.RowsFor(new[] { P("one"), P("two"), P("three"), P("four"), P("five") }, TableSeparator.Paragraphs, '-', 2));
    }

    [Fact]
    public void Commas_pad_short_rows_as_Word_does()
    {
        // Word: rows 3, columns 4: a | b | c | (empty), d | e | | , f | g | h | i
        var table = TableConversion.ToTable(new[] { P("a,b,c"), P("d,e"), P("f,g,h,i") }, TableSeparator.Commas, '-', 4, TableFit.Fixed, 1, false, false);
        Assert.Equal(new[] { "00:a", "01:b", "02:c", "03:", "10:d", "11:e", "12:", "13:", "20:f", "21:g", "22:h", "23:i" }, Cells(table));
        Assert.Equal((3, 4), (table[0].Format.Table!.RowCount, table[0].Format.Table!.ColumnCount));
    }

    [Fact]
    public void Paragraphs_fill_rows_of_so_many_columns()
    {
        // Word: one | two, three | four, five | (empty)
        var table = TableConversion.ToTable(new[] { P("one"), P("two"), P("three"), P("four"), P("five") }, TableSeparator.Paragraphs, '-', 2, TableFit.Fixed, 1, false, false);
        Assert.Equal(new[] { "00:one", "01:two", "10:three", "11:four", "20:five", "21:" }, Cells(table));
    }

    [Fact]
    public void Lettering_is_kept_and_the_model_s_paragraphs_are_added()
    {
        var bold = CharacterFormat.Default with { Bold = true };
        var line = new Paragraph(new[] { new Run("Na"), new Run("me\tCr", bold), new Run("op") });
        var table = TableConversion.ToTable(new[] { line }, TableSeparator.Tabs, '-', 2, TableFit.Contents, 7, atStart: true, atEnd: true);
        Assert.False(table[0].Format.InTable);
        Assert.False(table[^1].Format.InTable);
        Assert.Equal("Name", table[1].Text);
        Assert.True(table[1].Runs[1].Format.Bold);
        Assert.Equal("Crop", table[2].Text);
        Assert.True(table[2].Runs[0].Format.Bold);
        Assert.False(table[2].Runs[1].Format.Bold);
        Assert.Equal((7, TableFit.Contents), (table[1].Format.Table!.Id, table[1].Format.Table!.Fit));
    }

    [Fact]
    public void A_table_back_to_text()
    {
        var doc = new TextDocument(TableConversion.ToTable(new[] { P("Name\tCrop"), P("Ada\tBeans") }, TableSeparator.Tabs, '-', 2, TableFit.Fixed, 1, true, true));
        var region = doc.Tables()[0];
        Assert.Equal(new[] { "Name\tCrop", "Ada\tBeans" }, TableConversion.ToText(region, doc.Paragraphs, TableSeparator.Tabs, '-').Select(p => p.Text));
        Assert.Equal(new[] { "Name;Crop", "Ada;Beans" }, TableConversion.ToText(region, doc.Paragraphs, TableSeparator.Other, ';').Select(p => p.Text));
        var each = TableConversion.ToText(region, doc.Paragraphs, TableSeparator.Paragraphs, '-');
        Assert.Equal(new[] { "Name", "Crop", "Ada", "Beans" }, each.Select(p => p.Text));
        Assert.All(each, p => Assert.False(p.Format.InTable));
    }

    [Fact]
    public void A_cell_of_two_paragraphs_breaks_its_line_there()
    {
        // As Word: the first cell's paragraphs stay paragraphs, the next cell joins the last.
        var format = new TableFormat { Id = 1, RowCount = 1, ColumnCount = 2 };
        ParagraphFormat In(int c) => ParagraphFormat.Default with { Table = format, Cell = new TableCellRef { Row = 0, Column = c } };
        var doc = new TextDocument(new[] { P(""), new Paragraph("a", null, In(0)), new Paragraph("b", null, In(0)), new Paragraph("c", null, In(1)), P("") });
        Assert.Equal(new[] { "a", "b\tc" }, TableConversion.ToText(doc.Tables()[0], doc.Paragraphs, TableSeparator.Tabs, '-').Select(p => p.Text));
    }

    [Fact]
    public void Fitted_to_the_window_the_columns_keep_their_proportions()
    {
        var format = new TableFormat { RowCount = 1, ColumnCount = 2, ColumnWidths = new double[] { 100, 300 }, Fit = TableFit.Window };
        Assert.Equal(new double[] { 117, 351 }, format.ResolveWidths(468));
        Assert.Equal(new double[] { 100, 300 }, (format with { Fit = TableFit.Fixed }).ResolveWidths(468));
        // A column dragged stays where it is put: no longer fitted to the contents.
        var fitted = format with { Fit = TableFit.Contents };
        Assert.Equal(TableFit.Fixed, fitted.WithColumnWidth(0, 150, 468).Fit);
    }

    [Fact]
    public void The_fit_is_kept_in_files()
    {
        var doc = new TextDocument(TableConversion.ToTable(new[] { P("a\tb") }, TableSeparator.Tabs, '-', 2, TableFit.Window, 1, true, true));
        Assert.Equal(TableFit.Window, DocumentFile.Deserialize(DocumentFile.Serialize(doc)).Tables()[0].Format.Fit);
        Assert.DoesNotContain("\"Fit\"", DocumentFile.Serialize(new TextDocument(TableConversion.ToTable(new[] { P("a") }, TableSeparator.Tabs, '-', 1, TableFit.Fixed, 1, true, true))));

        static TableFit Rtf(string row) => RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}" + row + @"\pard\intbl a\cell\row\pard\par}").Tables()[0].Format.Fit;
        Assert.Equal(TableFit.Contents, Rtf(@"\trowd\trautofit1\clftsWidth1\cellx2000"));
        Assert.Equal(TableFit.Window, Rtf(@"\trowd\trftsWidth2\trwWidth5000\trautofit1\cellx2000"));
        // Word's own tables have AutoFit on with widths given: fixed to #Writer, as they lay out.
        Assert.Equal(TableFit.Fixed, Rtf(@"\trowd\trautofit1\clftsWidth3\clwWidth2000\cellx2000"));
    }
}

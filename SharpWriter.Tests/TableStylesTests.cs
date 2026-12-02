using System.Xml.Linq;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// Table styles (Phase 61.2), held to Word's own definitions (hidden Word:
/// each gallery style applied, its w:style read back): the gallery, a cell's
/// look by Word's precedence and banding, the look options, direct
/// formatting standing over a style's, and styles through the files.
/// </summary>
public class TableStylesTests
{
    static TableStyleDefinition GridTable4 => TableStyles.Find("Grid Table 4 - Accent 1")!;

    static CellLook Look(TableStyleDefinition style, int row, int column, TableLook? look = null, int rows = 5, int columns = 4) =>
        TableStyles.LookOf(style, look ?? TableLook.Default, rows, columns, new TableCellRef { Row = row, Column = column });

    [Fact]
    public void The_gallery_is_Word_s()
    {
        Assert.Equal(105, TableStyles.Gallery.Count);
        Assert.Equal(new[] { "Table Grid", "Table Grid Light", "Plain Table 1" }, TableStyles.Gallery.Take(3).Select(s => s.Name));
        Assert.Contains(TableStyles.Gallery, s => s.Name == "List Table 7 Colorful - Accent 6");
        Assert.NotNull(TableStyles.Find("grid table 4 accent 1"));   // Word's XML name
        Assert.Equal("GridTable4-Accent1", TableStyles.IdOf("Grid Table 4 - Accent 1"));
    }

    [Fact]
    public void Grid_Table_4_Accent_1_as_Word_defines_it()
    {
        // Word: rules 45B0E1 at sz 4; first row filled 156082, its text white and bold; band1Horz C1E4F5.
        var s = GridTable4;
        Assert.Equal(new StyleBorder(0.5, "#45B0E1"), s.Borders.InsideH);
        Assert.Equal("#156082", s.Parts[TablePart.FirstRow].Fill);
        Assert.Equal((true, "#FFFFFF"), (s.Parts[TablePart.FirstRow].Bold, s.Parts[TablePart.FirstRow].Colour));
        Assert.Equal("#C1E4F5", s.Parts[TablePart.Band1Horz].Fill);
        Assert.Equal(BorderStyle.Double, s.Parts[TablePart.LastRow].Borders!.Top!.Kind);
    }

    [Fact]
    public void A_cell_s_look_by_Word_s_precedence()
    {
        var s = GridTable4;
        var header = Look(s, 0, 2);
        Assert.Equal(("#156082", true, "#FFFFFF"), (header.Fill, header.Bold, header.Colour));
        Assert.False(header.Right.Shown && header.Right.Colour == "#45B0E1");   // the header's insideV is nil: no rule between its cells
        // Banded rows count from the row after the header: row 1 is band 1, filled; row 2 band 2, not.
        Assert.Equal("#C1E4F5", Look(s, 1, 2).Fill);
        Assert.Null(Look(s, 2, 2).Fill);
        // The first column bold, filled as its band.
        Assert.Equal((true, "#C1E4F5"), (Look(s, 1, 0).Bold, Look(s, 1, 0).Fill));
        // An inside rule between body cells, the table's.
        Assert.Equal(new StyleBorder(0.5, "#45B0E1"), Look(s, 2, 2).Top);
    }

    [Fact]
    public void The_look_options_switch_parts_on_and_off()
    {
        var s = GridTable4;
        var noHeader = new TableLook { HeaderRow = false };
        Assert.Equal("#C1E4F5", Look(s, 0, 2, noHeader).Fill);   // now the first band
        Assert.Null(Look(s, 0, 2, noHeader).Bold);
        Assert.Null(Look(s, 1, 2, new TableLook { BandedRows = false }).Fill);
        var total = Look(s, 4, 2, new TableLook { TotalRow = true });
        Assert.Equal((true, BorderStyle.Double), (total.Bold, total.Top.Kind));
        Assert.Null(Look(s, 4, 2).Bold);   // no total row by default
    }

    [Fact]
    public void Direct_formatting_stands_over_the_style()
    {
        var style = CharacterFormat.Default;
        var header = Look(GridTable4, 0, 2);
        Assert.True(TableStyles.Shown(style, style, header).Bold);
        Assert.Equal("#FFFFFF", TableStyles.Shown(style, style, header).Foreground);
        var red = style with { Foreground = "#FF0000" };
        Assert.Equal("#FF0000", TableStyles.Shown(red, style, header).Foreground);
    }

    [Fact]
    public void Word_s_XML_is_read()
    {
        // Word's own definition of Plain Table 1, as its styles part has it.
        var xml = """
            <w:style xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" w:type="table" w:styleId="PlainTable1">
              <w:name w:val="Plain Table 1"/>
              <w:tblPr><w:tblStyleRowBandSize w:val="1"/><w:tblStyleColBandSize w:val="1"/>
                <w:tblBorders><w:top w:val="single" w:sz="4" w:space="0" w:color="BFBFBF"/><w:insideH w:val="single" w:sz="4" w:space="0" w:color="BFBFBF"/></w:tblBorders></w:tblPr>
              <w:tblStylePr w:type="firstRow"><w:rPr><w:b/><w:bCs/></w:rPr></w:tblStylePr>
              <w:tblStylePr w:type="band1Horz"><w:tblPr/><w:tcPr><w:shd w:val="clear" w:color="auto" w:fill="F2F2F2"/></w:tcPr></w:tblStylePr>
            </w:style>
            """;
        var parsed = TableStyles.Parse(XElement.Parse(xml));
        Assert.Equal("Plain Table 1", parsed.Name);
        Assert.Equal(new StyleBorder(0.5, "#BFBFBF"), parsed.Borders.Top);
        Assert.True(parsed.Parts[TablePart.FirstRow].Bold);
        Assert.Equal("#F2F2F2", parsed.Parts[TablePart.Band1Horz].Fill);
        var gallery = TableStyles.Find("Plain Table 1")!;
        Assert.Equal(gallery.Parts[TablePart.Band1Horz].Fill, parsed.Parts[TablePart.Band1Horz].Fill);
    }

    [Fact]
    public void Styles_are_kept_in_files()
    {
        var table = new TableFormat { Id = 1, RowCount = 1, ColumnCount = 1, StyleName = "Grid Table 4 - Accent 1", Look = new TableLook { BandedRows = false } };
        var doc = new TextDocument(new[]
        {
            new Paragraph(""),
            new Paragraph("a", null, ParagraphFormat.Default with { Table = table, Cell = new TableCellRef() }),
            new Paragraph(""),
        }) { TableStyles = new[] { new TableStyleDefinition { Name = "Mine" } } };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(doc));
        Assert.Equal(("Grid Table 4 - Accent 1", false), (back.Tables()[0].Format.StyleName, back.Tables()[0].Format.ShownLook.BandedRows));
        Assert.Equal("Mine", back.TableStyles.Single().Name);

        // RTF: the style #Writer named before the table.
        var rtf = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}{\*\swtablestyle Grid Table 4 - Accent 1;h--f--}\trowd\cellx2000\pard\intbl a\cell\row\pard\par}");
        var format = rtf.Tables()[0].Format;
        Assert.Equal("Grid Table 4 - Accent 1", format.StyleName);
        Assert.Equal((true, false, false, true), (format.ShownLook.HeaderRow, format.ShownLook.TotalRow, format.ShownLook.BandedRows, format.ShownLook.FirstColumn));
    }
}

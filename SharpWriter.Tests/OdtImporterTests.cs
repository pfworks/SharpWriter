using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 56: OpenDocument Text read as #Writer's, Word's own .odt above all (Fixtures/word-saved.odt, saved by Word from #Writer's).</summary>
public class OdtImporterTests
{
    private static TextDocument WordSaved() => OdtImporter.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "word-saved.odt")));

    [Fact]
    public void Word_s_odt_is_known_by_its_bytes()
    {
        Assert.True(OdtImporter.LooksLikeOdt(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "word-saved.odt"))));
        Assert.False(OdtImporter.LooksLikeOdt(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "word-sample.docx"))));
        Assert.False(OdtImporter.LooksLikeOdt(Encoding.ASCII.GetBytes("plain text")));
    }

    [Fact]
    public void Word_s_headings_lettering_lists_and_links()
    {
        var d = WordSaved();
        Assert.Equal("Heading 1", d.Paragraphs[0].Format.StyleName);
        Assert.Equal("The Garden Report", d.Paragraphs[0].Text);
        Assert.Equal(BreakKind.None, d.Paragraphs[0].Format.BreakBefore);   // Word's first page break is no break
        var lettering = d.Paragraphs[1].Runs;
        Assert.True(lettering.First(r => r.Text == "bold").Format.Bold);
        Assert.True(lettering.First(r => r.Text == "italic").Format.Italic);
        Assert.True(lettering.First(r => r.Text == "underlined").Format.Underline);
        Assert.Equal("#C00000", lettering.First(r => r.Text == "red").Format.Foreground);
        Assert.Equal("#FFFF00", lettering.First(r => r.Text == "highlighted").Format.Highlight);
        Assert.Equal(VerticalPosition.Superscript, lettering.First(r => r.Text == "2").Format.Position);
        Assert.True(lettering.First(r => r.Text == "small caps").Format.SmallCaps);
        Assert.Equal("https://example.org/", lettering.First(r => r.Text == "the site").Format.Link);
        var lists = d.Paragraphs.Where(p => p.Format.IsList).Select(p => $"{p.Format.List} {p.Format.ListLevel} {p.Text}");
        Assert.Equal(new[] { "Bullet 0 A bullet", "Bullet 1 A bullet within it", "Bullet 0 Another bullet", "Number 0 First", "Number 0 Second" }, lists);
    }

    [Fact]
    public void Word_s_notes_fields_comments_and_hidden_text()
    {
        var d = WordSaved();
        var runs = d.Paragraphs.SelectMany(p => p.Runs).ToList();
        Assert.Equal(new[] { "The footnote.", "The endnote." }, runs.Where(r => r.IsNote).Select(r => r.Note!.Text.Trim()));
        Assert.Equal("Fruit:Apples", runs.Single(r => r.IsIndexMark).IndexMark!.Entry);
        Assert.Equal(new DateFieldContent(DateFieldKind.Date, "d MMMM yyyy"), runs.Single(r => r.IsDateField).DateField);   // from Word's ODF date style
        Assert.True(runs.Single(r => r.Text == " (hidden)").Format.Hidden);
        Assert.Equal(2, runs.Count(r => r.IsImage));   // the picture, and the equation as Word kept it: a picture
        var comment = Assert.Single(d.Comments);
        Assert.Equal(("A. Gardener", "Is this right?"), (comment.Author, comment.Text));
        Assert.Equal("Commented words.", string.Concat(runs.Where(r => r.Format.Comments != null).Select(r => r.Text)));
    }

    [Fact]
    public void Word_s_table_merged_cells_and_a_table_in_a_cell()
    {
        var cells = WordSaved().Paragraphs.Where(p => p.Format.InTable)
            .Select(p => string.Join(">", p.Format.TableLevels().Select(l => $"{l.Cell.Row},{l.Cell.Column}{(l.Cell.ColumnSpan > 1 ? "x" + l.Cell.ColumnSpan : "")}")) + " " + p.Text).ToList();
        Assert.Contains("1,0x2 Two columns merged", cells);
        Assert.Contains("1,2 3", cells);
        Assert.Contains("2,2>0,0 inner one", cells);
        Assert.Contains("2,2>0,1 inner two", cells);
        var table = WordSaved().Paragraphs.First(p => p.Format.InTable).Format.Table!;
        Assert.Equal((3, 3, 1), (table.RowCount, table.ColumnCount, table.HeaderRows));
    }

    [Fact]
    public void Word_s_sections_their_pages_headers_footers_and_properties()
    {
        var d = WordSaved();
        var sections = d.Sections();
        Assert.Equal(2, sections.Count);
        Assert.Equal((PageOrientation.Portrait, PageOrientation.Landscape), (sections[0].Setup.Orientation, sections[1].Setup.Orientation));
        Assert.Equal("Report", sections[0].Header.Center);
        Assert.Equal("Page {page} of {pages}", sections[0].Footer.Right);
        Assert.Equal("Second section", sections[1].Header.Left);
        Assert.True(sections[1].Footer.IsEmpty);
        Assert.Equal(BreakKind.None, d.Paragraphs[sections[1].FirstParagraph].Format.BreakBefore);   // the section's master page makes the new page
        Assert.Equal(("The Garden", "A. Gardener"), (d.Properties.Title, d.Properties.Author));
        Assert.Equal("Georgia", d.Styles.Get(StyleSheet.NormalStyle).Character.FontFamily);
    }

    [Fact]
    public void White_space_as_ODF_reads_it()
    {
        // A space alone between two spans is a space; a run of white space is one; text:s counts; leading space goes.
        var d = Read("""<text:p>  Two <text:span>words</text:span> <text:span>apart</text:span>,<text:s text:c="3"/>three  spaces<text:tab/>tab<text:line-break/>line</text:p>""");
        Assert.Equal("Two words apart,   three spaces\ttab\u2028line", d.Paragraphs[0].Text);
    }

    [Theory]
    [InlineData("dddd, MMMM d, yyyy")]
    [InlineData("M/d/yyyy")]
    [InlineData("d-MMM-yy")]
    [InlineData("h:mm AM/PM")]
    [InlineData("HH:mm:ss")]
    [InlineData("yyyy-MM-dd")]
    public void Date_pictures_go_to_ODF_data_styles_and_back(string picture) =>
        Assert.Equal(picture, OdfDates.Picture(OdfDates.Style("N1", picture)));

    /// <summary>A .odt of one body, made by hand.</summary>
    private static TextDocument Read(string body)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var w = new StreamWriter(zip.CreateEntry("mimetype").Open())) w.Write("application/vnd.oasis.opendocument.text");
            using (var w = new StreamWriter(zip.CreateEntry("content.xml").Open()))
                w.Write("""<office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" """ +
                        """xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0"><office:body><office:text>""" + body + "</office:text></office:body></office:document-content>");
        }
        return OdtImporter.Read(stream.ToArray());
    }
}

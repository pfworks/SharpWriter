using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// What reading real-world Word documents beside Word found (the corpus
/// harness): content controls around rows and cells, smart tags, spaces Word
/// does not count, tables of more than 200 rows, and a document nested
/// thousands deep that used to take the app down.
/// </summary>
public class DocxCorpusTests
{
    static TextDocument Read(string body) => DocxImporter.Read(DocxImporterTests.Docx(body));
    static TextDocument Read(string body, string section) => DocxImporter.Read(DocxImporterTests.Docx(body, section: section));

    static string Cell(string text) => $"<w:tc><w:p><w:r><w:t>{text}</w:t></w:r></w:p></w:tc>";

    [Fact]
    public void Content_controls_around_rows_and_cells_keep_their_text()
    {
        var body =
            "<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid>" +
            "<w:tr>" + Cell("plain") + "<w:sdt><w:sdtPr/><w:sdtContent>" + Cell("in a control") + "</w:sdtContent></w:sdt></w:tr>" +
            "<w:sdt><w:sdtPr/><w:sdtContent><w:tr>" + Cell("a row") + Cell("in a control") + "</w:tr></w:sdtContent></w:sdt>" +
            "</w:tbl><w:p/>";
        var d = Read(body);
        var region = d.Tables().Single();
        Assert.Equal((2, 2), (region.RowCount, region.ColumnCount));
        Assert.Contains("in a control", d.GetText());
        Assert.Contains("a row", d.GetText());
    }

    [Fact]
    public void Smart_tags_only_wrap_their_runs()
    {
        var d = Read("<w:p><w:r><w:t xml:space=\"preserve\">Went to </w:t></w:r>" +
                     "<w:smartTag w:uri=\"urn:schemas-microsoft-com:office:smarttags\" w:element=\"place\">" +
                     "<w:smartTag w:uri=\"urn:schemas-microsoft-com:office:smarttags\" w:element=\"PlaceName\"><w:r><w:t>Carnegie Mellon</w:t></w:r></w:smartTag>" +
                     "</w:smartTag><w:r><w:t xml:space=\"preserve\"> University.</w:t></w:r></w:p>");
        Assert.Equal("Went to Carnegie Mellon University.", d.Paragraphs[0].Text);
    }

    [Fact]
    public void Spaces_at_a_runs_ends_count_only_when_it_says_preserve_as_in_Word()
    {
        var d = Read("<w:p><w:r><w:t>Before </w:t></w:r><w:r><w:t> after</w:t></w:r>" +
                     "<w:r><w:t xml:space=\"preserve\"> kept </w:t></w:r><w:r><w:t>end</w:t></w:r></w:p>");
        Assert.Equal("Beforeafter kept end", d.Paragraphs[0].Text);
    }

    [Fact]
    public void A_table_of_more_than_200_rows_comes_in_whole()
    {
        var rows = string.Concat(Enumerable.Range(1, 350).Select(i => "<w:tr>" + Cell($"row{i}") + "</w:tr>"));
        var d = Read("<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid>" + rows + "</w:tbl><w:p/>");
        Assert.Equal(350, d.Tables().Single().RowCount);
        Assert.Contains("row350", d.GetText());
    }

    [Fact]
    public void A_heading_by_outline_level_is_a_heading_however_its_style_is_named()
    {
        const string styles =
            """<w:style w:type="paragraph" w:styleId="SectionHeading"><w:name w:val="Section Heading"/><w:pPr><w:outlineLvl w:val="0"/></w:pPr></w:style>""" +
            """<w:style w:type="paragraph" w:styleId="Titre2"><w:name w:val="Titre 2"/><w:pPr><w:outlineLvl w:val="1"/></w:pPr></w:style>""" +
            """<w:style w:type="paragraph" w:styleId="CorpTitre"><w:name w:val="Corp Titre"/><w:basedOn w:val="Titre2"/></w:style>""" +
            """<w:style w:type="paragraph" w:styleId="Deep"><w:name w:val="Deep"/><w:pPr><w:outlineLvl w:val="5"/></w:pPr></w:style>""";
        var body =
            """<w:p><w:pPr><w:pStyle w:val="SectionHeading"/></w:pPr><w:r><w:t>Experience</w:t></w:r></w:p>""" +
            """<w:p><w:pPr><w:pStyle w:val="CorpTitre"/></w:pPr><w:r><w:t>Inherited</w:t></w:r></w:p>""" +
            """<w:p><w:pPr><w:outlineLvl w:val="2"/></w:pPr><w:r><w:t>Its own level</w:t></w:r></w:p>""" +
            """<w:p><w:pPr><w:pStyle w:val="Deep"/></w:pPr><w:r><w:t>Level six</w:t></w:r></w:p>""" +
            """<w:p><w:r><w:t>Body</w:t></w:r></w:p>""";
        // Since Phase 42 a style of the file's own is kept, as a style of that outline level; a level on a Normal paragraph is a Heading.
        var d = DocxImporter.Read(DocxImporterTests.Docx(body, styles));
        var p = d.Paragraphs;
        Assert.Equal(new[] { "Section Heading", "Corp Titre", "Heading 3", "Deep", "Normal" }, p.Take(5).Select(x => x.Format.StyleName));
        Assert.Equal(new[] { 1, 2, 3, 6, 0 }, p.Take(5).Select(x => DocumentOutline.LevelOf(d, x)));
    }

    const string TextBoxRun =
        "<w:r><mc:AlternateContent xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" " +
        "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\" xmlns:v=\"urn:schemas-microsoft-com:vml\">" +
        "<mc:Choice Requires=\"wps\"><w:drawing><wp:anchor xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\">" +
        "<wp:extent cx=\"1270000\" cy=\"635000\"/><wp:docPr id=\"1\" name=\"Text Box 1\"/>" +
        "<a:graphic xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\">" +
        "<wps:wsp><wps:txbx><w:txbxContent><w:p><w:r><w:t>Inside the box.</w:t></w:r></w:p><w:p><w:r><w:t>Its second line.</w:t></w:r></w:p></w:txbxContent></wps:txbx></wps:wsp>" +
        "</a:graphicData></a:graphic></wp:anchor></w:drawing></mc:Choice>" +
        "<mc:Fallback><w:pict><v:shape><v:textbox><w:txbxContent><w:p><w:r><w:t>Inside the box.</w:t></w:r></w:p><w:p><w:r><w:t>Its second line.</w:t></w:r></w:p></w:txbxContent></v:textbox></v:shape></w:pict></mc:Fallback>" +
        "</mc:AlternateContent></w:r>";

    [Fact]
    public void A_text_box_keeps_its_words_ruled_round_after_its_paragraph_read_once()
    {
        var d = Read("<w:p><w:r><w:t xml:space=\"preserve\">Before the box. </w:t></w:r>" + TextBoxRun + "<w:r><w:t>After.</w:t></w:r></w:p><w:p><w:r><w:t>Next.</w:t></w:r></w:p>");
        Assert.Equal(new[] { "Before the box. After.", "Inside the box.", "Its second line.", "Next." }, d.Paragraphs.Select(p => p.Text));
        Assert.All(d.Paragraphs.Skip(1).Take(2), p => Assert.Equal(BoxEdges.All, p.Format.Box?.Edges));
        Assert.Null(d.Paragraphs[0].Format.Box);
    }

    [Fact]
    public void A_text_box_in_old_VML_alone_keeps_its_words_too()
    {
        var d = Read("<w:p><w:r><w:pict xmlns:v=\"urn:schemas-microsoft-com:vml\"><v:shape><v:textbox><w:txbxContent><w:p><w:r><w:t>Old box.</w:t></w:r></w:p></w:txbxContent></v:textbox></v:shape></w:pict></w:r></w:p>");
        Assert.Contains("Old box.", d.Paragraphs.Select(p => p.Text));
    }

    [Fact]
    public void White_words_on_a_shape_show_on_its_fill_or_turn_dark_without_one()
    {
        static string Shape(string fill) =>
            "<w:p><w:r><w:drawing><wp:anchor xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\"><wp:docPr id=\"3\" name=\"Shape\"/>" +
            "<a:graphic xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\">" +
            "<wps:wsp xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"><wps:spPr>" + fill + "</wps:spPr><wps:txbx><w:txbxContent>" +
            "<w:p><w:r><w:rPr><w:color w:val=\"FFFFFF\"/></w:rPr><w:t>White words</w:t></w:r></w:p></w:txbxContent></wps:txbx></wps:wsp>" +
            "</a:graphicData></a:graphic></wp:anchor></w:drawing></w:r></w:p>";

        var themed = Read(Shape("<a:solidFill><a:schemeClr val=\"accent1\"/></a:solidFill>")).Paragraphs.First(p => p.Text == "White words");
        Assert.Equal("", themed.Runs[0].Format.Foreground);   // no fill the model can draw: dark on white

        var plain = Read(Shape("<a:solidFill><a:srgbClr val=\"1F5FA8\"/></a:solidFill>")).Paragraphs.First(p => p.Text == "White words");
        Assert.Equal("#1F5FA8", plain.Format.Box?.Fill);
        Assert.Equal("#FFFFFF", plain.Runs[0].Format.Foreground);   // white, on the shape's blue
    }

    [Fact]
    public void A_chart_is_a_placeholder_naming_it()
    {
        var d = Read("<w:p><w:r><w:drawing><wp:inline xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\">" +
                     "<wp:extent cx=\"5486400\" cy=\"3200400\"/><wp:docPr id=\"2\" name=\"Chart 1\" title=\"Sales by quarter\"/>" +
                     "<a:graphic xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"/></a:graphic>" +
                     "</wp:inline></w:drawing></w:r></w:p>");
        Assert.Contains("[Chart: Sales by quarter]", d.Paragraphs.Select(p => p.Text));
    }

    [Fact]
    public void A_list_in_a_table_cell_is_kept_and_numbered_as_Word_numbers_it()
    {
        const string numbering =
            """<w:abstractNum w:abstractNumId="0"><w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%1."/></w:lvl></w:abstractNum>""" +
            """<w:num w:numId="1"><w:abstractNumId w:val="0"/></w:num>""";
        static string Item(string text) => $"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr><w:r><w:t>{text}</w:t></w:r></w:p>";
        var body = "<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr>" +
                   "<w:tc>" + Item("Dig") + Item("Sow") + "</w:tc><w:tc>" + Item("Water") + "</w:tc></w:tr></w:tbl><w:p/>";
        var d = DocxImporter.Read(DocxImporterTests.Docx(body, numbering: numbering));
        Assert.All(d.Paragraphs.Where(p => p.Format.InTable), p => Assert.Equal(ListKind.Number, p.Format.List));
        // One numbering instance counts on into the next cell, as Word showed (asked 2026-11-15, Phase 46);
        // this said 1. 2. 1. while lists from Word were read as #Writer's plain ones, each cell its own.
        Assert.Equal(new[] { "1.", "2.", "3." }, d.ListMarkers().Where(m => m.Length > 0));
    }

    [Fact]
    public void RTF_list_items_in_a_cell_are_kept()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi\trowd\cellx3000\pard\intbl{\pntext \'95\tab}{\*\pn\pnlvlblt{\pntxtb \'95}}Spade\par" +
                                 @"\pard\intbl{\pntext \'95\tab}{\*\pn\pnlvlblt{\pntxtb \'95}}Rake\cell\row\pard After.\par}");
        Assert.Equal(new[] { "Spade", "Rake" }, d.Paragraphs.Where(p => p.Format.InTable && p.Format.IsList).Select(p => p.Text));
    }

    [Fact]
    public void A_document_nested_thousands_deep_is_refused_not_a_crash()
    {
        // Tables inside tables, far deeper than any document: the library would recurse off the stack.
        var depth = 2000;
        var open = string.Concat(Enumerable.Repeat("<w:tbl><w:tr><w:tc>", depth));
        var close = string.Concat(Enumerable.Repeat("<w:p/></w:tc></w:tr></w:tbl>", depth));
        var error = Assert.Throws<FormatException>(() => Read(open + close + "<w:p/>"));
        Assert.Contains("nests", error.Message);
    }

    // ---- what laying the pages out beside Word's found ------------------

    [Fact]
    public void Contextual_spacing_leaves_out_the_space_between_paragraphs_of_one_style()
    {
        const string styles =
            """<w:style w:type="paragraph" w:styleId="ListParagraph"><w:name w:val="List Paragraph"/><w:pPr><w:spacing w:after="160"/><w:contextualSpacing/></w:pPr></w:style>""";
        string Item(string text) => $"""<w:p><w:pPr><w:pStyle w:val="ListParagraph"/></w:pPr><w:r><w:t>{text}</w:t></w:r></w:p>""";
        var d = DocxImporter.Read(DocxImporterTests.Docx(Item("Dig") + Item("Sow") + Item("Water") + "<w:p><w:r><w:t>After.</w:t></w:r></w:p>", styles));
        Assert.Equal(new[] { 0.0, 0.0, 8.0 }, d.Paragraphs.Take(3).Select(p => p.Format.SpaceAfter));   // the last is followed by another style
    }

    [Fact]
    public void A_paragraph_that_is_only_a_page_break_stays_and_the_next_starts_the_page_as_in_Word()
    {
        var d = Read("<w:p><w:r><w:t>Before.</w:t></w:r></w:p><w:p><w:r><w:br w:type=\"page\"/></w:r></w:p><w:p><w:r><w:t>After.</w:t></w:r></w:p>");
        Assert.Equal(new[] { "Before.", "", "After." }, d.Paragraphs.Select(p => p.Text));
        Assert.Equal(new[] { BreakKind.None, BreakKind.None, BreakKind.Page }, d.Paragraphs.Select(p => p.Format.BreakBefore));
    }

    [Fact]
    public void An_empty_paragraph_holding_a_section_break_takes_no_room()
    {
        const string columns = """<w:type w:val="continuous"/><w:cols w:num="2" w:space="720"/>""";
        var d = Read("<w:p><w:r><w:t>One column.</w:t></w:r></w:p><w:p><w:pPr><w:sectPr><w:cols w:space=\"720\"/></w:sectPr></w:pPr></w:p>" +
                     "<w:p><w:r><w:t>Two columns.</w:t></w:r></w:p>", columns);
        Assert.Equal(new[] { "One column.", "Two columns." }, d.Paragraphs.Select(p => p.Text));
        Assert.Equal(SectionStart.Continuous, d.Paragraphs[0].Format.SectionEnd?.Break);
        Assert.Equal(2, d.Sections()[1].Setup.Columns);
    }

    [Fact]
    public void A_page_break_alone_before_a_section_mark_breaks_before_the_next_section()
    {
        const string columns = """<w:type w:val="continuous"/><w:cols w:num="2" w:space="720"/>""";
        var d = Read("<w:p><w:r><w:t>Page one.</w:t></w:r></w:p><w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>" +
                     "<w:p><w:pPr><w:sectPr><w:cols w:space=\"720\"/></w:sectPr></w:pPr></w:p><w:p><w:r><w:t>Page two.</w:t></w:r></w:p>", columns);
        Assert.Equal(new[] { "Page one.", "", "Page two." }, d.Paragraphs.Select(p => p.Text));
        Assert.NotNull(d.Paragraphs[1].Format.SectionEnd);
        Assert.Equal(new[] { BreakKind.None, BreakKind.None, BreakKind.Page }, d.Paragraphs.Select(p => p.Format.BreakBefore));
    }

    [Fact]
    public void At_least_line_spacing_is_never_less_than_the_lines_own()
    {
        var d = Read("<w:p><w:pPr><w:spacing w:line=\"23\" w:lineRule=\"atLeast\"/></w:pPr><w:r><w:t>At least a little.</w:t></w:r></w:p>" +
                     "<w:p><w:pPr><w:spacing w:line=\"552\" w:lineRule=\"atLeast\"/></w:pPr><w:r><w:rPr><w:sz w:val=\"24\"/></w:rPr><w:t>At least double.</w:t></w:r></w:p>" +
                     "<w:p><w:pPr><w:spacing w:line=\"138\" w:lineRule=\"exact\"/></w:pPr><w:r><w:rPr><w:sz w:val=\"24\"/></w:rPr><w:t>Exactly half.</w:t></w:r></w:p>");
        // Kept as Word's rules since Phase 41; the layout makes "at least" no less than the line's own.
        Assert.Equal((LineSpacingRule.AtLeast, 1.15), (d.Paragraphs[0].Format.LineRule, d.Paragraphs[0].Format.LinePoints));
        Assert.Equal((LineSpacingRule.AtLeast, 27.6), (d.Paragraphs[1].Format.LineRule, d.Paragraphs[1].Format.LinePoints));
        Assert.Equal((LineSpacingRule.Exactly, 6.9), (d.Paragraphs[2].Format.LineRule, d.Paragraphs[2].Format.LinePoints));
    }

    /// <summary>A Word document, as Word writes one: with docProps/app.xml naming it.</summary>
    static byte[] FromWord(byte[] docx)
    {
        using var stream = new MemoryStream();
        stream.Write(docx);
        using (var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(stream, true))
        {
            var app = package.AddExtendedFilePropertiesPart();
            app.Properties = new DocumentFormat.OpenXml.ExtendedProperties.Properties(
                new DocumentFormat.OpenXml.ExtendedProperties.Application("Microsoft Office Word"));
        }
        return stream.ToArray();
    }

    [Fact]
    public void A_Word_table_has_no_room_above_and_below_its_text_unless_it_says()
    {
        const string table = "<w:tbl><w:tblPr>{0}</w:tblPr><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr>" +
                             "<w:tc><w:p><w:r><w:t>Cell</w:t></w:r></w:p></w:tc></w:tr></w:tbl><w:p/>";
        var plain = DocxImporter.Read(FromWord(DocxImporterTests.Docx(string.Format(table, ""))));
        Assert.Equal((5.4, 0.0), (plain.Tables().Single().Format.CellPadding, plain.Tables().Single().Format.VerticalPadding));

        var padded = DocxImporter.Read(FromWord(DocxImporterTests.Docx(string.Format(table,
            "<w:tblCellMar><w:top w:w=\"60\" w:type=\"dxa\"/><w:left w:w=\"144\" w:type=\"dxa\"/><w:bottom w:w=\"60\" w:type=\"dxa\"/><w:right w:w=\"144\" w:type=\"dxa\"/></w:tblCellMar>"))));
        Assert.Equal((7.2, 3.0), (padded.Tables().Single().Format.CellPadding, padded.Tables().Single().Format.VerticalPadding));

        // A file #Writer wrote before it said: no app.xml, and padding all round, as it was.
        var older = DocxImporter.Read(DocxImporterTests.Docx(string.Format(table, "")));
        Assert.Null(older.Tables().Single().Format.CellPaddingVertical);
    }

    [Fact]
    public void An_RTF_table_with_Words_padding_has_none_above_unless_it_says()
    {
        var word = RtfImporter.Read(@"{\rtf1\ansi\trowd\trgaph108\trpaddl108\trpaddr108\trpaddfl3\trpaddfr3\cellx3000\pard\intbl Cell\cell\row\pard After.\par}");
        Assert.Equal(0.0, word.Tables().Single().Format.VerticalPadding);
        var said = RtfImporter.Read(@"{\rtf1\ansi\trowd\trgaph108\trpaddt60\trpaddb60\trpaddft3\trpaddfb3\cellx3000\pard\intbl Cell\cell\row\pard After.\par}");
        Assert.Equal(3.0, said.Tables().Single().Format.VerticalPadding);
        var bare = RtfImporter.Read(@"{\rtf1\ansi\trowd\trgaph108\cellx3000\pard\intbl Cell\cell\row\pard After.\par}");
        Assert.Null(bare.Tables().Single().Format.CellPaddingVertical);
    }

    [Fact]
    public void RTF_at_least_spacing_is_never_less_than_the_lines_own_and_exact_is_kept()
    {
        // Kept as Word's rules since Phase 41; the layout makes "at least" no less than the line's own.
        var d = RtfImporter.Read(@"{\rtf1\ansi\fs24\pard\sl23\slmult0 At least.\par\pard\sl-138\slmult0 Exactly.\par}");
        Assert.Equal((LineSpacingRule.AtLeast, 1.15), (d.Paragraphs[0].Format.LineRule, d.Paragraphs[0].Format.LinePoints));
        Assert.Equal((LineSpacingRule.Exactly, 6.9), (d.Paragraphs[1].Format.LineRule, d.Paragraphs[1].Format.LinePoints));
    }
}

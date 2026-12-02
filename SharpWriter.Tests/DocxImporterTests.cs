using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

public class DocxImporterTests
{
    private const string Ns =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" " +
        "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" " +
        "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
        "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
        "xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"";

    private static readonly byte[] TinyPng =
    {
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
        0x00, 0x00, 0x00, 0x40, 0x00, 0x00, 0x00, 0x20,   // 64 x 32
        0x08, 0x06, 0x00, 0x00, 0x00,
    };

    private static void Feed(OpenXmlPart part, string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        part.FeedData(stream);
    }

    /// <summary>
    /// A .docx made by hand: the body's XML, with "{img}" standing for a PNG's
    /// relationship id and "{emf}" for an EMF's, and whatever other parts a test needs.
    /// </summary>
    internal static byte[] Docx(string body, string? styles = null, string? numbering = null,
                               string? header = null, string? footer = null, string section = "")
    {
        using var stream = new MemoryStream();
        using (var package = WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            if (styles != null) Feed(main.AddNewPart<StyleDefinitionsPart>(), $"<w:styles {Ns}>{styles}</w:styles>");
            if (numbering != null) Feed(main.AddNewPart<NumberingDefinitionsPart>(), $"<w:numbering {Ns}>{numbering}</w:numbering>");

            var references = "";
            if (header != null)
            {
                var part = main.AddNewPart<HeaderPart>();
                Feed(part, $"<w:hdr {Ns}>{header}</w:hdr>");
                references += $"<w:headerReference w:type=\"default\" r:id=\"{main.GetIdOfPart(part)}\"/>";
            }
            if (footer != null)
            {
                var part = main.AddNewPart<FooterPart>();
                Feed(part, $"<w:ftr {Ns}>{footer}</w:ftr>");
                references += $"<w:footerReference w:type=\"default\" r:id=\"{main.GetIdOfPart(part)}\"/>";
            }

            if (body.Contains("{img}"))
            {
                var image = main.AddImagePart(ImagePartType.Png);
                image.FeedData(new MemoryStream(TinyPng));
                body = body.Replace("{img}", main.GetIdOfPart(image));
            }
            if (body.Contains("{emf}"))
            {
                var image = main.AddImagePart(ImagePartType.Emf);
                image.FeedData(new MemoryStream(new byte[] { 1, 2, 3, 4 }));
                body = body.Replace("{emf}", main.GetIdOfPart(image));
            }

            Feed(main, $"<w:document {Ns}><w:body>{body}<w:sectPr>{references}{section}</w:sectPr></w:body></w:document>");
        }
        return stream.ToArray();
    }

    private static TextDocument Read(string body, string? styles = null, string? numbering = null,
                                     string? header = null, string? footer = null, string section = "") =>
        DocxImporter.Read(Docx(body, styles, numbering, header, footer, section));

    private static string P(string runs, string pPr = "") => $"<w:p><w:pPr>{pPr}</w:pPr>{runs}</w:p>";
    private static string R(string text, string rPr = "") => $"<w:r><w:rPr>{rPr}</w:rPr><w:t xml:space=\"preserve\">{text}</w:t></w:r>";
    private static string Texts(TextDocument d) => string.Join("|", d.Paragraphs.Select(p => p.Text));
    private static Run RunWith(TextDocument d, string text) => d.Paragraphs.SelectMany(p => p.Runs).First(r => r.Text.Contains(text));

    // ---- text and inheritance ---------------------------------------------

    [Fact]
    public void ParagraphsAndRunsAreRead() =>
        Assert.Equal("One two|Three", Texts(Read(P(R("One ") + R("two")) + P(R("Three")))));

    [Fact]
    public void FormattingIsInheritedThroughDefaultsAndStyles()
    {
        const string styles =
            """
            <w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="Georgia" w:hAnsi="Georgia"/><w:sz w:val="22"/></w:rPr></w:rPrDefault>
              <w:pPrDefault><w:pPr><w:spacing w:after="120"/></w:pPr></w:pPrDefault></w:docDefaults>
            <w:style w:type="paragraph" w:styleId="Base"><w:name w:val="Base"/><w:rPr><w:b/></w:rPr></w:style>
            <w:style w:type="paragraph" w:styleId="Body"><w:name w:val="Body"/><w:basedOn w:val="Base"/><w:pPr><w:jc w:val="center"/></w:pPr><w:rPr><w:i/></w:rPr></w:style>
            """;
        var d = Read(P(R("styled", "<w:color w:val=\"D02020\"/>"), "<w:pStyle w:val=\"Body\"/>"), styles);
        var f = RunWith(d, "styled").Format;
        Assert.Equal(("Georgia", 11.0, true, true, "#D02020"), (f.FontFamily, f.FontSize, f.Bold, f.Italic, f.Foreground));
        Assert.Equal(ParagraphAlignment.Center, d.Paragraphs[0].Format.Alignment);
        Assert.Equal(6, d.Paragraphs[0].Format.SpaceAfter);
    }

    [Fact]
    public void ADirectOffOverridesAStylesOn()
    {
        const string styles = """<w:style w:type="paragraph" w:styleId="Strong"><w:name w:val="Strong"/><w:rPr><w:b/></w:rPr></w:style>""";
        var d = Read(P(R("on") + R("off", "<w:b w:val=\"0\"/>"), "<w:pStyle w:val=\"Strong\"/>"), styles);
        Assert.True(RunWith(d, "on").Format.Bold);
        Assert.False(RunWith(d, "off").Format.Bold);
    }

    [Fact]
    public void ACharacterStyleAppliesToItsRun()
    {
        const string styles = """<w:style w:type="character" w:styleId="Emph"><w:name w:val="Emphasis"/><w:rPr><w:i/></w:rPr></w:style>""";
        Assert.True(RunWith(Read(P(R("x", "<w:rStyle w:val=\"Emph\"/>")), styles), "x").Format.Italic);
    }

    [Fact]
    public void WithNoDefaultsAtAllWordsOwnApply()
    {
        var f = RunWith(Read(P(R("bare"))), "bare").Format;
        Assert.Equal(10, f.FontSize);
        Assert.Equal("", f.Foreground);
    }

    [Fact]
    public void AStyleSharpWriterAlsoHasIsKeptByName()
    {
        const string styles = """<w:style w:type="paragraph" w:styleId="Heading2"><w:name w:val="heading 2"/></w:style>""";
        Assert.Equal("Heading 2", Read(P(R("Title"), "<w:pStyle w:val=\"Heading2\"/>"), styles).Paragraphs[0].Format.StyleName);
    }

    [Fact]
    public void HighlightsAreReadNamedOrShaded()
    {
        var d = Read(P(R("named", "<w:highlight w:val=\"cyan\"/>") + R("shaded", "<w:shd w:val=\"clear\" w:fill=\"FFCC00\"/>") + R("plain")));
        Assert.Equal("#00FFFF", RunWith(d, "named").Format.Highlight);
        Assert.Equal("#FFCC00", RunWith(d, "shaded").Format.Highlight);
        Assert.Null(RunWith(d, "plain").Format.Highlight);
    }

    [Fact]
    public void UnderlineNoneIsNoUnderline()
    {
        var d = Read(P(R("u", "<w:u w:val=\"single\"/>") + R("n", "<w:u w:val=\"none\"/>")));
        Assert.True(RunWith(d, "u").Format.Underline);
        Assert.False(RunWith(d, "n").Format.Underline);
    }

    // ---- what is text and what is not -------------------------------------

    [Fact]
    public void RevisionsAreKeptAsTrackedChanges()
    {
        var document = Read(P(R("kept ") + "<w:del w:id=\"1\" w:author=\"a\"><w:r><w:delText>gone </w:delText></w:r></w:del>" +
                              "<w:ins w:id=\"2\" w:author=\"b\">" + R("added") + "</w:ins>"));
        Assert.Equal("kept gone added", Texts(document));
        var runs = document.Paragraphs[0].Runs;
        Assert.Equal(new RevisionKind?[] { null, RevisionKind.Delete, RevisionKind.Insert }, runs.Select(r => r.Format.Revision?.Kind));
        Assert.Equal(new[] { "a", "b" }, runs.Skip(1).Select(r => r.Format.Revision!.Author));
        Assert.Equal("kept added", Revisions.Resolved(document).GetText());   // accepted, as it used to read
    }

    [Fact]
    public void HiddenTextIsKeptAsHidden()
    {
        // Since Phase 43: kept, hidden, taking no room until formatting marks show it.
        var d = Read(P(R("seen") + R(" hidden", "<w:vanish/>")));
        Assert.Equal("seen hidden", Texts(d));
        Assert.True(d.Paragraphs[0].Runs.Single(r => r.Text == " hidden").Format.Hidden);
    }

    [Fact]
    public void AFieldShowsItsResultNotItsInstruction() =>
        Assert.Equal("see the site",
                     Texts(Read(P(R("see ") +
                                  "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText> HYPERLINK \"https://x\" </w:instrText></w:r>" +
                                  "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>" + R("the site") +
                                  "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>"))));

    [Fact]
    public void LinksAndContentControlsAreReadThrough() =>
        Assert.Equal("a link and a control",
                     Texts(Read(P(R("a ") + "<w:hyperlink r:id=\"x\">" + R("link") + "</w:hyperlink>" + R(" and a ") +
                                  "<w:sdt><w:sdtContent>" + R("control") + "</w:sdtContent></w:sdt>"))));

    [Fact]
    public void ALineBreakStaysInsideItsParagraph()
    {
        var d = Read(P(R("one") + "<w:r><w:br/></w:r>" + R("two") + "<w:r><w:cr/></w:r>" + R("three"), "<w:jc w:val=\"right\"/>"));
        Assert.Equal("one" + TextDocument.LineBreak + "two" + TextDocument.LineBreak + "three", Texts(d));
        Assert.Equal(ParagraphAlignment.Right, Assert.Single(d.Paragraphs).Format.Alignment);
    }

    [Fact]
    public void TabsAndNonBreakingHyphensAreCharacters() =>
        Assert.Equal("a\tb" + (char)0x2011 + "c", Texts(Read(P("<w:r><w:t>a</w:t><w:tab/><w:t>b</w:t><w:noBreakHyphen/><w:t>c</w:t></w:r>"))));

    // ---- paragraphs ---------------------------------------------------------

    [Fact]
    public void ParagraphFormattingIsReadInPoints()
    {
        var f = Read(P(R("x"), "<w:spacing w:before=\"240\" w:after=\"120\" w:line=\"360\" w:lineRule=\"auto\"/>" +
                               "<w:ind w:left=\"720\" w:right=\"360\" w:hanging=\"180\"/><w:jc w:val=\"both\"/>")).Paragraphs[0].Format;
        Assert.Equal((12.0, 6.0, 1.5), (f.SpaceBefore, f.SpaceAfter, f.LineSpacing));
        Assert.Equal((36.0, 18.0, -9.0), (f.IndentLeft, f.IndentRight, f.FirstLineIndent));
        Assert.Equal(ParagraphAlignment.Justify, f.Alignment);
    }

    [Fact]
    public void ExactLineSpacingIsKeptAsAHeight()
    {
        var f = Read(P(R("x", "<w:sz w:val=\"24\"/>"), "<w:spacing w:line=\"360\" w:lineRule=\"exact\"/>")).Paragraphs[0].Format;
        Assert.Equal((LineSpacingRule.Exactly, 18.0, 1.0), (f.LineRule, f.LinePoints, f.LineSpacing));
    }

    // ---- lists ----------------------------------------------------------------

    private const string Numbering =
        """
        <w:abstractNum w:abstractNumId="0">
          <w:lvl w:ilvl="0"><w:numFmt w:val="bullet"/><w:pPr><w:ind w:left="720" w:hanging="360"/></w:pPr></w:lvl>
          <w:lvl w:ilvl="1"><w:numFmt w:val="decimal"/><w:pPr><w:ind w:left="1440" w:hanging="360"/></w:pPr></w:lvl>
        </w:abstractNum>
        <w:num w:numId="5"><w:abstractNumId w:val="0"/></w:num>
        """;

    private static string ListItem(string text, int level, string extra = "") =>
        P(R(text), $"<w:numPr><w:ilvl w:val=\"{level}\"/><w:numId w:val=\"5\"/></w:numPr>{extra}");

    [Fact]
    public void ListsTakeTheirKindFromTheirLevel()
    {
        var d = Read(ListItem("bullet", 0) + ListItem("number", 1) +
                     P(R("not"), "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"0\"/></w:numPr>"), numbering: Numbering);
        Assert.Equal((ListKind.Bullet, 0), (d.Paragraphs[0].Format.List, d.Paragraphs[0].Format.ListLevel));
        Assert.Equal((ListKind.Number, 1), (d.Paragraphs[1].Format.List, d.Paragraphs[1].Format.ListLevel));
        Assert.Equal(ListKind.None, d.Paragraphs[2].Format.List);
    }

    [Fact]
    public void AListItemsIndentIsWhatItSitsBeyondItsLevel()
    {
        // Level 0 at 36pt is the level's own text position (Phase 46: kept as the
        // list's definition, not as indent beyond #Writer's 24); an item's own
        // indent replaces its level's, as in Word, and is kept as what it sits beyond it.
        var d = Read(ListItem("level", 0) + ListItem("own", 0, "<w:ind w:left=\"2160\" w:hanging=\"360\"/>"), numbering: Numbering);
        Assert.Equal((0.0, (double?)36), (d.Paragraphs[0].Format.IndentLeft, d.Paragraphs[0].Format.ListTextAt));
        Assert.Equal(72, d.Paragraphs[1].Format.IndentLeft);
        Assert.Equal(new[] { 36.0, 108.0 }, d.Paragraphs.Select(p => p.Format.EffectiveIndentLeft));
        Assert.All(d.Paragraphs, p => Assert.Equal(0, p.Format.FirstLineIndent));
    }

    // ---- tables -----------------------------------------------------------------

    private static string Cell(string text, string tcPr = "") => $"<w:tc><w:tcPr>{tcPr}</w:tcPr>{P(R(text))}</w:tc>";

    [Fact]
    public void ATableKeepsItsMergesHeaderAndBorders()
    {
        var table =
            "<w:tbl><w:tblPr><w:tblBorders><w:top w:val=\"single\" w:sz=\"8\" w:color=\"336699\"/></w:tblBorders>" +
            "<w:tblCellMar><w:left w:w=\"144\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr>" +
            "<w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"4000\"/></w:tblGrid>" +
            "<w:tr><w:trPr><w:tblHeader/></w:trPr>" + Cell("wide", "<w:gridSpan w:val=\"3\"/><w:shd w:val=\"clear\" w:fill=\"DDEEFF\"/>") + "</w:tr>" +
            "<w:tr>" + Cell("tall", "<w:vMerge w:val=\"restart\"/>") + Cell("b1") + Cell("c1") + "</w:tr>" +
            "<w:tr>" + Cell("", "<w:vMerge/>") + Cell("b2") + Cell("c2") + "</w:tr>" +
            "</w:tbl>";
        var d = Read(P(R("before")) + table + P(R("after")));

        var region = d.Tables().Single();
        Assert.Equal("r0c0[1x3] r1c0[2x1] r1c1 r1c2 r2c1 r2c2", string.Join(" ", region.Cells()));
        Assert.Equal(new[] { 100.0, 150.0, 200.0 }, region.Format.ColumnWidths);
        Assert.True(region.Format.HeaderRow);
        Assert.Equal("#DDEEFF", region.Format.HeaderShading);
        Assert.Equal((1.0, "#336699", 7.2), (region.Format.BorderWidth, region.Format.BorderColor, region.Format.CellPadding));
        Assert.Equal("before|wide|tall|b1|c1|b2|c2|after", Texts(d));
    }

    [Fact]
    public void ARowStartingLateIsFilledAndANestedTableJoinsItsCell()
    {
        var inner = "<w:tbl><w:tr>" + Cell("in1") + Cell("in2") + "</w:tr></w:tbl>";
        var table =
            "<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid>" +
            "<w:tr><w:trPr><w:gridBefore w:val=\"1\"/></w:trPr>" + Cell("right") + "</w:tr>" +
            "<w:tr><w:tc>" + P(R("outer")) + inner + "</w:tc>" + Cell("x") + "</w:tr></w:tbl>";
        var d = Read(table);

        var region = d.Tables().Single();
        Assert.Equal((2, 2), (region.RowCount, region.ColumnCount));
        Assert.Equal("right", d.Paragraphs[region.Cell(0, 1)[0]].Text);
        Assert.Equal("", d.Paragraphs[region.Cell(0, 0)[0]].Text);
        Assert.Equal("outer|in1|in2", string.Join("|", region.Cell(1, 0).Select(i => d.Paragraphs[i].Text)));
        Assert.False(d.Paragraphs[0].Format.InTable);   // a paragraph before a table at the start
        Assert.False(d.Paragraphs[^1].Format.InTable);  // and after one at the end
    }

    // ---- pictures ---------------------------------------------------------------

    private static string Graphic(string id) =>
        "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic>" +
        $"<pic:blipFill><a:blip r:embed=\"{id}\"/></pic:blipFill></pic:pic></a:graphicData></a:graphic>";

    private static string Inline(string id) =>
        "<w:r><w:drawing><wp:inline><wp:extent cx=\"1219200\" cy=\"609600\"/><wp:docPr id=\"1\" name=\"p\" descr=\"A chart\"/>" +
        Graphic(id) + "</wp:inline></w:drawing></w:r>";

    private static string Anchor(string id, string wrap, string position) =>
        "<w:r><w:drawing><wp:anchor simplePos=\"0\" relativeHeight=\"1\" behindDoc=\"0\" locked=\"0\" layoutInCell=\"1\" allowOverlap=\"1\">" +
        $"<wp:simplePos x=\"0\" y=\"0\"/><wp:positionH relativeFrom=\"column\">{position}</wp:positionH>" +
        "<wp:positionV relativeFrom=\"paragraph\"><wp:posOffset>0</wp:posOffset></wp:positionV>" +
        $"<wp:extent cx=\"1219200\" cy=\"609600\"/>{wrap}<wp:docPr id=\"2\" name=\"f\"/>" + Graphic(id) + "</wp:anchor></w:drawing></w:r>";

    [Fact]
    public void AnInlinePictureIsAnImageRun()
    {
        var image = Read(P(R("x") + Inline("{img}") + R("y"))).Paragraphs[0].Runs.Single(r => r.IsImage).Image!;
        Assert.Equal(("png", 64, 32, 96.0, 48.0, "A chart"),
                     (image.Format, image.PixelWidth, image.PixelHeight, image.Width, image.Height, image.AltText));
        Assert.Equal(ImageWrap.None, image.Wrap);
    }

    [Theory]
    [InlineData("<wp:wrapSquare wrapText=\"bothSides\"/>", "<wp:align>right</wp:align>", ImageWrap.Right)]
    [InlineData("<wp:wrapSquare wrapText=\"bothSides\"/>", "<wp:align>left</wp:align>", ImageWrap.Left)]
    [InlineData("<wp:wrapTight wrapText=\"left\"><wp:wrapPolygon><wp:start x=\"0\" y=\"0\"/></wp:wrapPolygon></wp:wrapTight>", "<wp:posOffset>0</wp:posOffset>", ImageWrap.Right)]
    [InlineData("<wp:wrapSquare wrapText=\"bothSides\"/>", "<wp:posOffset>5080000</wp:posOffset>", ImageWrap.Right)]
    [InlineData("<wp:wrapNone/>", "<wp:align>right</wp:align>", ImageWrap.None)]
    [InlineData("<wp:wrapTopAndBottom/>", "<wp:align>right</wp:align>", ImageWrap.None)]
    public void AFloatingPictureFloatsWhereTextCanFlowBesideIt(string wrap, string position, ImageWrap expected) =>
        Assert.Equal(expected, Read(P(Anchor("{img}", wrap, position) + R("text"))).Paragraphs[0].Runs.Single(r => r.IsImage).Image!.Wrap);

    [Fact]
    public void APictureInAFormatThatCannotBeDrawnIsLeftOut() =>
        Assert.Equal("ab", Texts(Read(P(R("a") + Inline("{emf}") + R("b")))));

    // ---- headers and footers ----------------------------------------------------

    [Fact]
    public void HeaderAndFooterKeepTheirPageFields()
    {
        var header = P(R("Report") + "<w:r><w:tab/></w:r><w:r><w:tab/></w:r>" + R("Page ") +
                       "<w:fldSimple w:instr=\" PAGE \">" + R("7") + "</w:fldSimple>");
        // A field with no separate and no result, as SharpWriter's own export writes it.
        var footer = P(R("of ") + "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText> NUMPAGES </w:instrText></w:r>" +
                       "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>", "<w:jc w:val=\"center\"/>");
        var d = Read(P(R("body")), header: header, footer: footer, section: "<w:titlePg/>");

        Assert.Equal(("Report", "", "Page {page}"), (d.Header.Left, d.Header.Center, d.Header.Right));
        Assert.Equal(("", "of {pages}", ""), (d.Footer.Left, d.Footer.Center, d.Footer.Right));
        Assert.False(d.Header.ShowOnFirstPage);
        Assert.Equal("body", Texts(d));
    }

    // ---- what is not a Word document ------------------------------------------

    [Fact]
    public void OnlyAWordPackageLooksLikeOne()
    {
        Assert.True(DocxImporter.LooksLikeDocx(Docx(P(R("x")))));
        Assert.False(DocxImporter.LooksLikeDocx(Encoding.ASCII.GetBytes("Hello")));

        using var other = new MemoryStream();
        using (var zip = new ZipArchive(other, ZipArchiveMode.Create, leaveOpen: true))
            using (var writer = new StreamWriter(zip.CreateEntry("notes.txt").Open())) writer.Write("hi");
        Assert.False(DocxImporter.LooksLikeDocx(other.ToArray()));
    }

    [Fact]
    public void SomethingElseIsRefused() =>
        Assert.Throws<FormatException>(() => DocxImporter.Read(Encoding.ASCII.GetBytes("Hello")));
}

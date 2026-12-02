using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 53: watermarks and page borders as Word's. The sizes here are Word's own, from its Built-In Building Blocks (FEATURES.md, Phase 53).</summary>
public class PageBackgroundTests
{
    [Theory]
    // Word's watermark gallery on a letter page with inch margins (a 468-point text area): corner to corner, then straight across.
    [InlineData("ASAP", true, 377.05, 282.8)]
    [InlineData("CONFIDENTIAL", true, 527.85, 131.95)]
    [InlineData("DO NOT COPY", true, 494.9, 164.95)]
    [InlineData("DRAFT", true, 412.4, 247.45)]
    [InlineData("SAMPLE", true, 461.85, 197.95)]
    [InlineData("URGENT", true, 439.9, 219.95)]
    [InlineData("ASAP", false, 468, 351)]
    [InlineData("CONFIDENTIAL", false, 468, 117)]
    [InlineData("DO NOT COPY", false, 467.95, 155.95)]
    [InlineData("DRAFT", false, 468, 280.8)]
    [InlineData("SAMPLE", false, 467.95, 200.55)]
    [InlineData("URGENT", false, 468, 234)]
    public void Auto_words_are_the_size_Word_gives_them(string words, bool diagonal, double width, double height)
    {
        var (w, h) = new Watermark { Text = words, Diagonal = diagonal }.BoxSize(468, 648);
        Assert.InRange(w, width - 0.5, width + 0.5);
        Assert.InRange(h, height - 0.5, height + 0.5);
    }

    [Fact]
    public void A_sized_watermark_is_that_tall_and_a_picture_scales_from_its_own_size()
    {
        Assert.Equal((72 / 0.6, 72), new Watermark { Text = "DRAFT", Size = 72 }.BoxSize(468, 648));
        var picture = new ImageContent { PixelWidth = 96, PixelHeight = 48 };   // 72 x 36 points at 96 dpi
        Assert.Equal((144, 72), new Watermark { Kind = WatermarkKind.Picture, Picture = picture, Scale = 200 }.BoxSize(468, 648));
        Assert.Equal((468, 234), new Watermark { Kind = WatermarkKind.Picture, Picture = picture }.BoxSize(468, 648));   // Auto: across the text area
    }

    [Fact]
    public void A_page_border_stands_from_the_page_edge_or_round_the_text_header_and_footer_as_Word_s()
    {
        var letter = PageSetup.Default;   // 612 x 792, inch margins
        Assert.Equal((24.0, 24.0, 564.0, 744.0), new PageBorder().Bounds(letter));
        // From the text: 4 points outside the sides and the rule's width; round the header and footer, 36 points in.
        var (x, y, w, h) = new PageBorder { FromText = true, Top = 10, Bottom = 4, Left = 4, Right = 4, Width = 1.5 }.Bounds(letter);
        Assert.Equal(72 - 4 - 1.5, x);
        Assert.Equal(36 - 10 - 1.5, y);
        Assert.Equal(468 + 8 + 3, w);
        Assert.Equal(792 - 36 + 4 + 1.5 - y, h);
        Assert.True(new PageBorder { Pages = PageBorderPages.FirstOnly }.OnPage(true));
        Assert.False(new PageBorder { Pages = PageBorderPages.FirstOnly }.OnPage(false));
        Assert.False(new PageBorder { Pages = PageBorderPages.AllButFirst }.OnPage(true));
    }

    [Fact]
    public void Word_s_own_watermark_and_page_border_are_read_from_its_xml()
    {
        // As Word wrote them (its header paragraph and w:pgBorders, from Word itself).
        const string header =
            """<w:p><w:pPr><w:pStyle w:val="Header"/></w:pPr><w:r><w:rPr><w:noProof/></w:rPr><w:pict xmlns:v="urn:schemas-microsoft-com:vml" xmlns:o="urn:schemas-microsoft-com:office:office" xmlns:w10="urn:schemas-microsoft-com:office:word">""" +
            """<v:shape id="PowerPlusWaterMarkObject357476642" o:spid="_x0000_s2049" type="#_x0000_t136" style="position:absolute;margin-left:0;margin-top:0;width:412.4pt;height:247.45pt;rotation:315;z-index:-251657216;mso-position-horizontal:center;mso-position-horizontal-relative:margin;mso-position-vertical:center;mso-position-vertical-relative:margin" o:allowincell="f" fillcolor="silver" stroked="f">""" +
            """<v:fill opacity=".5"/><v:textpath style="font-family:&quot;Calibri&quot;;font-size:1pt" string="DRAFT"/><w10:wrap anchorx="margin" anchory="margin"/></v:shape></w:pict></w:r></w:p>""";
        const string borders =
            """<w:pgSz w:w="12240" w:h="15840"/><w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440" w:header="720" w:footer="720" w:gutter="0"/>""" +
            """<w:pgBorders w:offsetFrom="page" w:display="notFirstPage"><w:top w:val="double" w:sz="12" w:space="24" w:color="FF0000"/><w:left w:val="double" w:sz="12" w:space="24" w:color="FF0000"/><w:bottom w:val="double" w:sz="12" w:space="24" w:color="FF0000"/><w:right w:val="double" w:sz="12" w:space="24" w:color="FF0000"/></w:pgBorders>""";
        var d = DocxImporter.Read(DocxImporterTests.Docx("<w:p><w:r><w:t>Body</w:t></w:r></w:p>", header: header, section: borders));
        var watermark = d.FinalSection.Watermark!;
        Assert.Equal(("DRAFT", "Calibri", 0.0, "#C0C0C0", true, true), (watermark.Text, watermark.Font, watermark.Size, watermark.Colour, watermark.SemiTransparent, watermark.Diagonal));
        Assert.True(d.FinalSection.Header.IsEmpty);   // the watermark's paragraph is not header text
        var border = d.FinalSection.PageBorder!;
        Assert.Equal((BoxEdges.All, BorderStyle.Double, 1.5, "#FF0000", false, 24.0, PageBorderPages.AllButFirst),
                     (border.Edges, border.Style, border.Width, border.Colour, border.FromText, border.Top, border.Pages));
    }

    [Fact]
    public void Word_s_rtf_page_border_is_read()
    {
        // As Word wrote it: from the page's edge (32), the first page only (1); 1.5-point double red rules, the top 10 points in.
        var d = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Calibri;}}{\colortbl;\red255\green0\blue0;}\sectd\pgbrdropt33\pgbrdrt\brdrdb\brdrw30\brsp200\brdrcf1 \pgbrdrl\brdrdb\brdrw30\brsp480\brdrcf1 " +
                                 @"\pgbrdrb\brdrdb\brdrw30\brsp480\brdrcf1 \pgbrdrr\brdrdb\brdrw30\brsp480\brdrcf1 \pard Body\par}");
        var border = d.FinalSection.PageBorder!;
        Assert.Equal((BoxEdges.All, BorderStyle.Double, 1.5, "#FF0000", false, 10.0, 24.0, PageBorderPages.FirstOnly),
                     (border.Edges, border.Style, border.Width, border.Colour, border.FromText, border.Top, border.Left, border.Pages));
        Assert.Equal("Body", d.GetText());
    }

    [Fact]
    public void Watermark_and_page_border_are_kept_in_swdoc()
    {
        var document = TextDocument.FromText("Body");
        document.FinalSection = document.FinalSection with
        {
            Watermark = new Watermark { Text = "SAMPLE", Diagonal = false, Colour = "#FF0000" },
            PageBorder = new PageBorder { Edges = BoxEdges.TopBottom, Style = BorderStyle.Dashed, Pages = PageBorderPages.FirstOnly },
        };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal(document.FinalSection.Watermark, back.FinalSection.Watermark);
        Assert.Equal(document.FinalSection.PageBorder, back.FinalSection.PageBorder);
    }
}

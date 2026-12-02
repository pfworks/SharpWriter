using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 44: captions that number themselves, and tables of figures.</summary>
public class CaptionsTests
{
    private static readonly ParagraphStyle CaptionStyle = StyleSheet.CreateDefault().Get(Captions.CaptionStyle);

    private static TextDocument Sample() => new(new[]
    {
        new Paragraph("Intro."),
        Captions.Make("Figure", PageNumberFormat.Decimal, "The garden", CaptionStyle),
        Captions.Make("Table", PageNumberFormat.UpperRoman, "Yields", CaptionStyle),
        new Paragraph("Between."),
        Captions.Make("Figure", PageNumberFormat.Decimal, "The shed", CaptionStyle),
        Captions.Make("Table", PageNumberFormat.UpperRoman, "", CaptionStyle),
        Captions.Make("Figure", PageNumberFormat.Decimal, "The pond", CaptionStyle),
    }) { Styles = StyleSheet.CreateDefault() };

    [Fact]
    public void Each_label_counts_itself_in_its_own_style()
    {
        var d = Sample();
        var numbers = Captions.Numbers(d.Paragraphs);
        Assert.Equal(new[] { "Figure 1: The garden", "Figure 2: The shed", "Figure 3: The pond" },
                     Captions.Of(d.Paragraphs, "Figure").Select(c => c.Text));
        Assert.Equal(new[] { "Table I: Yields", "Table II" }, Captions.Of(d.Paragraphs, "table").Select(c => c.Text));
        Assert.Equal("Figure 3: The pond", Captions.Display(d.Paragraphs[6], numbers));
        Assert.Equal(Captions.CaptionStyle, d.Paragraphs[1].Format.StyleName);
        Assert.True(StyleSheet.IsBuiltIn(Captions.CaptionStyle));
    }

    [Fact]
    public void Taking_one_away_renumbers_the_rest()
    {
        var d = Sample();
        var paragraphs = d.Paragraphs.Where((_, i) => i != 1).ToList();
        Assert.Equal(new[] { "Figure 1: The shed", "Figure 2: The pond" }, Captions.Of(paragraphs, "Figure").Select(c => c.Text));
        Assert.NotEqual(Captions.Signature(d.Paragraphs), Captions.Signature(paragraphs));
    }

    [Theory]
    [InlineData(" SEQ Figure \\* ARABIC ", "Figure", PageNumberFormat.Decimal)]
    [InlineData("SEQ Table \\* ROMAN", "Table", PageNumberFormat.UpperRoman)]
    [InlineData("SEQ Map \\* alphabetic \\s 1", "Map", PageNumberFormat.LowerLetter)]
    public void Word_s_SEQ_fields_both_ways(string instruction, string label, PageNumberFormat format)
    {
        var seq = Captions.FromField(instruction)!;
        Assert.Equal((label, format), (seq.Label, seq.Format));
        Assert.Equal(seq, Captions.FromField(seq.FieldInstruction));
        Assert.Null(Captions.FromField(" REF _Toc1 \\h "));
        Assert.Null(Captions.FromField("SEQ \\c"));
    }

    [Fact]
    public void A_label_of_several_words_is_one_word_to_Word()
    {
        Assert.Equal("SEQ PlateMap \\* ARABIC", new SequenceContent("Plate Map").FieldInstruction);
        Assert.Equal("Figure", TocContent.CaptionOfField(" TOC \\h \\z \\c \"Figure\" "));
        Assert.Null(TocContent.CaptionOfField(" TOC \\o \"1-3\" "));
    }

    [Fact]
    public void Labels_in_use_follow_Word_s_own()
    {
        var d = new TextDocument(new[] { Captions.Make("Map", PageNumberFormat.Decimal, "x", CaptionStyle) });
        Assert.Equal(new[] { "Figure", "Table", "Equation", "Map" }, Captions.LabelsIn(d.Paragraphs));
    }

    [Fact]
    public void Swdoc_keeps_them_and_a_table_of_figures()
    {
        var d = Sample();
        var paragraphs = d.Paragraphs.Append(new Paragraph(new[] { Run.ForToc(new TocContent { Title = "Figures", Caption = "Figure" }) })).ToList();
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(new TextDocument(paragraphs) { Styles = d.Styles }));
        Assert.Equal(new SequenceContent("Table", PageNumberFormat.UpperRoman), back.Paragraphs[2].Runs[1].Sequence);
        Assert.Equal("Figure", back.Paragraphs[^1].Runs[0].Toc!.Caption);
        Assert.Equal(3, DocumentOutline.ContentsOf(back, back.Paragraphs[^1].Runs[0].Toc!).Count);
    }

    [Fact]
    public void Plain_text_markdown_html_and_latex_write_the_numbers()
    {
        var d = Sample();
        var text = CrossReferences.PlainText(d, null);
        Assert.Contains("Figure 2: The shed", text);
        Assert.Contains("Table II", text);
        Assert.DoesNotContain(Run.ObjectReplacementText, text);
        Assert.Contains("Figure 3: The pond", MarkdownWriter.Write(d, "img").Text);
        Assert.Contains(">II<", HtmlWriter.Body(d));   // the number in its own span, as each run is
        // Its lettering (the Caption style's italic) wraps the words in LaTeX's commands; the words and number are there between them.
        var tex = LatexWriter.ToLatex(d, "", _ => "");
        var line = tex.Split('\n').Single(l => l.Contains("The pond"));
        Assert.Matches(@"Figure \}?\{?.*3.*: The pond", line);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(line, @"\\fontsize\{12pt\}").Count);   // label, number and words in one lettering
    }

    [Fact]
    public void A_table_of_figures_in_markdown_and_latex_lists_the_captions()
    {
        var d = Sample();
        var paragraphs = d.Paragraphs.Prepend(new Paragraph(new[] { Run.ForToc(new TocContent { Title = "Figures", Caption = "Figure" }) })).ToList();
        var withList = new TextDocument(paragraphs) { Styles = d.Styles };
        var md = MarkdownWriter.Write(withList, "img").Text;
        Assert.Contains("**Figures**", md);
        Assert.Contains("- Figure 2: The shed", md);
        var tex = LatexWriter.ToLatex(withList, "", _ => "");
        Assert.Contains(@"\noindent Figure 1: The garden\par", tex);
        Assert.DoesNotContain(@"\tableofcontents", tex);
    }

    [Fact]
    public void Rtf_reads_a_SEQ_field_as_a_number_that_counts_itself()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\pard Figure {\field{\*\fldinst { SEQ Figure \\* ARABIC }}{\fldrslt {7}}}: Old\par" +
                                 @"\pard Figure {\field{\*\fldinst { SEQ Figure \\* ARABIC }}{\fldrslt {9}}}: Older\par}");
        Assert.Equal(new[] { "Figure 1: Old", "Figure 2: Older" }, Captions.Of(d.Paragraphs, "Figure").Select(c => c.Text));
    }

    [Fact]
    public void Docx_reads_simple_and_complex_SEQ_fields_and_a_figures_TOC()
    {
        var body =
            """<w:p><w:r><w:t xml:space="preserve">Figure </w:t></w:r><w:fldSimple w:instr=" SEQ Figure \* ARABIC "><w:r><w:t>5</w:t></w:r></w:fldSimple><w:r><w:t>: A</w:t></w:r></w:p>""" +
            """<w:p><w:r><w:t xml:space="preserve">Figure </w:t></w:r><w:r><w:fldChar w:fldCharType="begin"/></w:r><w:r><w:instrText> SEQ Figure \* ARABIC </w:instrText></w:r><w:r><w:fldChar w:fldCharType="separate"/></w:r><w:r><w:t>6</w:t></w:r><w:r><w:fldChar w:fldCharType="end"/></w:r><w:r><w:t>: B</w:t></w:r></w:p>""";
        var d = DocxImporter.Read(DocxImporterTests.Docx(body, ""));
        Assert.Equal(new[] { "Figure 1: A", "Figure 2: B" }, Captions.Of(d.Paragraphs, "Figure").Select(c => c.Text));
    }
}

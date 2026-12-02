using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 55: hyphenation by TeX's patterns, and Word's settings for it (FEATURES.md, Phase 55).</summary>
public class HyphenationTests
{
    [Theory]
    // TeX's own breaks: the TeXbook's examples, and the patterns' known slip (de-mo-c-rat, their notes say).
    [InlineData("hyphenation", "hy-phen-ation")]
    [InlineData("supercalifragilisticexpialidocious", "su-per-cal-ifrag-ilis-tic-ex-pi-ali-do-cious")]
    [InlineData("algorithm", "al-go-rithm")]
    [InlineData("computer", "com-puter")]
    [InlineData("information", "in-for-ma-tion")]
    [InlineData("representatives", "rep-re-sen-ta-tives")]
    [InlineData("unquestionably", "un-ques-tion-ably")]
    [InlineData("democrat", "de-mo-c-rat")]
    [InlineData("Extraordinary", "Ex-tra-or-di-nary")]
    // The exceptions: as the patterns' list has them.
    [InlineData("table", "ta-ble")]
    [InlineData("associate", "as-so-ciate")]
    [InlineData("present", "present")]
    [InlineData("project", "project")]
    // Too short to break (two letters before, three after), or not a word of letters.
    [InlineData("dog", "dog")]
    [InlineData("TeX", "TeX")]
    [InlineData("route66", "route66")]
    public void Words_break_where_TeX_breaks_them(string word, string shown) =>
        Assert.Equal(shown, Hyphenator.English.Show(word));

    [Fact]
    public void Word_s_hyphenation_settings_are_read_from_docx()
    {
        var bytes = DocxImporterTests.Docx("<w:p><w:pPr><w:suppressAutoHyphens/></w:pPr><w:r><w:t>One</w:t></w:r></w:p>");
        // Word's own settings part, as Word writes it: automatic, a limit of 2, a 0.3 inch zone, no capitals.
        using (var stream = new MemoryStream())
        {
            stream.Write(bytes);
            using (var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(stream, true))
            {
                var part = package.MainDocumentPart!.AddNewPart<DocumentFormat.OpenXml.Packaging.DocumentSettingsPart>();
                using var writer = new StreamWriter(part.GetStream(FileMode.Create));
                writer.Write("""<w:settings xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:autoHyphenation/><w:consecutiveHyphenLimit w:val="2"/><w:hyphenationZone w:val="432"/><w:doNotHyphenateCaps/></w:settings>""");
            }
            bytes = stream.ToArray();
        }
        var d = DocxImporter.Read(bytes);
        Assert.Equal(new HyphenationSettings { Automatic = true, ConsecutiveLimit = 2, Zone = 21.6, Caps = false }, d.Hyphenation);
        Assert.True(d.Paragraphs[0].Format.NoHyphenation);
        Assert.Equal(HyphenationSettings.Default, DocxImporter.Read(DocxImporterTests.Docx("<w:p/>")).Hyphenation);
    }

    [Fact]
    public void Optional_and_non_breaking_hyphens_are_read_from_docx_rtf_and_latex()
    {
        var docx = DocxImporter.Read(DocxImporterTests.Docx("""<w:p><w:r><w:t>extra</w:t><w:softHyphen/><w:t>ordinary, well</w:t><w:noBreakHyphen/><w:t>known</w:t></w:r></w:p>"""));
        Assert.Equal("extra­ordinary, well‑known", docx.Paragraphs[0].Text);
        var rtf = RtfImporter.Read(@"{\rtf1\ansi\hyphauto1\hyphcaps0\hyphhotz425\hyphconsec3\pard\hyphpar0 extra\-ordinary, well\_known\par}");
        Assert.Equal("extra­ordinary, well‑known", rtf.Paragraphs[0].Text);
        Assert.Equal(new HyphenationSettings { Automatic = true, Caps = false, Zone = 21.25, ConsecutiveLimit = 3 }, rtf.Hyphenation);
        Assert.True(rtf.Paragraphs[0].Format.NoHyphenation);
        Assert.Equal("extra­ordinary", LatexImporter.Read(@"\documentclass{article}\begin{document}extra\-ordinary\end{document}").Paragraphs[0].Text);
    }

    [Fact]
    public void Kept_in_swdoc()
    {
        var document = new TextDocument(new[] { new Paragraph(new[] { new Run("extra­ordinary") }, ParagraphFormat.Default with { NoHyphenation = true }) })
        {
            Hyphenation = new HyphenationSettings { Automatic = true, Caps = false, Zone = 36, ConsecutiveLimit = 2 },
        };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal(document.Hyphenation, back.Hyphenation);
        Assert.True(back.Paragraphs[0].Format.NoHyphenation);
        Assert.Equal("extra­ordinary", back.Paragraphs[0].Text);
        Assert.Equal(HyphenationSettings.Default, DocumentFile.Deserialize(DocumentFile.Serialize(TextDocument.FromText("x"))).Hyphenation);
    }
}

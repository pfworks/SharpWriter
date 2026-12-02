using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// Widow/orphan control (Phase 36): on unless turned off, as in Word, and read
/// and kept as Word and RTF say it. (How the pages break is the layout
/// harness's to check.)
/// </summary>
public class WidowTests
{
    [Fact]
    public void It_is_on_for_a_new_paragraph_and_every_built_in_style()
    {
        Assert.True(ParagraphFormat.Default.WidowControl);
        Assert.All(StyleSheet.CreateDefault().Styles, s => Assert.True(s.Paragraph.WidowControl, s.Name));
    }

    [Fact]
    public void A_swdoc_from_before_it_reads_as_on_and_off_is_kept()
    {
        var document = new TextDocument(new[]
        {
            new Paragraph("Off", null, ParagraphFormat.Default with { WidowControl = false, SpaceAfter = 3 }),
            new Paragraph("On", null, ParagraphFormat.Default with { SpaceAfter = 3 }),
        });
        var json = DocumentFile.Serialize(document);
        var back = DocumentFile.Deserialize(json);
        Assert.Equal(new[] { false, true }, back.Paragraphs.Select(p => p.Format.WidowControl));

        // A file written before Phase 36 has no such property at all.
        var older = DocumentFile.Deserialize(json.Replace("\"WidowControl\": true,", "").Replace("\"WidowControl\": false,", ""));
        Assert.All(older.Paragraphs, p => Assert.True(p.Format.WidowControl));
    }

    [Fact]
    public void Restyling_carries_it_unless_the_paragraph_set_its_own()
    {
        var old = ParagraphFormat.Default;
        var next = ParagraphFormat.Default with { WidowControl = false };
        Assert.False(StyleSheet.RestampParagraph(old, old, next).WidowControl);   // as the style was: follows it
        Assert.False(StyleSheet.RestampParagraph(old with { WidowControl = false }, old, old).WidowControl);   // its own: kept
    }

    [Fact]
    public void DOCX_reads_it_as_Word_does_on_unless_said_off_by_the_paragraph_or_its_style()
    {
        const string styles = """<w:style w:type="paragraph" w:styleId="Loose"><w:name w:val="Loose"/><w:pPr><w:widowControl w:val="0"/></w:pPr></w:style>""";
        var body =
            """<w:p><w:r><w:t>Unsaid</w:t></w:r></w:p>""" +
            """<w:p><w:pPr><w:widowControl w:val="0"/></w:pPr><w:r><w:t>Off</w:t></w:r></w:p>""" +
            """<w:p><w:pPr><w:pStyle w:val="Loose"/></w:pPr><w:r><w:t>Off by its style</w:t></w:r></w:p>""" +
            """<w:p><w:pPr><w:pStyle w:val="Loose"/><w:widowControl/></w:pPr><w:r><w:t>On over its style</w:t></w:r></w:p>""";
        var p = DocxImporter.Read(DocxImporterTests.Docx(body, styles)).Paragraphs;
        Assert.Equal(new[] { true, false, false, true }, p.Take(4).Select(x => x.Format.WidowControl));
    }

    [Fact]
    public void RTF_reads_it_as_the_paragraph_says_else_the_document_else_off()
    {
        var plain = RtfImporter.Read(@"{\rtf1\ansi\pard\widctlpar On.\par\pard\nowidctlpar Off.\par\pard Unsaid.\par}").Paragraphs;
        Assert.Equal(new[] { true, false, false }, plain.Take(3).Select(x => x.Format.WidowControl));

        var whole = RtfImporter.Read(@"{\rtf1\ansi\widowctrl\pard Unsaid.\par\pard\nowidctlpar Off.\par}").Paragraphs;
        Assert.Equal(new[] { true, false }, whole.Take(2).Select(x => x.Format.WidowControl));
    }

    [Fact]
    public void HTML_says_so_only_when_it_is_off()
    {
        var html = HtmlWriter.Body(new TextDocument(new[]
        {
            new Paragraph("On"),
            new Paragraph("Off", null, ParagraphFormat.Default with { WidowControl = false }),
        }));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "widows:1;orphans:1"));
    }
}

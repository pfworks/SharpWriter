using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Keep with next and keep lines together (Phase 33): the styles, the files, and .swdoc.</summary>
public class KeepTests
{
    [Fact]
    public void The_heading_styles_keep_with_next_and_keep_their_lines_together_as_Words_do()
    {
        var styles = StyleSheet.CreateDefault();
        foreach (var name in new[] { "Heading 1", "Heading 2", "Heading 3" })
            Assert.True(styles.Get(name).Paragraph is { KeepWithNext: true, KeepTogether: true }, name);
        Assert.False(styles.Get(StyleSheet.NormalStyle).Paragraph.KeepWithNext);
        Assert.False(styles.Get("Quote").Paragraph.KeepTogether);
    }

    [Theory]
    [InlineData("dnd5e-srd5.2")]
    [InlineData("dcc-rpg")]
    public void An_adventures_headings_and_area_keys_keep_with_next(string system)
    {
        var styles = AdventureSystem.Find(system)!.Styles(StyleSheet.CreateDefault());
        foreach (var name in new[] { "Heading 1", "Heading 2", "Heading 3", AdventureStyles.Area })
            Assert.True(styles.Get(name).Paragraph.KeepWithNext, name);
    }

    [Fact]
    public void Restyling_carries_the_settings_unless_the_paragraph_set_its_own()
    {
        var old = ParagraphFormat.Default with { KeepWithNext = true };
        var next = ParagraphFormat.Default;
        Assert.False(StyleSheet.RestampParagraph(old, old, next).KeepWithNext);            // as the style was: follows it
        Assert.True(StyleSheet.RestampParagraph(old with { KeepTogether = true }, old, next).KeepTogether);   // its own: kept
    }

    [Fact]
    public void Swdoc_keeps_them()
    {
        var document = new TextDocument(new[] { new Paragraph("Kept", null, ParagraphFormat.Default with { KeepWithNext = true, KeepTogether = true }) });
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.True(back.Paragraphs[0].Format is { KeepWithNext: true, KeepTogether: true });
    }

    [Fact]
    public void DOCX_keepNext_and_keepLines_are_read_from_the_paragraph_and_its_style()
    {
        const string styles = """<w:style w:type="paragraph" w:styleId="Heading1"><w:name w:val="heading 1"/><w:pPr><w:keepNext/><w:keepLines/></w:pPr></w:style>""";
        var body =
            """<w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>From the style</w:t></w:r></w:p>""" +
            """<w:p><w:pPr><w:pStyle w:val="Heading1"/><w:keepNext w:val="false"/></w:pPr><w:r><w:t>Turned off</w:t></w:r></w:p>""" +
            """<w:p><w:pPr><w:keepLines/></w:pPr><w:r><w:t>Its own</w:t></w:r></w:p>""" +
            """<w:p><w:r><w:t>Neither</w:t></w:r></w:p>""";
        var p = DocxImporter.Read(DocxImporterTests.Docx(body, styles)).Paragraphs;
        Assert.True(p[0].Format is { KeepWithNext: true, KeepTogether: true });
        Assert.True(p[1].Format is { KeepWithNext: false, KeepTogether: true });
        Assert.True(p[2].Format is { KeepWithNext: false, KeepTogether: true });
        Assert.True(p[3].Format is { KeepWithNext: false, KeepTogether: false });
    }

    [Fact]
    public void RTF_keepn_and_keep_are_read_and_reset_by_pard()
    {
        var p = RtfImporter.Read(@"{\rtf1\ansi\pard\keepn\keep Both\par\pard\keepn0\keep Lines only\par\pard Neither\par}").Paragraphs;
        Assert.True(p[0].Format is { KeepWithNext: true, KeepTogether: true });
        Assert.True(p[1].Format is { KeepWithNext: false, KeepTogether: true });
        Assert.True(p[2].Format is { KeepWithNext: false, KeepTogether: false });
    }

    [Fact]
    public void HTML_asks_browsers_not_to_break_there()
    {
        var html = HtmlWriter.Body(new TextDocument(new[] { new Paragraph("Kept", null, ParagraphFormat.Default with { KeepWithNext = true, KeepTogether = true }) }));
        Assert.Contains("break-after:avoid", html);
        Assert.Contains("break-inside:avoid", html);
    }
}

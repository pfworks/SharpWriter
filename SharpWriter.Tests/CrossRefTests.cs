using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Cross-references (Phase 30): what one shows, and one through .swdoc, DOCX, RTF, Markdown, LaTeX and plain text.</summary>
public class CrossRefTests
{
    static readonly CharacterFormat Plain = CharacterFormat.Default;

    /// <summary>"See ⟨ref⟩." then the headings "Introduction" and "Part 1: The Road", then "Back ⟨ref⟩."</summary>
    static TextDocument Sample(CrossRefKind kind = CrossRefKind.Text, string heading = "Part 1: The Road")
    {
        var styles = StyleSheet.CreateDefault();
        Paragraph Heading(string text) => new(new[] { new Run(text, styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1")));
        return new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("See ", Plain), Run.ForCrossRef(new CrossRefContent(heading, kind), Plain), new Run(".", Plain) }, ParagraphFormat.Default),
            Heading("Introduction"),
            Heading("Part 1: The Road"),
            new Paragraph(new[] { new Run("Back ", Plain), Run.ForCrossRef(new CrossRefContent(heading, CrossRefKind.AboveBelow), Plain), new Run(".", Plain) }, ParagraphFormat.Default),
        }) { Styles = styles };
    }

    /// <summary>Each paragraph's text with each reference as ⟨kind:heading⟩.</summary>
    static string Shown(TextDocument d) => string.Join(" ¶ ", d.Paragraphs.Select(p => string.Concat(p.Runs.Select(r =>
        r.CrossRef is { } c ? $"⟨{c.Kind}:{c.Heading}⟩" : r.Text))));

    static string Temp(string extension) => Path.Combine(Path.GetTempPath(), $"sw-crossref-{Guid.NewGuid():N}{extension}");

    [Fact]
    public void A_reference_shows_the_headings_words_its_page_or_which_way_it_is()
    {
        var d = Sample();
        var pages = new Dictionary<int, string> { [2] = "7" };
        string? PageOf(int heading) => pages.TryGetValue(heading, out var p) ? p : null;
        Assert.Equal("Part 1: The Road", CrossReferences.Shown(d, 0, new CrossRefContent("Part 1: The Road"), PageOf));
        Assert.Equal("7", CrossReferences.Shown(d, 0, new CrossRefContent("part 1: the road", CrossRefKind.Page), PageOf));
        Assert.Equal("?", CrossReferences.Shown(d, 0, new CrossRefContent("Introduction", CrossRefKind.Page), PageOf));
        Assert.Equal("below", CrossReferences.Shown(d, 0, new CrossRefContent("Introduction", CrossRefKind.AboveBelow), null));
        Assert.Equal("above", CrossReferences.Shown(d, 3, new CrossRefContent("Introduction", CrossRefKind.AboveBelow), null));
        Assert.Equal(CrossReferences.Missing, CrossReferences.Shown(d, 0, new CrossRefContent("Nowhere"), null));
        Assert.Equal("Figure 2", CrossReferences.Shown(d, 0, new CrossRefContent("bm:_Ref9", LastShown: "Figure 2"), null));
    }

    [Fact]
    public void A_reference_is_one_character_that_follows_its_heading()
    {
        var d = Sample();
        Assert.Equal("See ￼.", d.Paragraphs[0].Text);
        Assert.Equal(2, CrossReferences.All(d).Count());
        Assert.Equal("#Part 1: The Road", Hyperlinks.DestinationOfCharacter(d, 4));
        Assert.Null(Hyperlinks.LinkOfCharacter(d, 4));   // not a link: Ctrl+K leaves it be
    }

    [Theory]
    [InlineData(" REF _Ref1 \\h ", "_Ref1", CrossRefKind.Text)]
    [InlineData("PAGEREF _Toc12 \\h", "_Toc12", CrossRefKind.Page)]
    [InlineData(" REF _Ref1 \\p \\h ", "_Ref1", CrossRefKind.AboveBelow)]
    [InlineData("ref MyMark", "MyMark", CrossRefKind.Text)]
    // A heading's number (Phase 46): \r in context, \n and \w as well, all its number here.
    [InlineData(" REF _Ref1 \\r \\h ", "_Ref1", CrossRefKind.Number)]
    [InlineData(" REF _Ref1 \\w \\h ", "_Ref1", CrossRefKind.Number)]
    [InlineData(" REF _Ref1 \\n ", "_Ref1", CrossRefKind.Number)]
    public void REF_and_PAGEREF_fields_are_read(string instruction, string bookmark, CrossRefKind kind) =>
        Assert.Equal((bookmark, kind), CrossReferences.FromField(instruction));

    [Theory]
    [InlineData(" REF _Ref1 \\f \\h ")]   // a footnote's mark: not a heading's
    [InlineData("HYPERLINK \\l \"_Ref1\"")]
    [InlineData("REF")]
    [InlineData("MERGEFIELD Name")]
    public void Other_fields_are_not_references(string instruction) => Assert.Null(CrossReferences.FromField(instruction));

    [Fact]
    public void Swdoc_keeps_references()
    {
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(Sample(CrossRefKind.Page)));
        Assert.Equal(Shown(Sample(CrossRefKind.Page)), Shown(back));
    }

    [Fact]
    public void A_renamed_heading_read_from_a_file_is_found_by_its_bookmark()
    {
        var d = Sample(heading: "bm:_Ref3");
        Hyperlinks.ResolvePlaces(d, new Dictionary<string, string> { ["_Ref3"] = "Part 1: The Road" });
        Assert.Equal("See ⟨Text:Part 1: The Road⟩. ¶ Introduction ¶ Part 1: The Road ¶ Back ⟨AboveBelow:Part 1: The Road⟩.", Shown(d));
        Assert.Null(d.Paragraphs[0].Runs[1].CrossRef!.LastShown);
    }

    const string HeadingStyle = """<w:style w:type="paragraph" w:styleId="Heading1"><w:name w:val="heading 1"/></w:style>""";

    [Fact]
    public void DOCX_REF_and_PAGEREF_fields_are_read_simple_or_complex_and_one_to_no_heading_keeps_its_text()
    {
        var body =
            "<w:p><w:r><w:t xml:space=\"preserve\">See </w:t></w:r>" +
            "<w:fldSimple w:instr=\" REF _Ref1 \\h \"><w:r><w:t>Old words</w:t></w:r></w:fldSimple>" +
            "<w:r><w:t xml:space=\"preserve\">, page </w:t></w:r>" +
            "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> PAGEREF _Ref1 \\h </w:instrText></w:r>" +
            "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>9</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r>" +
            "<w:r><w:t xml:space=\"preserve\">, and </w:t></w:r>" +
            "<w:fldSimple w:instr=\" REF _Fig2 \\h \"><w:r><w:t>Figure 2</w:t></w:r></w:fldSimple><w:r><w:t>.</w:t></w:r></w:p>" +
            "<w:p><w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:bookmarkStart w:id=\"0\" w:name=\"_Ref1\"/><w:r><w:t>Part 1: The Road</w:t></w:r><w:bookmarkEnd w:id=\"0\"/></w:p>" +
            "<w:p><w:r><w:t xml:space=\"preserve\">Back </w:t></w:r><w:fldSimple w:instr=\" REF _Ref1 \\p \\h \"><w:r><w:t>above</w:t></w:r></w:fldSimple></w:p>";
        var d = DocxImporter.Read(DocxImporterTests.Docx(body, HeadingStyle));
        Assert.Equal("See ⟨Text:Part 1: The Road⟩, page ⟨Page:Part 1: The Road⟩, and ⟨Text:bm:_Fig2⟩. ¶ Part 1: The Road ¶ Back ⟨AboveBelow:Part 1: The Road⟩", Shown(d));
        Assert.Equal("Figure 2", CrossReferences.Shown(d, 0, d.Paragraphs[0].Runs.Last(r => r.IsCrossRef).CrossRef!, null));
    }

    [Fact]
    public void RTF_REF_and_PAGEREF_fields_are_read()
    {
        var d = RtfImporter.Read(
            @"{\rtf1\ansi{\stylesheet{\s1 heading 1;}}\pard See {\field{\*\fldinst { REF _Ref1 \\h }}{\fldrslt {\b Old words}}}, page " +
            @"{\field{\*\fldinst { PAGEREF _Ref1 \\h }}{\fldrslt {9}}}.\par" +
            @"\pard\s1\outlinelevel0{\*\bkmkstart _Ref1}Part 1: The Road{\*\bkmkend _Ref1}\par\pard Back {\field{\*\fldinst { REF _Ref1 \\p \\h }}{\fldrslt {above}}}.\par}");
        Assert.Equal("See ⟨Text:Part 1: The Road⟩, page ⟨Page:Part 1: The Road⟩. ¶ Part 1: The Road ¶ Back ⟨AboveBelow:Part 1: The Road⟩.", Shown(d));
        Assert.True(d.Paragraphs[0].Runs.First(r => r.IsCrossRef).Format.Bold);   // in its result's lettering
    }
    [Fact]
    public void Markdown_writes_a_reference_as_a_link_to_its_heading()
    {
        Assert.StartsWith("See [Part 1: The Road](#part-1-the-road).", MarkdownWriter.Write(Sample(), "x").Text);
        Assert.StartsWith("See [Part 1: The Road](#part-1-the-road).", MarkdownWriter.Write(Sample(CrossRefKind.Page), "x").Text);   // no pages in Markdown
        Assert.Contains("Back [above](#part-1-the-road).", MarkdownWriter.Write(Sample(), "x").Text);
    }

    [Fact]
    public void LaTeX_writes_pageref_to_a_label_and_reads_it_back()
    {
        var path = Temp(".tex");
        try
        {
            LatexWriter.Export(Sample(CrossRefKind.Page), path);
            var tex = File.ReadAllText(path);
            Assert.Contains(@"See \pageref{part-1-the-road}.", tex);
            Assert.Matches(@"\\section\*\{Part 1: The Road\}\r?\n\\label\{part-1-the-road\}", tex);
            Assert.Contains(@"Back \hyperlink{part-1-the-road}{above}.", tex);
            Assert.StartsWith("See ⟨Page:Part 1: The Road⟩.", Shown(LatexImporter.Read(tex)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Plain_text_has_what_references_show()
    {
        Assert.Equal("See Part 1: The Road.\nIntroduction\nPart 1: The Road\nBack above.", CrossReferences.PlainText(Sample(), null));
        Assert.StartsWith("See 4.", CrossReferences.PlainText(Sample(CrossRefKind.Page), _ => "4"));
    }
}

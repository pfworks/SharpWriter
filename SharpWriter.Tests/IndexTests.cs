using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 45: index marks (Word's XE) and the index built from them (Word's INDEX).</summary>
public class IndexTests
{
    private static Run Mark(string entry, string? see = null) => Run.ForIndexMark(new IndexMarkContent(entry, see));

    /// <summary>Word's own example, read from the index it built (FEATURES.md, Phase 45).</summary>
    private static TextDocument Sample() => new(new[]
    {
        new Paragraph(new[] { new Run("Apples"), Mark("Apples"), new Run(" grow"), Mark("Apples:Green"), new Run(" on trees.") }),
        new Paragraph(new[] { new Run("Pears"), Mark("Pears", "See Fruit"), Mark("Apples"), new Run(" are like apples.") }),
        new Paragraph(new[] { new Run("Carrots"), Mark("Carrots"), new Run(" grow underground.") }),
        new Paragraph(new[] { new Run("Zucchini"), Mark("zucchini"), new Run(" and 3D"), Mark("3D printing"), new Run(" printing.") }),
    });

    [Fact]
    public void Entries_in_Word_s_order_each_once_subentries_under_their_entry()
    {
        var lines = Indexing.Build(Sample().Paragraphs);
        Assert.Equal(new[] { "3D printing", "Apples", "Green", "Carrots", "Pears", "zucchini" }, lines.Select(l => l.Text));
        Assert.Equal(new[] { 1, 1, 2, 1, 1, 1 }, lines.Select(l => l.Level));
        Assert.Equal(2, lines[1].Marks.Count);           // Apples, marked twice
        Assert.Equal(new[] { "See Fruit" }, lines[4].Sees);
        Assert.Empty(lines[4].Marks);                     // a cross-reference lists no page
    }

    [Fact]
    public void Shown_as_Word_shows_them_a_page_once_a_cross_reference_after_a_full_stop()
    {
        var lines = Indexing.Build(Sample().Paragraphs);
        string? Page(int offset) => offset < 50 ? "1" : "2";   // the third paragraph starts at 48
        Assert.Equal("Apples, 1", lines[1].Display(Page, rightAlign: false));
        Assert.Equal("Pears. See Fruit", lines[4].Display(Page, rightAlign: false));
        Assert.Equal("Carrots, 2", lines[3].Display(Page, rightAlign: false));
        Assert.Equal("Apples\t1", lines[1].Display(Page, rightAlign: true));
        Assert.Equal("Pears\tSee Fruit", lines[4].Display(Page, rightAlign: true));
        Assert.Equal("Apples", lines[1].Display(_ => null, rightAlign: false));   // draft view: no pages
    }

    [Fact]
    public void Letter_headings_a_letter_or_digit_a_group()
    {
        var lines = Indexing.Build(Sample().Paragraphs, letterHeadings: true);
        Assert.Equal(new[] { "3", "A", "C", "P", "Z" }, lines.Where(l => l.Heading).Select(l => l.Text));
        Assert.True(lines[0].Heading);
        Assert.Equal("3D printing", lines[1].Text);
    }

    [Fact]
    public void Levels_split_at_colons_a_colon_in_the_words_kept()
    {
        Assert.Equal(new[] { "Apples", "Green" }, Indexing.SplitLevels("Apples:Green"));
        Assert.Equal(new[] { "Time: 10", "Morning" }, Indexing.SplitLevels(@"Time\: 10:Morning"));
        Assert.Equal(@"Time\: 10:Morning", Indexing.EntryOf("Time: 10", "Morning"));
        Assert.Equal("Apples", Indexing.EntryOf(" Apples ", "  "));
        Assert.Empty(Indexing.Build(new[] { new Paragraph(new[] { Mark(" : ") }) }));   // nothing to list
    }

    [Theory]
    [InlineData(@"XE ""Apples""", "Apples", null)]
    [InlineData(@" XE ""Apples:Green"" ", "Apples:Green", null)]
    [InlineData(@"XE ""Pears"" \t ""See Fruit""", "Pears", "See Fruit")]
    [InlineData(@"XE ""Plums"" \b \i", "Plums", null)]
    public void Word_s_XE_fields_both_ways(string instruction, string entry, string? see)
    {
        var mark = Indexing.FromField(instruction);
        Assert.Equal(new IndexMarkContent(entry, see), mark);
        Assert.Equal(mark, Indexing.FromField(mark!.FieldInstruction));
        Assert.Null(Indexing.FromField("SEQ Figure"));
    }

    [Fact]
    public void Word_s_INDEX_field_both_ways_one_column_unless_it_says()
    {
        Assert.Equal(new IndexContent { Columns = 2 }, IndexContent.FromField(@"INDEX \c ""2"" \z ""1033"""));
        Assert.Equal(new IndexContent { Columns = 1 }, IndexContent.FromField("INDEX"));
        Assert.Equal(new IndexContent { Columns = 2, LetterHeadings = true, RightAlign = true }, IndexContent.FromField("INDEX \\e \"\t\" \\h \"A\" \\c \"2\""));
        foreach (var index in new[] { new IndexContent(), new IndexContent { Columns = 1, LetterHeadings = true }, new IndexContent { Columns = 3, RightAlign = true } })
            Assert.Equal(index, IndexContent.FromField(index.FieldInstruction));
        Assert.Null(IndexContent.FromField("INDEXES"));
        Assert.Null(IndexContent.FromField(@"TOC \o ""1-3"""));
    }

    [Fact]
    public void A_mark_is_hidden_text_one_character_and_swdoc_keeps_marks_and_index()
    {
        var run = Mark("Apples");
        Assert.True(run.Format.Hidden);
        Assert.Equal(1, run.Length);
        Assert.True(run.IsObject);
        var paragraphs = Sample().Paragraphs.Append(new Paragraph(new[] { Run.ForIndex(new IndexContent { Columns = 3, LetterHeadings = true }) })).ToList();
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(new TextDocument(paragraphs)));
        Assert.Equal(new IndexMarkContent("Pears", "See Fruit"), back.Paragraphs[1].Runs[1].IndexMark);
        Assert.Equal(new IndexContent { Columns = 3, LetterHeadings = true }, back.Paragraphs[^1].Runs[0].Index);
        Assert.Equal(6, Indexing.Build(back.Paragraphs).Count);
    }

    [Fact]
    public void Marks_never_show_in_plain_text_markdown_or_html()
    {
        var d = Sample();
        Assert.Contains("Apples grow on trees.", CrossReferences.PlainText(d, null).Replace(Run.ObjectReplacementText, ""));
        var md = MarkdownWriter.Write(d, "img").Text;
        Assert.Contains("Apples grow on trees.", md);
        Assert.DoesNotContain("XE", md);
        Assert.DoesNotContain("Apples:Green", HtmlWriter.Body(d));
    }

    [Fact]
    public void An_index_in_markdown_is_a_nested_list_and_in_latex_each_mark_s_page()
    {
        var d = new TextDocument(Sample().Paragraphs.Append(new Paragraph(new[] { Run.ForIndex(new IndexContent()) })).ToList());
        var md = MarkdownWriter.Write(d, "img").Text;
        Assert.Contains("- Apples\n    - Green", md);
        Assert.Contains("- Pears. See Fruit", md);

        var tex = LatexWriter.ToLatex(d, "", _ => "");
        Assert.Contains(@"\label{swidx1}", tex);
        Assert.Contains(@"\usepackage{refcount}", tex);
        Assert.Contains(@"\begin{multicols}{2}", tex);
        Assert.Contains(@"Apples\swidxentry{, }\swidxpage{swidx1}\swidxpage{swidx4}\par", tex);
        Assert.Contains(@"Pears. See Fruit\par", tex);
        Assert.Contains(@"\hangindent=24pt\hangafter=1 \hspace*{12pt}Green", tex);
    }

    [Fact]
    public void Rtf_reads_Word_s_marks_and_an_index_in_columns_as_one_section()
    {
        // As Word writes it (FEATURES.md, Phase 45): \xe groups, and the INDEX field's result between section breaks.
        var d = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\sectd\pgnrestart\pgnstarts5 " +
            @"\pard Apples{\xe {Apples}}{\xe {\f0 Apples\:Green}} grow.\par" +
            @"\pard Pears{\xe {Pears}{\txe See Fruit}} too.\par" +
            @"\pard {\field{\*\fldinst { INDEX \\c ""2"" \\z ""1033"" }}{\fldrslt {\sect }\sectd \sbknone\cols2 \pard Apples, 1\par Green, 1\par {\sect }\sectd \sbknone }}" +
            @"\pard\plain\sectd \sbknone {\par }}");
        Assert.Equal(new[] { new IndexMarkContent("Apples"), new IndexMarkContent("Apples:Green") }, d.Paragraphs[0].Runs.Where(r => r.IsIndexMark).Select(r => r.IndexMark!));
        Assert.Equal(new IndexMarkContent("Pears", "See Fruit"), d.Paragraphs[1].Runs.Single(r => r.IsIndexMark).IndexMark);
        Assert.Equal("Apples grow.", string.Concat(d.Paragraphs[0].Runs.Where(r => !r.IsObject).Select(r => r.Text)));
        Assert.Equal(new IndexContent { Columns = 2 }, d.Paragraphs.SelectMany(p => p.Runs).Single(r => r.IsIndex).Index);
        Assert.Single(d.Sections());
        Assert.Equal(5, d.FinalSection.PageNumberStart);   // the section around the index keeps its own numbering
    }

    [Fact]
    public void Docx_reads_Word_s_marks_and_an_index_in_columns_as_one_section()
    {
        // Word's own layout, cut down from the index it built.
        var body =
            """<w:p><w:r><w:t>Apples</w:t></w:r><w:r><w:fldChar w:fldCharType="begin"/></w:r><w:r><w:instrText xml:space="preserve"> XE "Apples" </w:instrText></w:r><w:r><w:fldChar w:fldCharType="end"/></w:r>""" +
            """<w:fldSimple w:instr=" XE &quot;Apples:Green&quot; "/><w:r><w:t xml:space="preserve"> grow.</w:t></w:r></w:p>""" +
            """<w:p><w:r><w:t>Pears</w:t></w:r><w:r><w:fldChar w:fldCharType="begin"/></w:r><w:r><w:instrText xml:space="preserve"> XE "Pears" \t "See Fruit" </w:instrText></w:r><w:r><w:fldChar w:fldCharType="end"/></w:r></w:p>""" +
            """<w:p><w:pPr><w:sectPr><w:pgNumType w:start="5"/><w:cols w:space="720"/></w:sectPr></w:pPr><w:r><w:fldChar w:fldCharType="begin"/></w:r><w:r><w:instrText xml:space="preserve"> INDEX \c "2" \z "1033" </w:instrText></w:r><w:r><w:fldChar w:fldCharType="separate"/></w:r></w:p>""" +
            """<w:p><w:pPr><w:pStyle w:val="Index1"/></w:pPr><w:r><w:t>Apples, 1</w:t></w:r></w:p>""" +
            """<w:p><w:pPr><w:sectPr><w:type w:val="continuous"/><w:cols w:num="2" w:space="720"/></w:sectPr></w:pPr></w:p>""" +
            """<w:p><w:r><w:fldChar w:fldCharType="end"/></w:r></w:p>""";
        var d = DocxImporter.Read(DocxImporterTests.Docx(body, "", section: """<w:type w:val="continuous"/><w:cols w:space="720"/>"""));
        Assert.Equal(new[] { new IndexMarkContent("Apples"), new IndexMarkContent("Apples:Green") }, d.Paragraphs[0].Runs.Where(r => r.IsIndexMark).Select(r => r.IndexMark!));
        Assert.Equal(new IndexMarkContent("Pears", "See Fruit"), d.Paragraphs[1].Runs.Single(r => r.IsIndexMark).IndexMark);
        Assert.Equal(new IndexContent { Columns = 2 }, d.Paragraphs[2].Runs.Single().Index);
        Assert.Equal(3, d.Paragraphs.Count);   // the field's entries and its begin and end paragraphs are not kept
        Assert.Single(d.Sections());
        Assert.Equal(5, d.FinalSection.PageNumberStart);
        Assert.Equal(1, d.FinalSection.Setup?.Columns ?? 1);
    }
}

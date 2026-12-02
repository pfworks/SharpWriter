using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 46.3: numbered headings, their list carried by their styles; and lists kept whole when a style is applied.</summary>
public class NumberedHeadingTests
{
    /// <summary>A sheet whose Heading 1 and 2 carry Word's "1 Heading 1" scheme, as Format ▸ Multilevel List leaves it.</summary>
    private static StyleSheet Numbered()
    {
        var list = ListLibrary.NumberedHeadings with { Id = "word-headings~1" };
        var sheet = StyleSheet.CreateDefault().WithList(list);
        foreach (var level in new[] { 0, 1, 2 })
        {
            var style = sheet.Get($"Heading {level + 1}");
            sheet = sheet.With(style with { Paragraph = ListNumbering.Stamp(style.Paragraph, list, level) with { ListFromStyle = true } });
        }
        return sheet;
    }

    private static Paragraph Styled(StyleSheet sheet, string style, string text) =>
        new(new[] { new Run(text) }, StyleSheet.ApplyTo(ParagraphFormat.Default, sheet.Get(style)));

    private static TextDocument Sample()
    {
        var sheet = Numbered();
        return new TextDocument(new[]
        {
            Styled(sheet, "Heading 1", "Scope"), Styled(sheet, StyleSheet.NormalStyle, "Some words."),
            Styled(sheet, "Heading 2", "Parties"), Styled(sheet, "Heading 2", "Terms"),
            Styled(sheet, "Heading 1", "Notices"), Styled(sheet, "Heading 2", "Addresses"),
        }) { Styles = sheet };
    }

    [Fact]
    public void A_heading_style_with_a_list_numbers_its_paragraphs_across_the_body_text()
    {
        Assert.Equal(new[] { "1", "", "1.1", "1.2", "2", "2.1" }, Sample().ListMarkers());
        Assert.True(Sample().Paragraphs[0].Format.ListFromStyle);
        Assert.False(Sample().Paragraphs[1].Format.IsList);
    }

    [Fact]
    public void Another_style_takes_a_style_s_list_away_and_keeps_a_paragraph_s_own()
    {
        var sheet = Numbered();
        var heading = StyleSheet.ApplyTo(ParagraphFormat.Default, sheet.Get("Heading 1"));
        Assert.False(StyleSheet.ApplyTo(heading, sheet.Get(StyleSheet.NormalStyle)).IsList);   // Enter after a heading: Normal, no number
        Assert.Equal(1, StyleSheet.ApplyTo(heading, sheet.Get("Heading 2")).ListLevel);         // demoted: its level follows its style

        var own = ListNumbering.Stamp(ParagraphFormat.Default, ListLibrary.Legal with { Id = "legal~1" }, 2) with { ListStartAt = 4 };
        var restyled = StyleSheet.ApplyTo(own, sheet.Get("Quote"));
        Assert.Equal((ListKind.Number, "legal~1", 2, (int?)4, own.ListTextAt, false),
                     (restyled.List, restyled.ListId, restyled.ListLevel, restyled.ListStartAt, restyled.ListTextAt, restyled.ListFromStyle));
        // The plain lists keep what they always kept.
        var plain = StyleSheet.ApplyTo(ParagraphFormat.Default with { List = ListKind.Bullet, ListLevel = 1 }, sheet.Get("Quote"));
        Assert.Equal((ListKind.Bullet, 1, (string?)null), (plain.List, plain.ListLevel, plain.ListId));
    }

    [Fact]
    public void The_outline_has_the_numbers_beside_the_words()
    {
        var outline = DocumentOutline.Of(Sample());
        Assert.Equal(new[] { "1 Scope", "1.1 Parties", "1.2 Terms", "2 Notices", "2.1 Addresses" }, outline.Select(e => e.Shown));
        Assert.Equal("Parties", outline[1].Text);   // the words alone, for a reference to them
        Assert.Equal("1.1", outline[1].Number);
    }

    [Fact]
    public void A_cross_reference_to_a_heading_s_number()
    {
        var d = Sample();
        Assert.Equal("1.2", CrossReferences.Shown(d, 1, new CrossRefContent("Terms", CrossRefKind.Number), null));
        Assert.Equal("Terms", CrossReferences.Shown(d, 1, new CrossRefContent("Terms", CrossRefKind.Text), null));
        Assert.Equal(" REF _Toc1 \\r \\h ", CrossReferences.FieldInstruction(CrossRefKind.Number, "_Toc1"));
        Assert.Equal(("_Toc1", CrossRefKind.Number), CrossReferences.FromField(CrossReferences.FieldInstruction(CrossRefKind.Number, "_Toc1")));

        var plain = new TextDocument(new[] { new Paragraph(new[] { new Run("Unnumbered") }, ParagraphFormat.Default with { StyleName = "Heading 1" }) }) { Styles = StyleSheet.CreateDefault() };
        Assert.Equal("0", CrossReferences.Shown(plain, 0, new CrossRefContent("Unnumbered", CrossRefKind.Number), null));   // as Word's
    }

    [Fact]
    public void The_heading_schemes_link_every_level_to_its_heading()
    {
        foreach (var scheme in new[] { ListLibrary.NumberedHeadings, ListLibrary.ChapterHeadings, ListLibrary.OutlineHeadings })
        {
            Assert.True(ListLibrary.NumbersHeadings(scheme));
            Assert.Equal(Enumerable.Range(1, 9).Select(n => $"Heading {n}"), scheme.Levels.Select(l => l.LinkedStyle));
        }
        Assert.Equal("Chapter 3", ListNumbering.MarkerText(ListLibrary.ChapterHeadings, 0, new[] { 3, 0, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Equal("II.", ListNumbering.MarkerText(ListLibrary.OutlineHeadings, 0, new[] { 2, 0, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.False(ListLibrary.NumbersHeadings(ListLibrary.Legal));
    }

    [Fact]
    public void Markdown_HTML_and_LaTeX_write_numbered_headings_as_headings_and_a_list_s_own_markers()
    {
        var d = Sample();
        var articles = ListLibrary.Articles with { Id = "word-article~1" };
        var legal = ListLibrary.Legal with { Id = "word-1.1.1~1" };
        var paragraphs = d.Paragraphs.Concat(new[]
        {
            new Paragraph(new[] { new Run("Definitions") }, ListNumbering.Stamp(ParagraphFormat.Default, articles, 0)),
            new Paragraph(new[] { new Run("Term") }, ListNumbering.Stamp(ParagraphFormat.Default, legal, 0) with { ListStartAt = 5 }),
            new Paragraph(new[] { new Run("Plain") }, ParagraphFormat.Default with { List = ListKind.Number }),
        }).ToList();
        var all = new TextDocument(paragraphs) { Styles = d.Styles.WithList(articles).WithList(legal) };

        var md = MarkdownWriter.Write(all, "img").Text;
        Assert.Contains("## 1\\.1 Parties", md.Replace("1.1 Parties", "1\\.1 Parties"));   // the heading, with its number
        Assert.DoesNotContain("- Parties", md);
        Assert.Contains("- Article I\\. Definitions", md.Replace("Article I. Definitions", "Article I\\. Definitions"));
        Assert.Contains("5. Term", md);
        Assert.Contains("1. Plain", md);

        var html = HtmlWriter.Body(all);
        Assert.Matches(@"<h2[^>]*>1\.1 .*?Parties", html);   // the heading, its number before its words
        Assert.Contains("value=\"5\"", html);
        Assert.Contains("list-style-type:none", html);

        var tex = LatexWriter.ToLatex(all, "", _ => "");
        Assert.Contains(@"\subsection*{1.1\quad ", tex);
        Assert.Contains(@"\item[Article I.] ", tex);
        Assert.Contains(@"\item[5.] ", tex);
        Assert.Contains(@"\item ", tex);   // a plain item, LaTeX's own numbering
        Assert.DoesNotContain(@"\item[1.1]", tex);
    }

    [Fact]
    public void Swdoc_keeps_the_styles_lists()
    {
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(Sample()));
        Assert.Equal(new[] { "1", "", "1.1", "1.2", "2", "2.1" }, back.ListMarkers());
        Assert.True(back.Styles.Get("Heading 2").Paragraph.ListFromStyle);
        Assert.Equal("word-headings~1", back.Styles.Get("Heading 2").Paragraph.ListId);
    }
}

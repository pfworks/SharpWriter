using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 42: styles of your own — made, modified, renamed, deleted, captured; Heading 4 to 9; headings by outline level.</summary>
public class StylesOfYourOwnTests
{
    private static readonly StyleSheet Sheet = StyleSheet.CreateDefault();
    private static readonly CharacterFormat Body = Sheet.Get(StyleSheet.NormalStyle).Character;

    private static Paragraph P(string text, string style, CharacterFormat? lettering = null, ParagraphFormat? format = null) =>
        new(new[] { new Run(text, lettering ?? Sheet.Get(style).Character) }, (format ?? Sheet.Get(style).Paragraph) with { StyleName = style });

    [Fact]
    public void Headings_four_to_nine_are_built_in_each_its_level_and_body_text_after()
    {
        for (var level = 1; level <= 9; level++)
        {
            var h = Sheet.Get("Heading " + level);
            Assert.Equal(("Heading " + level, level, StyleSheet.NormalStyle), (h.Name, h.OutlineLevel, h.NextStyle));
            Assert.True(StyleSheet.IsBuiltIn(h.Name));
        }
        Assert.True(Sheet.Get("Heading 4").Character.FontSize > Sheet.Get("Heading 9").Character.FontSize);
        Assert.False(StyleSheet.IsBuiltIn("Heading 10"));
        Assert.False(StyleSheet.IsBuiltIn("Callout"));
    }

    [Fact]
    public void Names_are_checked()
    {
        Assert.NotNull(Sheet.NameProblem(""));
        Assert.NotNull(Sheet.NameProblem("heading 2"));          // taken, whatever its case
        Assert.Null(Sheet.NameProblem("Callout"));
        Assert.Null(Sheet.NameProblem("Heading 2", "Heading 2"));   // its own name
        Assert.NotNull(Sheet.NameProblem("Big Heading", "Heading 2"));   // a built-in keeps its name
    }

    [Fact]
    public void Redefining_restamps_by_delta_both_lettering_and_paragraph()
    {
        var callout = new ParagraphStyle { Name = "Callout", Character = Body with { Italic = true }, Paragraph = ParagraphFormat.Default with { IndentLeft = 18 } };
        var sheet = Sheet.With(callout);
        var plain = P("plain", "Callout", callout.Character, callout.Paragraph);
        var own = new Paragraph(new[] { new Run("bold one", callout.Character with { Bold = true }) }, callout.Paragraph with { StyleName = "Callout", IndentLeft = 50 });

        var updated = callout with { Character = callout.Character with { Foreground = "#1F5FA8" }, Paragraph = callout.Paragraph with { IndentLeft = 36, SpaceAfter = 9 } };
        var (next, paragraphs) = StyleSheet.Redefine(sheet, new[] { plain, own, P("other", "Normal") }, "Callout", updated);

        Assert.Equal("#1F5FA8", next.Get("Callout").Character.Foreground);
        Assert.Equal(("#1F5FA8", 36.0, 9.0), (paragraphs[0].Runs[0].Format.Foreground, paragraphs[0].Format.IndentLeft, paragraphs[0].Format.SpaceAfter));
        Assert.True(paragraphs[1].Runs[0].Format.Bold);                 // its own bold kept
        Assert.Equal(50, paragraphs[1].Format.IndentLeft);              // and its own indent
        Assert.Equal(9, paragraphs[1].Format.SpaceAfter);               // but the new spacing, which it had as the style's
        Assert.Same(paragraphs[2].Runs[0], paragraphs[2].Runs[0]);
        Assert.Equal("Normal", paragraphs[2].Format.StyleName);
    }

    [Fact]
    public void Renaming_moves_its_paragraphs_and_the_styles_that_lead_to_it()
    {
        var sheet = Sheet.With(new ParagraphStyle { Name = "Callout" }).With(Sheet.Get("Quote") with { NextStyle = "Callout" });
        var (next, paragraphs) = StyleSheet.Redefine(sheet, new[] { P("x", "Normal") }.Select(p => new Paragraph(p.Runs, p.Format with { StyleName = "Callout" })).ToList(),
                                                     "Callout", sheet.Get("Callout") with { Name = "Pull Quote" });
        Assert.False(next.Contains("Callout"));
        Assert.True(next.Contains("Pull Quote"));
        Assert.Equal("Pull Quote", paragraphs[0].Format.StyleName);
        Assert.Equal("Pull Quote", next.Get("Quote").NextStyle);
    }

    [Fact]
    public void Deleting_makes_its_paragraphs_Normal_and_leaves_the_built_in_ones_alone()
    {
        var callout = new ParagraphStyle { Name = "Callout", Character = Body with { Italic = true }, Paragraph = ParagraphFormat.Default with { IndentLeft = 18 } };
        var sheet = Sheet.With(callout);
        var (next, paragraphs) = StyleSheet.Delete(sheet, new[] { P("x", "Callout", callout.Character, callout.Paragraph) }, "Callout");
        Assert.False(next.Contains("Callout"));
        Assert.Equal(("Normal", false, 0.0), (paragraphs[0].Format.StyleName, paragraphs[0].Runs[0].Format.Italic, paragraphs[0].Format.IndentLeft));

        var (same, _) = StyleSheet.Delete(Sheet, Array.Empty<Paragraph>(), "Heading 2");
        Assert.True(same.Contains("Heading 2"));
    }

    [Fact]
    public void A_style_from_formatting_leaves_out_what_belongs_to_one_place()
    {
        var lettering = Body with { Bold = true, Link = "https://example.com", Comments = "3" };
        var format = ParagraphFormat.Default with { IndentLeft = 20, List = ListKind.Bullet, BreakBefore = BreakKind.Page, Alignment = ParagraphAlignment.Center };
        var made = StyleSheet.FromFormatting("Mine", lettering, format, new ParagraphStyle { OutlineLevel = 2 });
        Assert.Equal(("Mine", 2, true, null, null), (made.Name, made.OutlineLevel, made.Character.Bold, made.Character.Link, made.Character.Comments));
        Assert.Equal((20.0, ListKind.None, BreakKind.None, ParagraphAlignment.Center, "Mine"),
                     (made.Paragraph.IndentLeft, made.Paragraph.List, made.Paragraph.BreakBefore, made.Paragraph.Alignment, made.Paragraph.StyleName));
        Assert.Contains("bold", StyleSheet.Describe(made));
        Assert.Contains("centred", StyleSheet.Describe(made));
    }

    [Fact]
    public void A_style_of_your_own_with_an_outline_level_is_a_heading_everywhere()
    {
        var sheet = Sheet.With(new ParagraphStyle { Name = "Part", Character = Body with { Bold = true }, OutlineLevel = 1 });
        var document = new TextDocument(new[]
        {
            P("Part One", "Normal") is var p ? new Paragraph(p.Runs, p.Format with { StyleName = "Part" }) : null!,
            P("Deep", "Heading 5"),
            P("Body", "Normal"),
        }) { Styles = sheet };

        Assert.Equal(new[] { 1, 5 }, DocumentOutline.Of(document).Select(e => e.Level));
        var md = MarkdownWriter.Write(document, "img").Text;
        Assert.Contains("# Part One", md);
        Assert.Contains("##### Deep", md);
        var html = HtmlWriter.Body(document);
        Assert.Contains("<h1", html);
        Assert.Contains("<h5", html);
        var tex = LatexWriter.ToLatex(document, "", _ => "");
        Assert.Contains(@"\swstyle{Part}", tex);   // a style of one's own is marked by its name, to read back as it was
        Assert.Contains(@"\subparagraph*{Deep}", tex);
    }

    [Fact]
    public void Deeper_headings_come_back_from_markdown_and_latex()
    {
        var md = MarkdownImporter.Read("#### Four\n\n###### Six\n\nBody");
        Assert.Equal(new[] { "Heading 4", "Heading 6" }, md.Paragraphs.Take(2).Select(p => p.Format.StyleName));
        var tex = LatexImporter.Read(@"\documentclass{article}\begin{document}\paragraph*{Four}Text\subparagraph{Five}More\end{document}");
        Assert.Contains(tex.Paragraphs, p => p.Format.StyleName == "Heading 4" && p.Text == "Four");
        Assert.Contains(tex.Paragraphs, p => p.Format.StyleName == "Heading 5" && p.Text == "Five");
    }

    [Fact]
    public void Editing_a_style_in_the_document_keeps_a_paragraph_s_own_indent()
    {
        var doc = new TextDocument(new[] { new Paragraph(new[] { new Run("q", Sheet.Get("Quote").Character) }, Sheet.Get("Quote").Paragraph with { StyleName = "Quote", IndentLeft = 90 }) }) { Styles = Sheet };
        doc.UpdateStyle(Sheet.Get("Quote") with { Paragraph = Sheet.Get("Quote").Paragraph with { SpaceAfter = 20 } });
        Assert.Equal((90.0, 20.0), (doc.Paragraphs[0].Format.IndentLeft, doc.Paragraphs[0].Format.SpaceAfter));
    }
}

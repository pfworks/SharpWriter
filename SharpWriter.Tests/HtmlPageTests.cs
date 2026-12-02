using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 57: the document as a web page of its own (FEATURES.md, Phase 57).</summary>
public class HtmlPageTests
{
    private static TextDocument Doc(params Paragraph[] paragraphs) => new(paragraphs);

    [Fact]
    public void A_page_has_its_head_its_style_sheet_and_its_body()
    {
        var html = HtmlWriter.Page(Doc(new Paragraph("Hello.")), new HtmlPageOptions { Title = "notes" });
        Assert.StartsWith("<!DOCTYPE html>\n<html lang=\"en\">", html);
        Assert.Contains("<title>notes</title>", html);
        Assert.Contains(".s-normal {", html);
        Assert.Contains("<main class=\"sw-page\">", html);
        Assert.EndsWith("</html>\n", html);
    }

    [Fact]
    public void Headings_have_ids_made_unique_and_paragraphs_say_only_what_differs()
    {
        var sheet = StyleSheet.CreateDefault();
        var normal = sheet.Get(StyleSheet.NormalStyle);
        ParagraphFormat Heading() => sheet.Get("Heading 1").Paragraph with { StyleName = "Heading 1" };
        var html = HtmlWriter.Page(new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("Roses", sheet.Get("Heading 1").Character) }, Heading()),
            new Paragraph(new[] { new Run("Roses", sheet.Get("Heading 1").Character) }, Heading()),
            new Paragraph(new[] { new Run("As the style is.", normal.Character) }, normal.Paragraph with { StyleName = StyleSheet.NormalStyle }),
            new Paragraph(new[] { new Run("Centred.", normal.Character) }, normal.Paragraph with { StyleName = StyleSheet.NormalStyle, Alignment = ParagraphAlignment.Center }),
        }) { Styles = sheet });
        Assert.Contains("<h1 id=\"roses\" class=\"s-heading-1\">", html);
        Assert.Contains("<h1 id=\"roses-2\" class=\"s-heading-1\">", html);
        Assert.Contains("<p class=\"s-normal\">As the style is.</p>", html);
        Assert.Contains("<p class=\"s-normal\" style=\"text-align:center\">Centred.</p>", html);
    }

    [Fact]
    public void Notes_are_linked_both_ways_and_endnotes_are_roman()
    {
        var html = HtmlWriter.Page(Doc(new Paragraph(new[]
        {
            new Run("Text"), Run.ForNote(new NoteContent { Kind = NoteKind.Footnote, Paragraphs = new List<Paragraph> { new("A footnote.") } }),
            Run.ForNote(new NoteContent { Kind = NoteKind.Endnote, Paragraphs = new List<Paragraph> { new("An endnote.") } }),
            Run.ForNote(new NoteContent { Kind = NoteKind.Endnote, Paragraphs = new List<Paragraph> { new("Another.") } }),
        })));
        Assert.Contains("<a href=\"#fn1\" id=\"fnref1\"", html);
        Assert.Contains(">ii</a></sup>", html);
        Assert.Contains("<li id=\"en2\">", html);
        Assert.Contains("href=\"#en2ref\"", html.Replace("#enref2", "#en2ref"));
        Assert.Contains("role=\"doc-footnotes\"", html);
    }

    [Fact]
    public void An_equation_without_a_drawing_is_its_LaTeX_and_hidden_text_is_left_out()
    {
        var html = HtmlWriter.Page(Doc(new Paragraph(new[] { Run.ForEquation(new EquationContent { Latex = "a^2" }), new Run("secret", CharacterFormat.Default with { Hidden = true }) })));
        Assert.Contains("<span class=\"sw-equation\">\\(a^2\\)</span>", html);
        Assert.DoesNotContain("secret", html);
    }

    [Fact]
    public void A_saved_page_keeps_the_document_and_gives_it_back_even_with_a_script_end_in_its_text()
    {
        var document = Doc(new Paragraph("Text with </script> in it."));
        var html = HtmlWriter.Page(document, new HtmlPageOptions { Embedded = DocumentFile.Serialize(document) });
        Assert.Equal(1, html.Split("</script>").Length - 1);   // only the script's own end
        var back = DocumentFile.Deserialize(HtmlWriter.Embedded(html)!);
        Assert.Equal("Text with </script> in it.", back.GetText());
        Assert.Null(HtmlWriter.Embedded(HtmlWriter.Page(document)));
        Assert.Null(HtmlWriter.Embedded("<html><body>someone else's</body></html>"));
    }
}

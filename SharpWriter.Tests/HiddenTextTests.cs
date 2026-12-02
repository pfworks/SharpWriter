using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 43: hidden text, kept but never shown where it would be read or printed.</summary>
public class HiddenTextTests
{
    private static readonly CharacterFormat Plain = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };

    private static TextDocument Doc() => new(new[]
    {
        new Paragraph(new[] { new Run("Seen ", Plain), new Run("secret ", Plain with { Hidden = true }), new Run("too.", Plain) }),
    });

    [Fact]
    public void It_is_kept_in_swdoc_and_older_files_read_as_shown()
    {
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(Doc()));
        Assert.True(back.Paragraphs[0].Runs[1].Format.Hidden);
        Assert.False(back.Paragraphs[0].Runs[0].Format.Hidden);
        Assert.Equal("Seen secret too.", back.GetText());
    }

    [Fact]
    public void The_font_dialog_and_a_style_edit_carry_it()
    {
        var shown = Plain;
        Assert.True(Lettering.Apply(Plain with { Bold = true }, shown, shown with { Hidden = true }).Hidden);
        Assert.True(StyleSheet.Restamp(Plain, Plain, Plain with { Hidden = true }).Hidden);
        Assert.False(StyleSheet.Restamp(Plain with { Hidden = false }, Plain, Plain).Hidden);
    }

    [Fact]
    public void Markdown_html_and_latex_leave_it_out()
    {
        Assert.Equal("Seen too.", MarkdownWriter.Write(Doc(), "img").Text.Trim());
        Assert.DoesNotContain("secret", HtmlWriter.Body(Doc()));
        Assert.DoesNotContain("secret", LatexWriter.ToLatex(Doc(), "", _ => ""));
    }
}

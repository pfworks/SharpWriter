using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 39: superscript and subscript, capitals, underline styles, the Font dialog's changes, Change Case.</summary>
public class LetteringTests
{
    private static readonly CharacterFormat Plain = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };

    private static TextDocument Doc(params Run[] runs) => new(new[] { new Paragraph(runs) });

    [Fact]
    public void Superscript_and_subscript_are_one_setting()
    {
        var super = Plain.WithPosition(VerticalPosition.Superscript, true);
        Assert.Equal(VerticalPosition.Superscript, super.Position);
        Assert.Equal(VerticalPosition.Subscript, super.WithPosition(VerticalPosition.Subscript, true).Position);
        Assert.Equal(VerticalPosition.Normal, super.WithPosition(VerticalPosition.Superscript, false).Position);
        // Turning subscript off leaves superscript alone.
        Assert.Equal(VerticalPosition.Superscript, super.WithPosition(VerticalPosition.Subscript, false).Position);
    }

    [Fact]
    public void Capitals_are_shown_one_character_for_one_and_the_text_keeps_its_case()
    {
        var small = Plain with { SmallCaps = true };
        Assert.Equal("ABC DEF ß", small.Shown("Abc def ß"));
        Assert.True(small.IsSmallCap('b'));
        Assert.False(small.IsSmallCap('A'));
        Assert.False(small.IsSmallCap('ß'));   // its capital is two letters: it stays as it is, full size
        Assert.False((small with { AllCaps = true }).IsSmallCap('b'));
        Assert.Equal("ABC", (Plain with { AllCaps = true }).Shown("aBc"));
        Assert.Equal("aBc", Plain.Shown("aBc"));
    }

    [Fact]
    public void The_font_dialog_changes_only_what_was_changed()
    {
        var shown = Plain with { Bold = true };
        var chosen = shown with { Italic = true, Position = VerticalPosition.Superscript, UnderlineStyle = UnderlineStyle.Wavy, Underline = true };

        var boldRun = Lettering.Apply(shown, shown, chosen);
        var plainRun = Lettering.Apply(Plain with { FontFamily = "Georgia" }, shown, chosen);

        Assert.True(boldRun.Bold && boldRun.Italic);
        Assert.False(plainRun.Bold);                       // it was not bold, and bold was not changed
        Assert.True(plainRun.Italic);
        Assert.Equal("Georgia", plainRun.FontFamily);      // nor was the font
        Assert.Equal(VerticalPosition.Superscript, plainRun.Position);
        Assert.Equal(UnderlineStyle.Wavy, plainRun.UnderlineStyle);
        Assert.True(plainRun.Underline);
    }

    [Theory]
    [InlineData(CaseChange.Upper, "the cat's hat. a dog!", "THE CAT'S HAT. A DOG!")]
    [InlineData(CaseChange.Lower, "The CAT's Hat", "the cat's hat")]
    [InlineData(CaseChange.Title, "the cat's HAT o'clock", "The Cat's Hat O'clock")]
    [InlineData(CaseChange.Toggle, "Hello World", "hELLO wORLD")]
    [InlineData(CaseChange.Sentence, "the cat sat. the dog ran! did it? (yes) \"quite\" so.", "The cat sat. The dog ran! Did it? (Yes) \"quite\" so.")]
    public void Change_case(CaseChange change, string text, string expected) =>
        Assert.Equal(expected, Lettering.ChangeCase(text, change));

    [Fact]
    public void Sentence_case_knows_whether_the_text_starts_a_sentence()
    {
        Assert.Equal("cat sat", Lettering.ChangeCase("cat sat", CaseChange.Sentence, "the "));
        Assert.Equal("Cat sat", Lettering.ChangeCase("cat sat", CaseChange.Sentence, "Done. "));
        Assert.Equal("Cat", Lettering.ChangeCase("cat", CaseChange.Sentence, "end\n"));
    }

    [Fact]
    public void Change_case_never_changes_the_length() =>
        Assert.Equal("STRASSE".Length - 1, Lettering.ChangeCase("straße", CaseChange.Upper).Length);

    [Fact]
    public void Replacing_letters_keeps_every_run_and_its_formatting()
    {
        var bold = Plain with { Bold = true };
        var doc = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("one ", Plain), new Run("two", bold), Run.ForImage(new ImageContent()) }),
            new Paragraph(new[] { new Run("three", Plain) }),
        });

        var text = doc.GetText(2, 10);   // "e two￼\nthr"
        doc.ReplaceLetters(2, Lettering.ChangeCase(text, CaseChange.Upper));

        Assert.Equal("onE TWO" + Run.ObjectReplacement + "\nTHRee", doc.GetText());
        var first = doc.Paragraphs[0].Runs;
        Assert.Equal(3, first.Count);
        Assert.True(first[1].Format.Bold);
        Assert.Equal("TWO", first[1].Text);
        Assert.True(first[2].IsImage);
    }

    [Fact]
    public void A_style_edit_restamps_the_new_settings_by_delta()
    {
        var previous = Plain;
        var next = Plain with { SmallCaps = true, UnderlineColour = "#FF0000" };
        var direct = Plain with { Position = VerticalPosition.Superscript };
        var restamped = StyleSheet.Restamp(direct, previous, next);
        Assert.True(restamped.SmallCaps);
        Assert.Equal("#FF0000", restamped.UnderlineColour);
        Assert.Equal(VerticalPosition.Superscript, restamped.Position);   // its own, kept
    }

    [Fact]
    public void Swdoc_keeps_them_and_an_older_file_reads_as_none()
    {
        var f = Plain with
        {
            Position = VerticalPosition.Subscript, SmallCaps = true, AllCaps = true,
            Underline = true, UnderlineStyle = UnderlineStyle.Dotted, UnderlineColour = "#00FF00",
        };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(Doc(new Run("H2O", f)))).Paragraphs[0].Runs[0].Format;
        Assert.Equal(f, back);

        var old = DocumentFile.Serialize(Doc(new Run("x", Plain)))
            .Replace("\"Position\":\"Normal\",", "").Replace("\"SmallCaps\":false,", "").Replace("\"UnderlineStyle\":\"Single\",", "");
        Assert.Equal(Plain, DocumentFile.Deserialize(old).Paragraphs[0].Runs[0].Format);
    }

    [Fact]
    public void Rtf_reads_them()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}{\colortbl;\red0\green0\blue0;\red255\green0\blue0;}" +
                                 @"\pard x{\super 2}H{\sub 2}O {\scaps Small} {\caps all} {\uldb\ulc2 dbl} {\ulwave wave}{\ulw words}\par}");
        Run R(string t) => d.Paragraphs[0].Runs.First(r => r.Text.Trim() == t);
        Assert.Equal(VerticalPosition.Superscript, R("2").Format.Position);
        Assert.Equal(VerticalPosition.Subscript, d.Paragraphs[0].Runs.Last(r => r.Text == "2").Format.Position);
        Assert.Equal(VerticalPosition.Normal, R("O").Format.Position);
        Assert.True(R("Small").Format.SmallCaps);
        Assert.True(R("all").Format.AllCaps);
        Assert.Equal((true, UnderlineStyle.Double, "#FF0000"), (R("dbl").Format.Underline, R("dbl").Format.UnderlineStyle, R("dbl").Format.UnderlineColour));
        Assert.Equal(UnderlineStyle.Wavy, R("wave").Format.UnderlineStyle);
        Assert.Equal(UnderlineStyle.Words, R("words").Format.UnderlineStyle);
    }

    [Fact]
    public void Markdown_writes_and_reads_superscript_and_subscript_as_html()
    {
        var doc = Doc(new Run("E=mc", Plain), new Run("2", Plain with { Position = VerticalPosition.Superscript }),
                      new Run(" and H", Plain), new Run("2", Plain with { Position = VerticalPosition.Subscript }), new Run("O", Plain));
        var md = MarkdownWriter.Write(doc, "img").Text.Trim();
        Assert.Equal("E=mc<sup>2</sup> and H<sub>2</sub>O", md);

        var back = MarkdownImporter.Read(md).Paragraphs[0].Runs;
        Assert.Equal(VerticalPosition.Superscript, back.First(r => r.Text == "2").Format.Position);
        Assert.Equal(VerticalPosition.Subscript, back.Last(r => r.Text == "2").Format.Position);
        Assert.Equal("E=mc2 and H2O", string.Concat(back.Select(r => r.Text)));
    }

    [Fact]
    public void Latex_writes_and_reads_them()
    {
        var doc = Doc(new Run("x", Plain), new Run("2", Plain with { Position = VerticalPosition.Superscript }),
                      new Run(" ", Plain), new Run("Small", Plain with { SmallCaps = true }),
                      new Run(" ", Plain), new Run("dbl", Plain with { Underline = true, UnderlineStyle = UnderlineStyle.Double }),
                      new Run(" ", Plain), new Run("lo", Plain with { Position = VerticalPosition.Subscript }));
        var tex = LatexWriter.ToLatex(doc, "", _ => "");
        Assert.Contains(@"\textsuperscript{2}", tex);
        Assert.Contains(@"\textsc{Small}", tex);
        Assert.Contains(@"\uuline{dbl}", tex);
        Assert.Contains(@"\textsubscript{lo}", tex);

        var back = LatexImporter.Read(tex).Paragraphs.SelectMany(p => p.Runs).ToList();
        Assert.Equal(VerticalPosition.Superscript, back.First(r => r.Text == "2").Format.Position);
        Assert.True(back.First(r => r.Text == "Small").Format.SmallCaps);
        Assert.Equal(UnderlineStyle.Double, back.First(r => r.Text == "dbl").Format.UnderlineStyle);
        Assert.Equal(VerticalPosition.Subscript, back.First(r => r.Text == "lo").Format.Position);
    }

    [Fact]
    public void Html_for_the_clipboard_carries_them()
    {
        var html = HtmlWriter.Body(Doc(new Run("2", Plain with { Position = VerticalPosition.Superscript, SmallCaps = true }),
                                           new Run("w", Plain with { Underline = true, UnderlineStyle = UnderlineStyle.Wavy, UnderlineColour = "#FF0000" })));
        Assert.Contains("<sup>", html);
        Assert.Contains("font-variant:small-caps", html);
        Assert.Contains("text-decoration-style:wavy;text-decoration-color:#FF0000", html);
    }
}

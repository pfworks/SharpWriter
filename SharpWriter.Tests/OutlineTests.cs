using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>The outline the navigation pane shows and rearranges (Phase 13).</summary>
public class OutlineTests
{
    static readonly StyleSheet Styles = StyleSheet.CreateDefault();

    static Paragraph P(string style, string text) =>
        new(new[] { new Run(text, Styles.Get(style).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, Styles.Get(style)));

    /// <summary>
    /// 0 Title, 1 body, 2 H1 Soil, 3 body, 4 H2 Compost, 5 body, 6 H2 Mulch,
    /// 7 H1 Water, 8 body, 9 H2 Butts, 10 body, 11 (empty)
    /// </summary>
    static TextDocument Garden() => new(new[]
    {
        P("Title", "Garden Guide"), P("Normal", "Intro."),
        P("Heading 1", "Soil"), P("Normal", "About soil."),
        P("Heading 2", "Compost"), P("Normal", "Heaps."),
        P("Heading 2", "Mulch"),
        P("Heading 1", "Water"), P("Normal", "Rain."),
        P("Heading 2", "Butts"), P("Normal", "Barrels."),
        new Paragraph("", Styles.Get("Normal").Character),
    }) { Styles = Styles };

    static string Texts(IEnumerable<Paragraph> paragraphs) => string.Join("|", paragraphs.Select(p => p.Text));

    [Fact]
    public void HeadingsAreListedWithTheirLevelsAndSections()
    {
        var outline = DocumentOutline.Of(Garden());
        Assert.Equal(new[] { "Garden Guide", "Soil", "Compost", "Mulch", "Water", "Butts" }, outline.Select(e => e.Text));
        Assert.Equal(new[] { 1, 1, 2, 2, 1, 2 }, outline.Select(e => e.Level));
        // Soil's section runs to Water; Compost's to Mulch; Butts' to the end.
        Assert.Equal(7, outline[1].SectionEnd);
        Assert.Equal(6, outline[2].SectionEnd);
        Assert.Equal(12, outline[5].SectionEnd);
    }

    [Fact]
    public void TheHeadingAParagraphIsUnderIsTheLastBeforeIt()
    {
        var outline = DocumentOutline.Of(Garden());
        Assert.Equal("Compost", DocumentOutline.Containing(outline, 5)!.Text);
        Assert.Equal("Garden Guide", DocumentOutline.Containing(outline, 1)!.Text);
    }

    [Fact]
    public void ObjectsAndLineBreaksAreLeftOutOfTheShownText()
    {
        var heading = new Paragraph(new[] { new Run("Yield" + TextDocument.LineBreak + "per bed"), Run.ForEquation(new EquationContent { Latex = "x" }) },
                                    StyleSheet.ApplyTo(ParagraphFormat.Default, Styles.Get("Heading 1")));
        Assert.Equal("Yield per bed", DocumentOutline.Display(heading));
    }

    [Fact]
    public void HeadingsInTablesAreNotInTheOutline()
    {
        var document = Garden();
        var inCell = TableOperations.BuildTable(1, 1, 1).Paragraphs[1];
        var paragraphs = document.Paragraphs.ToList();
        paragraphs.Insert(1, new Paragraph(new[] { new Run("Cell heading") }, inCell.Format with { StyleName = "Heading 1" }));
        var outline = DocumentOutline.Of(new TextDocument(paragraphs) { Styles = Styles });
        Assert.DoesNotContain(outline, e => e.Text == "Cell heading");
    }

    [Fact]
    public void ASectionMovesWholeWithEverythingUnderIt()
    {
        var document = Garden();
        var outline = DocumentOutline.Of(document);
        var water = outline[4];
        var moved = DocumentOutline.MoveSection(document.Paragraphs, water, before: outline[1].Paragraph)!;
        Assert.Equal("Garden Guide|Intro.|Water|Rain.|Butts|Barrels.|Soil|About soil.|Compost|Heaps.|Mulch|", Texts(moved));
    }

    [Fact]
    public void ASectionMovedToTheEndStaysBeforeTheFinalEmptyParagraph()
    {
        var document = Garden();
        var outline = DocumentOutline.Of(document);
        var moved = DocumentOutline.MoveSection(document.Paragraphs, outline[1], before: document.Paragraphs.Count)!;
        Assert.Equal("Garden Guide|Intro.|Water|Rain.|Butts|Barrels.|Soil|About soil.|Compost|Heaps.|Mulch|", Texts(moved));
        Assert.Equal("", moved[^1].Text);
    }

    [Fact]
    public void MovingASectionIntoItselfIsRefused()
    {
        var document = Garden();
        var outline = DocumentOutline.Of(document);
        Assert.Null(DocumentOutline.MoveSection(document.Paragraphs, outline[1], before: outline[2].Paragraph));
        Assert.Null(DocumentOutline.MoveSection(document.Paragraphs, outline[1], before: outline[1].Paragraph));
    }

    [Fact]
    public void UpAndDownStepOverOneSectionAtTheSameLevel()
    {
        var outline = DocumentOutline.Of(Garden());
        var mulch = outline[3];
        Assert.Equal(outline[2].Paragraph, DocumentOutline.PlaceAbove(outline, mulch));    // above Compost
        Assert.Null(DocumentOutline.PlaceBelow(outline, mulch));                           // Water is a level up: no further down
        var soil = outline[1];
        Assert.Equal(outline[4].SectionEnd, DocumentOutline.PlaceBelow(outline, soil));    // below Water's section
    }

    [Fact]
    public void DemotingTakesTheHeadingsUnderItDownToo()
    {
        var document = Garden();
        var outline = DocumentOutline.Of(document);
        var demoted = DocumentOutline.ChangeLevel(document, outline[4], +1)!;    // Water H1 -> H2, Butts H2 -> H3
        Assert.Equal("Heading 2", demoted[7].Format.StyleName);
        Assert.Equal("Heading 3", demoted[9].Format.StyleName);
        Assert.Equal(Styles.Get("Heading 2").Character.FontSize, demoted[7].Runs[0].Format.FontSize);
        Assert.Equal("Normal", demoted[8].Format.StyleName);
    }

    [Fact]
    public void PromotingPastHeadingOneOrDemotingPastNineIsRefused()
    {
        var document = Garden();
        var outline = DocumentOutline.Of(document);
        Assert.Null(DocumentOutline.ChangeLevel(document, outline[1], -1));     // Soil is already Heading 1
        var deep = DocumentOutline.ChangeLevel(document, outline[1], +1)!;      // Soil -> H2, Compost and Mulch -> H3
        var again = new TextDocument(deep) { Styles = Styles };
        Assert.NotNull(DocumentOutline.ChangeLevel(again, DocumentOutline.Of(again)[1], +1));   // to 3 and 4: Heading 4 there is (Phase 42)

        // Down to nine, and no further.
        var current = again;
        for (var n = 0; n < 6; n++)
        {
            var moved = DocumentOutline.ChangeLevel(current, DocumentOutline.Of(current)[1], +1);
            if (moved == null) break;
            current = new TextDocument(moved) { Styles = Styles };
        }
        Assert.Equal(9, DocumentOutline.Of(current).Max(e => e.Level));
        Assert.Null(DocumentOutline.ChangeLevel(current, DocumentOutline.Of(current)[1], +1));
    }

    [Fact]
    public void ATableOfContentsIsOneCharacterThatSurvivesSaving()
    {
        var toc = new TocContent { Title = "In this guide", Levels = 2 };
        var document = new TextDocument(new[] { new Paragraph(new[] { Run.ForToc(toc) }), P("Heading 1", "Soil") }) { Styles = Styles };
        Assert.Equal(Run.ObjectReplacement + "\nSoil", document.GetText());

        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document), PageSetup.Default);
        var run = back.Paragraphs[0].Runs.Single();
        Assert.True(run.IsToc && run.IsObject);
        Assert.Equal(toc, run.Toc);
    }

    [Fact]
    public void ATitleIsNotPromotedOrDemoted()
    {
        var document = Garden();
        Assert.Null(DocumentOutline.ChangeLevel(document, DocumentOutline.Of(document)[0], +1));
    }
}

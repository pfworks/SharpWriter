using SharpWriter.Model;

namespace SharpWriter.Tests;

public class SectionTests
{
    private static readonly PageSetup Landscape = new() { Paper = PaperSize.A4, Orientation = PageOrientation.Landscape };

    private static SectionFormat Ending(SectionStart next = SectionStart.NextPage, PageSetup? setup = null, string header = "") =>
        new() { Setup = setup ?? PageSetup.Default, Header = new PageFurniture { Center = header }, Break = next };

    /// <summary>Paragraphs "a", "b", "c", "d" with a section ending after "b".</summary>
    private static TextDocument TwoSections(SectionStart next = SectionStart.NextPage)
    {
        var document = TextDocument.FromText("a\nb\nc\nd");
        document.SetSection(0, Ending(next, Landscape, "first"));   // ends at the last paragraph for now...
        var b = document.Paragraphs[1];
        var paragraphs = document.Paragraphs.ToList();
        paragraphs[1] = b.WithFormat(b.Format with { SectionEnd = Ending(next, Landscape, "first") });
        return new TextDocument(paragraphs) { FinalSection = new SectionFormat { Header = new PageFurniture { Center = "second" } } };
    }

    private static string Shape(TextDocument d) =>
        string.Join(" ", d.Sections().Select(s => $"[{s.FirstParagraph}-{s.LastParagraph}]"));

    [Fact]
    public void ADocumentWithNoBreaksIsOneSection()
    {
        var document = TextDocument.FromText("a\nb\nc");
        var section = Assert.Single(document.Sections());
        Assert.Equal((0, 2, SectionStart.NextPage), (section.FirstParagraph, section.LastParagraph, section.Start));
        Assert.Same(document.FinalSection, section.Format);
    }

    [Fact]
    public void AMarkWithASectionEndEndsASection()
    {
        var document = TwoSections(SectionStart.Continuous);
        Assert.Equal("[0-1] [2-3]", Shape(document));
        var sections = document.Sections();
        Assert.Equal(Landscape, sections[0].Setup);
        Assert.Equal("first", sections[0].Header.Center);
        Assert.Equal("second", sections[1].Header.Center);
        Assert.Equal(SectionStart.Continuous, sections[1].Start);   // the break says how the next begins
        Assert.Equal(1, document.SectionOf(3).Index);
    }

    [Fact]
    public void ALinkedHeaderIsThePreviousSectionsOwn()
    {
        var document = TwoSections();
        document.FinalSection = document.FinalSection with { HeaderLinked = true };
        Assert.Equal("first", document.Sections()[1].Header.Center);
        Assert.Equal("second", document.FinalSection.Header.Center);   // kept, just not shown
    }

    [Fact]
    public void TheFirstSectionHasNothingToLinkTo()
    {
        var document = TextDocument.FromText("a");
        document.FinalSection = new SectionFormat { Header = new PageFurniture { Left = "own" }, HeaderLinked = true };
        Assert.Equal("own", document.Sections()[0].Header.Left);
    }

    [Fact]
    public void ABreakCannotEndInATableOrOnTheLastParagraph()
    {
        var document = TextDocument.FromText("before");
        document.Insert(document.Length, TableOperations.BuildTable(1, 1, 2));
        var paragraphs = document.Paragraphs
            .Select(p => p.WithFormat(p.Format with { SectionEnd = Ending() }))
            .ToList();
        var marked = new TextDocument(paragraphs);

        // Only the paragraph before the table can end a section.
        Assert.Equal(2, marked.Sections().Count);
        Assert.Equal(0, marked.Sections()[0].LastParagraph);
    }

    // ---- edits ----------------------------------------------------------

    [Fact]
    public void DeletingABreaksMarkDeletesTheBreak()
    {
        var document = TwoSections();
        var mark = document.StartOfParagraph(1) + 1;   // the mark after "b"
        var removed = document.Replace(mark, 1, DocumentFragment.Empty);

        Assert.Equal("a|bc|d", string.Join("|", document.Paragraphs.Select(p => p.Text)));
        Assert.Single(document.Sections());

        // And undo puts it back, with its properties.
        document.Replace(mark, 0, removed);
        Assert.Equal("[0-1] [2-3]", Shape(document));
        Assert.Equal(Landscape, document.Sections()[0].Setup);
    }

    [Fact]
    public void EnterInsideABreaksParagraphLeavesTheBreakAtItsEnd()
    {
        var document = TwoSections();
        var b = document.StartOfParagraph(1);
        document.Replace(b, 0, DocumentFragment.ParagraphBreak(document.ParagraphFormatAt(b)));

        Assert.Equal("a||b|c|d", string.Join("|", document.Paragraphs.Select(p => p.Text)));
        Assert.Equal("[0-2] [3-4]", Shape(document));
    }

    [Fact]
    public void PastingLinesIntoABreaksParagraphDoesNotCopyTheBreak()
    {
        var document = TwoSections();
        var b = document.StartOfParagraph(1);
        document.Replace(b, 0, DocumentFragment.FromText("x\ny\n", paragraphFormat: document.ParagraphFormatAt(b)));
        Assert.Equal(2, document.Sections().Count);
        Assert.Equal("b", document.Paragraphs[document.Sections()[0].LastParagraph].Text);
    }

    [Fact]
    public void ABreakInsertedAsAFragmentSplitsTheSectionAndUndoes()
    {
        var document = TextDocument.FromText("one\ntwo");
        var at = document.StartOfParagraph(1);   // the start of "two"
        var format = document.ParagraphFormatAt(at);
        var fragment = new DocumentFragment(new[]
        {
            new Paragraph(Array.Empty<Run>(), format with { SectionEnd = Ending() }),
            new Paragraph(Array.Empty<Run>(), format),
        });

        var removed = document.Replace(at, 0, fragment);
        Assert.Equal("one||two", string.Join("|", document.Paragraphs.Select(p => p.Text)));
        Assert.Equal("[0-1] [2-2]", Shape(document));

        document.Replace(at, fragment.Length, removed);
        Assert.Single(document.Sections());
        Assert.Equal("one|two", string.Join("|", document.Paragraphs.Select(p => p.Text)));
    }

    [Fact]
    public void SettingASectionChangesOnlyIt()
    {
        var document = TwoSections();
        document.SetSection(0, document.Sections()[0].Format with { Setup = PageSetup.Default });
        document.SetSection(1, document.FinalSection with { Setup = Landscape });
        Assert.Equal(PageSetup.Default, document.Sections()[0].Setup);
        Assert.Equal(Landscape, document.PageSetup);
    }

    // ---- the file --------------------------------------------------------

    [Fact]
    public void SectionsAndPageSetupSurviveTheFile()
    {
        var document = TwoSections(SectionStart.Continuous);
        document.FinalSection = document.FinalSection with { FooterLinked = true, Setup = Landscape with { MarginLeft = 54 } };

        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal("[0-1] [2-3]", Shape(back));
        Assert.Equal(document.Sections()[0].Format, back.Sections()[0].Format);
        Assert.Equal(document.FinalSection, back.FinalSection);
    }

    [Fact]
    public void ColumnsShareTheTextWidthLessTheGaps()
    {
        var setup = PageSetup.Default with { Columns = 3, ColumnSpacing = 18 };
        Assert.Equal((468 - 2 * 18) / 3.0, setup.ColumnWidth, 6);
        Assert.Equal(468, PageSetup.Default.ColumnWidth, 6);   // one column is the whole width
    }

    [Theory]
    [InlineData(0, 1)]       // at least one
    [InlineData(4, 4)]
    [InlineData(20, 9)]      // never more than nine, even where thirteen would fit
    public void ColumnsAreHeldToWhatFits(int asked, int kept) =>
        Assert.Equal(kept, (PageSetup.Default with { Columns = asked, ColumnSpacing = 0 }).Sanitized().Columns);

    [Fact]
    public void AndNoneNarrowerThanHalfAnInch()
    {
        // 468pt of text with 72pt gaps: (468 + 72) / (36 + 72) = 5 columns at most.
        var setup = (PageSetup.Default with { Columns = 9, ColumnSpacing = 72 }).Sanitized();
        Assert.Equal(5, setup.Columns);
        Assert.True(setup.ColumnWidth >= PageSetup.MinimumColumnWidth);
    }

    [Fact]
    public void ColumnsSurviveTheFile()
    {
        var document = TextDocument.FromText("a\nb");
        document.PageSetup = PageSetup.Default with { Columns = 3, ColumnSpacing = 24 };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal((3, 24.0), (back.PageSetup.Columns, back.PageSetup.ColumnSpacing));
    }

    [Fact]
    public void AnOlderFileTakesTheDefaultPage()
    {
        const string old = """{ "Version": 1, "Paragraphs": [ { "Runs": [ { "Text": "hi" } ] } ] }""";
        Assert.Equal(Landscape, DocumentFile.Deserialize(old, Landscape).PageSetup);
        Assert.Equal(PageSetup.Default, DocumentFile.Deserialize(old).PageSetup);
    }
}

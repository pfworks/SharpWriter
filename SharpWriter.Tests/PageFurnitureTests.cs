using SharpWriter.Model;

namespace SharpWriter.Tests;

public class PageFurnitureTests
{
    private static readonly PageFieldContext Context =
        new(Page: 3, PageCount: 7, DocumentName: "Report.swdoc",
            Now: new DateTime(2026, 9, 27, 14, 30, 0));

    // ========================================
    // Field expansion
    // ========================================

    [Fact]
    public void PageAndTotalExpand()
    {
        Assert.Equal("3", PageFields.Expand("{page}", Context));
        Assert.Equal("7", PageFields.Expand("{pages}", Context));
        Assert.Equal("Page 3 of 7", PageFields.Expand("Page {page} of {pages}", Context));
    }

    [Fact]
    public void DocumentNameExpands()
        => Assert.Equal("Report.swdoc", PageFields.Expand("{name}", Context));

    [Fact]
    public void FieldNamesAreCaseInsensitive()
        => Assert.Equal("3", PageFields.Expand("{PAGE}", Context));

    [Fact]
    public void TextWithNoFieldsIsUnchanged()
        => Assert.Equal("Quarterly report", PageFields.Expand("Quarterly report", Context));

    [Fact]
    public void UnknownBracesAreLeftAlone()
    {
        // Text that merely contains braces must not be mangled.
        Assert.Equal("a {thing} b", PageFields.Expand("a {thing} b", Context));
    }

    [Fact]
    public void AnUnclosedBraceIsLeftAlone()
        => Assert.Equal("open { brace", PageFields.Expand("open { brace", Context));

    [Fact]
    public void SurroundingTextIsPreserved()
        => Assert.Equal("-- 3 --", PageFields.Expand("-- {page} --", Context));

    [Fact]
    public void EmptyTemplateExpandsToEmpty()
        => Assert.Equal("", PageFields.Expand("", Context));

    [Fact]
    public void VariesByPageDetectsPageFields()
    {
        Assert.True(PageFields.VariesByPage("Page {page}"));
        Assert.True(PageFields.VariesByPage("{pages}"));
        Assert.False(PageFields.VariesByPage("Confidential"));
        Assert.False(PageFields.VariesByPage("{date}"));
    }

    // ========================================
    // Visibility
    // ========================================

    [Fact]
    public void AnEmptyFurnitureAppearsNowhere()
    {
        Assert.True(PageFurniture.Empty.IsEmpty);
        Assert.False(PageFurniture.Empty.AppearsOn(1));
        Assert.False(PageFurniture.Empty.AppearsOn(5));
    }

    [Fact]
    public void ContentInAnySlotCountsAsNonEmpty()
    {
        Assert.False((PageFurniture.Empty with { Left = "x" }).IsEmpty);
        Assert.False((PageFurniture.Empty with { Center = "x" }).IsEmpty);
        Assert.False((PageFurniture.Empty with { Right = "x" }).IsEmpty);
    }

    [Fact]
    public void SuppressingTheFirstPageSkipsOnlyThatPage()
    {
        var furniture = PageFurniture.Empty with { Center = "{page}", ShowOnFirstPage = false };

        Assert.False(furniture.AppearsOn(1));
        Assert.True(furniture.AppearsOn(2));
    }

    [Fact]
    public void ShowingOnTheFirstPageIsTheDefault()
    {
        var furniture = PageFurniture.Empty with { Center = "{page}" };
        Assert.True(furniture.AppearsOn(1));
    }

    // ========================================
    // Persistence
    // ========================================

    [Fact]
    public void HeaderAndFooterRoundTrip()
    {
        var doc = TextDocument.FromText("body");
        doc.Header = PageFurniture.Empty with
        {
            Left = "Quarterly",
            Right = "{date}",
            ShowOnFirstPage = false,
        };
        doc.Footer = PageFurniture.Empty with
        {
            Center = "Page {page} of {pages}",
            Format = CharacterFormat.Default with { FontSize = 8, Italic = true },
        };

        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(doc));

        Assert.Equal("Quarterly", reloaded.Header.Left);
        Assert.Equal("{date}", reloaded.Header.Right);
        Assert.False(reloaded.Header.ShowOnFirstPage);

        Assert.Equal("Page {page} of {pages}", reloaded.Footer.Center);
        Assert.Equal(8, reloaded.Footer.Format.FontSize);
        Assert.True(reloaded.Footer.Format.Italic);
    }

    [Fact]
    public void ADocumentWithNoFurnitureRoundTripsEmpty()
    {
        var reloaded = DocumentFile.Deserialize(
            DocumentFile.Serialize(TextDocument.FromText("body")));

        Assert.True(reloaded.Header.IsEmpty);
        Assert.True(reloaded.Footer.IsEmpty);
    }

    [Fact]
    public void AFileWrittenBeforeFurnitureExistedStillLoads()
    {
        const string legacy = """
        {
          "Version": 1,
          "Paragraphs": [ { "Runs": [ { "Text": "hello" } ] } ]
        }
        """;

        var doc = DocumentFile.Deserialize(legacy);

        Assert.Equal("hello", doc.GetText());
        Assert.True(doc.Header.IsEmpty);
        Assert.True(doc.Footer.IsEmpty);
    }

    [Fact]
    public void FurnitureIsNotPartOfTheDocumentText()
    {
        var doc = TextDocument.FromText("body");
        doc.Header = PageFurniture.Empty with { Center = "a header" };

        // It must stay out of the flow, or Find and the word counter would see it.
        Assert.Equal("body", doc.GetText());
        Assert.DoesNotContain("header", doc.GetText());
    }
}

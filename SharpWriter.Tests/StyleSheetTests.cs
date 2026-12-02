using SharpWriter.Model;

namespace SharpWriter.Tests;

public class StyleSheetTests
{
    private static readonly StyleSheet Sheet = StyleSheet.CreateDefault();

    [Fact]
    public void DefaultSheetHasNormalAndHeadings()
    {
        Assert.True(Sheet.Contains("Normal"));
        Assert.True(Sheet.Contains("Heading 1"));
        Assert.True(Sheet.Contains("Heading 2"));
        Assert.True(Sheet.Contains("Heading 3"));
        Assert.True(Sheet.Contains("Quote"));
    }

    [Fact]
    public void NormalMatchesTheFormatNewTextIsCreatedWith()
    {
        // If these drift apart, every run in a fresh document looks directly
        // formatted relative to its own style, and Restamp will not let a style
        // change touch it.
        Assert.Equal(CharacterFormat.Default, Sheet.Get("Normal").Character);
    }

    [Fact]
    public void LookupIsCaseInsensitive()
        => Assert.Equal("Heading 1", Sheet.Get("heading 1").Name);

    [Fact]
    public void UnknownStyleFallsBackToNormalRatherThanThrowing()
        => Assert.Equal("Normal", Sheet.Get("Nonexistent").Name);

    [Fact]
    public void NullStyleFallsBackToNormal()
        => Assert.Equal("Normal", Sheet.Get(null).Name);

    [Fact]
    public void NormalIsListedFirstAndHeadingsInOutlineOrder()
    {
        var names = Sheet.Names.ToList();

        Assert.Equal("Normal", names[0]);
        Assert.True(names.IndexOf("Heading 1") < names.IndexOf("Heading 2"));
        Assert.True(names.IndexOf("Heading 2") < names.IndexOf("Heading 3"));
    }

    [Fact]
    public void HeadingsCarryOutlineLevelsAndBodyTextDoesNot()
    {
        Assert.Equal(1, Sheet.Get("Heading 1").OutlineLevel);
        Assert.Equal(3, Sheet.Get("Heading 3").OutlineLevel);
        Assert.Equal(0, Sheet.Get("Normal").OutlineLevel);
        Assert.True(Sheet.Get("Heading 1").IsHeading);
        Assert.False(Sheet.Get("Normal").IsHeading);
    }

    [Fact]
    public void HeadingsAreFollowedByBodyText()
        => Assert.Equal("Normal", Sheet.Get("Heading 1").NextStyle);

    // ========================================
    // Applying a style
    // ========================================

    [Fact]
    public void ApplyingAStyleStampsItsFormatting()
    {
        var doc = TextDocument.FromText("A heading\nSome body text");
        doc.ApplyStyle(0, 0, doc.Styles.Get("Heading 1"));

        Assert.Equal("Heading 1", doc.Paragraphs[0].Format.StyleName);
        Assert.True(doc.Paragraphs[0].Runs[0].Format.Bold);
        Assert.Equal(20, doc.Paragraphs[0].Runs[0].Format.FontSize);

        // The second paragraph is untouched.
        Assert.Equal("Normal", doc.Paragraphs[1].Format.StyleName);
    }

    [Fact]
    public void ApplyingAStyleAcrossARangeCoversEveryParagraph()
    {
        var doc = TextDocument.FromText("one\ntwo\nthree");
        doc.ApplyStyle(1, 6, doc.Styles.Get("Heading 2"));

        Assert.Equal("Heading 2", doc.Paragraphs[0].Format.StyleName);
        Assert.Equal("Heading 2", doc.Paragraphs[1].Format.StyleName);
        Assert.Equal("Normal", doc.Paragraphs[2].Format.StyleName);
    }

    [Fact]
    public void ApplyingAStyleKeepsListMembership()
    {
        var doc = TextDocument.FromText("an item");
        doc.MapParagraphFormat(0, 0, f => f with { List = ListKind.Bullet, ListLevel = 1 });
        doc.ApplyStyle(0, 0, doc.Styles.Get("Heading 1"));

        // Being in a list is the user's choice, not the style's.
        Assert.Equal(ListKind.Bullet, doc.Paragraphs[0].Format.List);
        Assert.Equal(1, doc.Paragraphs[0].Format.ListLevel);
    }

    [Fact]
    public void DirectFormattingSurvivesApplyingAStyle()
    {
        var doc = TextDocument.FromText("normal italic");
        doc.MapCharacterFormat(7, 6, f => f.WithItalic(true));   // "italic"
        doc.ApplyStyle(0, 0, doc.Styles.Get("Heading 1"));

        var runs = doc.Paragraphs[0].Runs;
        Assert.Contains(runs, r => r.Format.Italic);
        Assert.All(runs, r => Assert.True(r.Format.Bold));       // the style's own bold
    }

    // ========================================
    // Editing a style
    // ========================================

    [Fact]
    public void EditingAStyleRestampsEveryParagraphUsingIt()
    {
        var doc = TextDocument.FromText("first\nsecond\nbody");
        doc.ApplyStyle(0, 0, doc.Styles.Get("Heading 1"));
        doc.ApplyStyle(6, 0, doc.Styles.Get("Heading 1"));

        var bigger = doc.Styles.Get("Heading 1") with
        {
            Character = doc.Styles.Get("Heading 1").Character with { FontSize = 40 },
        };
        doc.UpdateStyle(bigger);

        Assert.Equal(40, doc.Paragraphs[0].Runs[0].Format.FontSize);
        Assert.Equal(40, doc.Paragraphs[1].Runs[0].Format.FontSize);

        // Body text is untouched.
        Assert.NotEqual(40, doc.Paragraphs[2].Runs[0].Format.FontSize);
    }

    [Fact]
    public void EditingAStyleKeepsDirectFormattingInsideIt()
    {
        var doc = TextDocument.FromText("heading with italic");
        doc.ApplyStyle(0, 0, doc.Styles.Get("Heading 1"));
        doc.MapCharacterFormat(13, 6, f => f.WithItalic(true));   // "italic"

        var recoloured = doc.Styles.Get("Heading 1") with
        {
            Character = doc.Styles.Get("Heading 1").Character with { Foreground = "#B00020" },
        };
        doc.UpdateStyle(recoloured);

        // The style's new colour reaches every run...
        Assert.All(doc.Paragraphs[0].Runs, r => Assert.Equal("#B00020", r.Format.Foreground));
        // ...without flattening the one word the user italicised.
        Assert.Contains(doc.Paragraphs[0].Runs, r => r.Format.Italic);
    }

    [Fact]
    public void WithReplacesAStyleRatherThanDuplicatingIt()
    {
        var updated = Sheet.Get("Quote") with { OutlineLevel = 9 };
        var sheet = Sheet.With(updated);

        Assert.Equal(Sheet.Styles.Count, sheet.Styles.Count);
        Assert.Equal(9, sheet.Get("Quote").OutlineLevel);
    }

    [Fact]
    public void ASheetAlwaysHasNormalEvenIfOmitted()
    {
        var sheet = new StyleSheet(new[] { new ParagraphStyle { Name = "Only" } });
        Assert.True(sheet.Contains("Normal"));
    }

    [Fact]
    public void StyleAtReportsTheStyleInForce()
    {
        var doc = TextDocument.FromText("heading\nbody");
        doc.ApplyStyle(0, 0, doc.Styles.Get("Heading 2"));

        Assert.Equal("Heading 2", doc.StyleAt(3).Name);
        Assert.Equal("Normal", doc.StyleAt(10).Name);
    }
}

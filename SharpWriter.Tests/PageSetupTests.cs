using SharpWriter.Model;

namespace SharpWriter.Tests;

public class PageSetupTests
{
    [Fact]
    public void DefaultIsLetterPortraitWithOneInchMargins()
    {
        var setup = PageSetup.Default;

        Assert.Equal("Letter", setup.Paper.Name);
        Assert.Equal(PageOrientation.Portrait, setup.Orientation);
        Assert.Equal(612, setup.PageWidth);
        Assert.Equal(792, setup.PageHeight);
        Assert.Equal(72, setup.MarginLeft);
    }

    [Fact]
    public void LandscapeSwapsTheDimensions()
    {
        var portrait = PageSetup.Default;
        var landscape = portrait with { Orientation = PageOrientation.Landscape };

        Assert.Equal(portrait.PageHeight, landscape.PageWidth);
        Assert.Equal(portrait.PageWidth, landscape.PageHeight);
    }

    [Fact]
    public void ContentAreaIsThePageLessItsMargins()
    {
        var setup = PageSetup.Default;

        Assert.Equal(612 - 144, setup.ContentWidth);    // 6.5 in
        Assert.Equal(792 - 144, setup.ContentHeight);   // 9 in
    }

    [Fact]
    public void ContentAreaInInchesMatchesLetterExpectations()
    {
        var setup = PageSetup.Default;

        Assert.Equal(6.5, PageSetup.PointsToInches(setup.ContentWidth), 3);
        Assert.Equal(9.0, PageSetup.PointsToInches(setup.ContentHeight), 3);
    }

    [Fact]
    public void MarginsThatWouldSwallowThePageAreClamped()
    {
        // Left unchecked this leaves no room for text, and pagination would
        // hunt forever for a line that fits.
        var absurd = (PageSetup.Default with
        {
            MarginLeft = 500,
            MarginRight = 500,
            MarginTop = 600,
            MarginBottom = 600,
        }).Sanitized();

        Assert.True(absurd.ContentWidth > 0);
        Assert.True(absurd.ContentHeight > 0);
        Assert.True(absurd.MarginLeft <= absurd.PageWidth * 0.45);
        Assert.True(absurd.MarginTop <= absurd.PageHeight * 0.45);
    }

    [Fact]
    public void NegativeMarginsAreClampedToZero()
    {
        var setup = (PageSetup.Default with { MarginLeft = -50 }).Sanitized();
        Assert.Equal(0, setup.MarginLeft);
    }

    [Fact]
    public void SaneMarginsAreLeftAlone()
    {
        var original = PageSetup.Default with { MarginLeft = 36, MarginTop = 54 };
        var sanitized = original.Sanitized();

        Assert.Equal(36, sanitized.MarginLeft);
        Assert.Equal(54, sanitized.MarginTop);
    }

    [Theory]
    [InlineData("Letter", 612, 792)]
    [InlineData("A4", 595.28, 841.89)]
    [InlineData("Legal", 612, 1008)]
    [InlineData("letter", 612, 792)]       // lookup is case-insensitive
    [InlineData("Nonexistent", 612, 792)]  // unknown names fall back to Letter
    public void PaperLookupByName(string name, double width, double height)
    {
        var paper = PaperSize.ByName(name);
        Assert.Equal(width, paper.Width, 2);
        Assert.Equal(height, paper.Height, 2);
    }

    [Fact]
    public void PointAndInchConversionsRoundTrip()
    {
        Assert.Equal(72, PageSetup.InchesToPoints(1));
        Assert.Equal(1, PageSetup.PointsToInches(72));
        Assert.Equal(2.5, PageSetup.PointsToInches(PageSetup.InchesToPoints(2.5)), 6);
    }

    [Fact]
    public void PointsToDipsMatchesNinetySixOverSeventyTwo()
    {
        // The editor renders in DIPs but stores points; a wrong factor here is
        // what made 12pt text draw at 9pt.
        Assert.Equal(96.0 / 72.0, PageSetup.PointsToDips, 9);
        Assert.Equal(16, 12 * PageSetup.PointsToDips, 9);
    }
}

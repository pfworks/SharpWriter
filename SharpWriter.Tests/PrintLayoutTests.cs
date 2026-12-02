using SharpWriter.TextMode;

namespace SharpWriter.Tests;

/// <summary>Which pages print, how they share sheets, and where each is drawn.</summary>
public class PrintLayoutTests
{
    // Letter, in hundredths of an inch, with a quarter-inch the printer cannot reach all round.
    private static readonly (double, double) Letter = (850, 1100);
    private static readonly SheetRect LetterPrintable = new(25, 25, 800, 1050);

    [Fact]
    public void OddAndEvenPagesComeFromTheRange()
    {
        Assert.Equal(new[] { 2, 3, 4, 5 }, PrintLayout.PagesToPrint(2, 5, PrintPageSet.All));
        Assert.Equal(new[] { 3, 5 }, PrintLayout.PagesToPrint(2, 5, PrintPageSet.Odd));
        Assert.Equal(new[] { 2, 4 }, PrintLayout.PagesToPrint(2, 5, PrintPageSet.Even));
        Assert.Empty(PrintLayout.PagesToPrint(1, 1, PrintPageSet.Even));
    }

    [Fact]
    public void PagesShareSheetsInOrder()
    {
        var sheets = PrintLayout.Sheets(new[] { 1, 2, 3, 4, 5 }, 2);
        Assert.Equal(new[] { new[] { 1, 2 }, new[] { 3, 4 }, new[] { 5 } }, sheets.Select(s => s.ToArray()));
        Assert.Equal(5, PrintLayout.Sheets(new[] { 1, 2, 3, 4, 5 }, 1).Count);
    }

    [Fact]
    public void TwoOrSixToASheetTurnTheSheet()
    {
        Assert.True(PrintLayout.SheetLandscape(pageLandscape: false, 2));
        Assert.False(PrintLayout.SheetLandscape(pageLandscape: true, 2));
        Assert.True(PrintLayout.SheetLandscape(pageLandscape: false, 6));
        Assert.False(PrintLayout.SheetLandscape(pageLandscape: false, 4));
        Assert.False(PrintLayout.SheetLandscape(pageLandscape: false, 1));
        Assert.Equal((2, 1), PrintLayout.Grid(2, sheetLandscape: true));
        Assert.Equal((3, 2), PrintLayout.Grid(6, sheetLandscape: true));
        Assert.Equal((2, 2), PrintLayout.Grid(4, sheetLandscape: false));
    }

    [Fact]
    public void ActualSizeLandsAPageExactlyOnPaperItsOwnSize()
    {
        var place = PrintLayout.Place(new[] { Letter }, Letter, LetterPrintable, PrintScale.ActualSize, 100, 1).Single();
        Assert.Equal(new SheetRect(0, 0, 850, 1100), place);
    }

    [Fact]
    public void ActualSizeCentresAPageOnOtherPaper()
    {
        // An A4 page (827 x 1169) on Letter: the same size, centred, a little off the top and bottom.
        var place = PrintLayout.Place(new[] { (827.0, 1169.0) }, Letter, LetterPrintable, PrintScale.ActualSize, 100, 1).Single();
        Assert.Equal(827, place.Width, 3);
        Assert.Equal(1169, place.Height, 3);
        Assert.Equal((850 - 827) / 2.0, place.X, 3);
        Assert.Equal((1100 - 1169) / 2.0, place.Y, 3);
    }

    [Fact]
    public void FittingKeepsTheShapeInsideThePrintableArea()
    {
        var place = PrintLayout.Place(new[] { Letter }, Letter, LetterPrintable, PrintScale.FitToPrintableArea, 100, 1).Single();
        Assert.True(place.X >= 25 && place.Y >= 25 && place.Right <= 825.0001 && place.Bottom <= 1075.0001, $"{place}");
        Assert.Equal(850 / 1100.0, place.Width / place.Height, 6);
        Assert.Equal(800, place.Width, 3);   // 800/850 is tighter than 1050/1100
        Assert.Equal(425, place.X + place.Width / 2, 3);
        Assert.Equal(550, place.Y + place.Height / 2, 3);
    }

    [Fact]
    public void ACustomScaleIsCentredAndClamped()
    {
        var half = PrintLayout.Place(new[] { Letter }, Letter, LetterPrintable, PrintScale.Custom, 50, 1).Single();
        Assert.Equal(new SheetRect(212.5, 275, 425, 550), half);

        var tiny = PrintLayout.Place(new[] { Letter }, Letter, LetterPrintable, PrintScale.Custom, 1, 1).Single();
        Assert.Equal(85, tiny.Width, 3);   // no smaller than 10%
    }

    [Fact]
    public void TwoPortraitPagesSitSideBySideOnALandscapeSheet()
    {
        var sheet = (1100.0, 850.0);
        var printable = new SheetRect(25, 25, 1050, 800);
        var places = PrintLayout.Place(new[] { Letter, Letter }, sheet, printable, PrintScale.ActualSize, 100, 2);

        Assert.Equal(2, places.Count);
        Assert.True(places[0].Right <= places[1].X, "left page then right page");
        Assert.Equal(places[0].Y, places[1].Y, 6);
        foreach (var place in places)
        {
            Assert.Equal(850 / 1100.0, place.Width / place.Height, 6);
            Assert.True(place.X >= 25 && place.Right <= 1075.0001 && place.Y >= 25 && place.Bottom <= 825.0001, $"{place}");
        }
        Assert.True(places[1].X - places[0].Right >= PrintLayout.Gutter - 0.0001);
    }

    [Fact]
    public void FourToASheetFillAcrossThenDown()
    {
        var places = PrintLayout.Place(new[] { Letter, Letter, Letter }, Letter, LetterPrintable, PrintScale.ActualSize, 100, 4);
        Assert.Equal(3, places.Count);   // a short last sheet places only what it has
        Assert.True(places[1].X > places[0].X && places[1].Y == places[0].Y);
        Assert.True(places[2].Y > places[0].Y && places[2].X == places[0].X);
    }

    [Fact]
    public void ADisabledRadioGroupKeepsItsChoiceAgainstTheUser()
    {
        var box = new TextDialog("t", 40, 10);
        var group = box.Add(new TextRadioGroup(new[] { "_One", "_Two" }) { Across = true });
        group.Enabled = false;

        Assert.False(group.Focusable);
        Assert.False(group.Key(DialogKey.Right));
        Assert.False(group.SelectByKey('T'));
        group.Click(12, 0);
        Assert.Equal(0, group.Selected);

        group.Select(1);   // the program still can
        Assert.Equal(1, group.Selected);
    }
}

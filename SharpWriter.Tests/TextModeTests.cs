using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter.Tests;

public class TextModeTests
{
    private static readonly TextModePalette Colour = new()
    {
        Background = TextModePalette.Cga[1], Normal = TextModePalette.Cga[7],
        Bright = TextModePalette.Cga[15], Italic = TextModePalette.Cga[11],
    };

    private static readonly TextModePalette Mono = new()
    {
        Monochrome = true, Background = "#1A1000", Normal = "#C88400", Bright = "#FFC34D",
    };

    // ========================================
    // The sixteen colours
    // ========================================

    [Theory]
    [InlineData("#000000", 0)]
    [InlineData("#FFFFFF", 15)]
    [InlineData("#D02020", 4)]    // a document red is CGA red
    [InlineData("#FF6060", 12)]   // a light red is CGA light red
    [InlineData("#0000AA", 1)]
    [InlineData("#205020", 2)]    // a dark green stays green, not grey
    [InlineData("#996633", 6)]    // brown is a colour of its own
    [InlineData("#666666", 8)]    // a darker grey is dark grey
    [InlineData("#C0C0C0", 7)]
    [InlineData("#3060C0", 1)]    // a document blue is blue
    [InlineData("#FFFF00", 14)]   // yellow
    public void AnyColourHasANearestOfTheSixteen(string hex, int expected) =>
        Assert.Equal(expected, TextModePalette.Nearest(hex));

    [Fact]
    public void BoldIsTheBrightAttribute()
    {
        var (fg, bg, underline) = Colour.AttributeFor("", "", bold: true, italic: false, underline: false);
        Assert.Equal(Colour.Bright, fg);
        Assert.Null(bg);
        Assert.False(underline);
    }

    [Fact]
    public void ItalicIsAColourOfItsOwn() =>
        Assert.Equal(Colour.Italic, Colour.AttributeFor("", "", false, italic: true, false).Foreground);

    [Fact]
    public void BoldSetsTheIntensityBitOfADocumentColour()
    {
        // Red, bold: the hardware's own bright red, not the palette's white.
        var (fg, _, _) = Colour.AttributeFor("#C02020", "", bold: true, false, false);
        Assert.Equal(TextModePalette.Cga[12], fg);
    }

    [Fact]
    public void AHighlightIsABackgroundOfTheFirstEight()
    {
        // Yellow highlight: CGA backgrounds had no intensity bit, so brown.
        var (_, bg, _) = Colour.AttributeFor("", "#FFFF00", false, false, false);
        Assert.Equal(TextModePalette.Cga[6], bg);
    }

    [Fact]
    public void AMonochromeScreenIgnoresColourAndUnderlinesItalic()
    {
        var (fg, bg, underline) = Mono.AttributeFor("#C02020", "", bold: false, italic: true, underline: false);
        Assert.Equal(Mono.Normal, fg);
        Assert.Null(bg);
        Assert.True(underline);
    }

    [Fact]
    public void AMonochromeHighlightIsReverseVideo()
    {
        var (fg, bg, _) = Mono.AttributeFor("", "#FFFF00", false, false, false);
        Assert.Equal(Mono.Background, fg);
        Assert.Equal(Mono.Normal, bg);
    }

    // ========================================
    // The grid
    // ========================================

    [Theory]
    [InlineData(468, 65)]     // Letter at 1-inch margins
    [InlineData(432, 60)]     // A4-ish
    [InlineData(10000, 78)]   // never wider than an 80-column screen allows
    [InlineData(50, 20)]
    public void TheLineLengthIsTenCellsToTheInch(double points, int columns) =>
        Assert.Equal(columns, TextModeProjection.ColumnsFor(points));

    [Fact]
    public void APageOfNineInchesHoldsFiftyFourLines() =>
        Assert.Equal(54, TextModeProjection.LinesFor(648));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(6, 0)]       // Normal's space after: not a blank line
    [InlineData(10, 12)]
    [InlineData(14, 12)]     // a heading's space before: one line
    [InlineData(24, 24)]
    public void VerticalSpaceIsWholeLines(double points, double expected) =>
        Assert.Equal(expected, TextModeProjection.Lines(points));

    [Fact]
    public void IndentsAreWholeCells() =>
        Assert.Equal(36, TextModeProjection.Cells(36), 6);   // half an inch is five cells

    [Theory]
    [InlineData(1.0, 1)]
    [InlineData(1.5, 1)]
    [InlineData(2.0, 2)]
    public void OnlySingleAndDoubleSpacingExist(double spacing, double expected) =>
        Assert.Equal(expected, TextModeProjection.Spacing(spacing));

    // ========================================
    // The projection
    // ========================================

    private static IReadOnlyList<Paragraph> Project(TextDocument doc) =>
        TextModeProjection.Project(doc.Paragraphs, Colour, "Consolas", 11, 468);

    [Fact]
    public void TheProjectionHasTheSameTextAtTheSameOffsets()
    {
        var doc = new TextDocument(new[]
        {
            new Paragraph(new[]
            {
                new Run("Plain ", CharacterFormat.Default),
                new Run("bold", CharacterFormat.Default with { Bold = true, FontSize = 20 }),
                new Run(" and a font", CharacterFormat.Default with { FontFamily = "Georgia" }),
            }, new ParagraphFormat()),
            new Paragraph("second", CharacterFormat.Default, new ParagraphFormat()),
        });

        var projected = Project(doc);

        Assert.Equal(doc.Paragraphs.Select(p => p.Text), projected.Select(p => p.Text));
        Assert.Equal(doc.Paragraphs.Select(p => p.Length), projected.Select(p => p.Length));
    }

    [Fact]
    public void EveryRunTakesTheGridFontAndLosesWeightAndSlant()
    {
        var doc = new TextDocument(new[]
        {
            new Paragraph(new[]
            {
                new Run("big bold", CharacterFormat.Default with { Bold = true, Italic = true, FontSize = 30, FontFamily = "Georgia" }),
            }, new ParagraphFormat()),
        });

        var run = Project(doc)[0].Runs[0].Format;

        Assert.Equal("Consolas", run.FontFamily);
        Assert.Equal(11, run.FontSize);
        Assert.False(run.Bold);
        Assert.False(run.Italic);
        Assert.Equal(Colour.Bright, run.Foreground);   // the emphasis survives as colour
    }

    [Fact]
    public void JustifiedTextIsShownRagged()
    {
        var doc = new TextDocument(new[]
        {
            new Paragraph("x", CharacterFormat.Default, new ParagraphFormat { Alignment = ParagraphAlignment.Justify }),
        });

        Assert.Equal(ParagraphAlignment.Left, Project(doc)[0].Format.Alignment);
    }

    [Fact]
    public void AListItemsTotalIndentLandsOnTheGrid()
    {
        var doc = new TextDocument(new[]
        {
            new Paragraph("item", CharacterFormat.Default,
                new ParagraphFormat { List = ListKind.Bullet, ListLevel = 1, IndentLeft = 5 }),
        });

        var cells = Project(doc)[0].Format.EffectiveIndentLeft / TextModeProjection.CellWidth;
        Assert.Equal(Math.Round(cells), cells, 6);
    }

    [Fact]
    public void APictureStaysOneCharacterAndAlwaysInline()
    {
        var image = new ImageContent { Data = "", Format = "png", Width = 100, Height = 80, Wrap = ImageWrap.Left };
        var doc = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("a"), Run.ForImage(image), new Run("b") }, new ParagraphFormat()),
        });

        var projected = Project(doc)[0];
        Assert.Equal(3, projected.Length);
        Assert.Contains(projected.Runs, r => r.Image is { Wrap: ImageWrap.None });
    }

    [Fact]
    public void TableColumnsAreWholeCellsAndFitTheLine()
    {
        var table = new TableFormat { ColumnCount = 3, RowCount = 1 };
        var snapped = TextModeProjection.SnapTable(table, columns: 65);

        Assert.All(snapped.ColumnWidths, w =>
            Assert.Equal(Math.Round(w / TextModeProjection.CellWidth), w / TextModeProjection.CellWidth, 6));
        Assert.True(snapped.ColumnWidths.Sum() / TextModeProjection.CellWidth <= 64);
    }

    [Fact]
    public void ManyNarrowColumnsStillGetFourCellsEach()
    {
        var table = new TableFormat { ColumnCount = 30, RowCount = 1 };
        var snapped = TextModeProjection.SnapTable(table, columns: 65);

        Assert.All(snapped.ColumnWidths, w => Assert.True(w >= 4 * TextModeProjection.CellWidth - 1e-6));
    }
}

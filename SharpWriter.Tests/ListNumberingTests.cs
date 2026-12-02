using SharpWriter.Model;

namespace SharpWriter.Tests;

public class ListNumberingTests
{
    private static Paragraph Item(string text, ListKind kind, int level = 0) =>
        new(text, null, ParagraphFormat.Default with { List = kind, ListLevel = level });

    private static Paragraph Body(string text) => new(text);

    private static IReadOnlyList<string> Markers(params Paragraph[] paragraphs) =>
        ListNumbering.ComputeMarkers(paragraphs);

    [Fact]
    public void NonListParagraphsHaveNoMarker()
    {
        var markers = Markers(Body("one"), Body("two"));
        Assert.All(markers, m => Assert.Equal("", m));
    }

    [Fact]
    public void NumbersCountUp()
    {
        var markers = Markers(
            Item("a", ListKind.Number),
            Item("b", ListKind.Number),
            Item("c", ListKind.Number));

        Assert.Equal(new[] { "1.", "2.", "3." }, markers);
    }

    [Fact]
    public void BulletsUseTheSameGlyphThroughout()
    {
        var markers = Markers(
            Item("a", ListKind.Bullet),
            Item("b", ListKind.Bullet));

        Assert.Equal("•", markers[0]);
        Assert.Equal("•", markers[1]);
    }

    [Fact]
    public void BodyTextBetweenItemsRestartsNumbering()
    {
        var markers = Markers(
            Item("a", ListKind.Number),
            Item("b", ListKind.Number),
            Body("interruption"),
            Item("c", ListKind.Number));

        Assert.Equal(new[] { "1.", "2.", "", "1." }, markers);
    }

    [Fact]
    public void NestedLevelsNumberIndependently()
    {
        var markers = Markers(
            Item("one", ListKind.Number),
            Item("sub a", ListKind.Number, 1),
            Item("sub b", ListKind.Number, 1),
            Item("two", ListKind.Number));

        Assert.Equal(new[] { "1.", "a.", "b.", "2." }, markers);
    }

    [Fact]
    public void ReturningToATopLevelAbandonsTheNestedCount()
    {
        var markers = Markers(
            Item("one", ListKind.Number),
            Item("sub a", ListKind.Number, 1),
            Item("two", ListKind.Number),
            Item("sub a again", ListKind.Number, 1));

        Assert.Equal(new[] { "1.", "a.", "2.", "a." }, markers);
    }

    [Fact]
    public void ThirdLevelUsesRomanNumerals()
    {
        var markers = Markers(
            Item("one", ListKind.Number),
            Item("a", ListKind.Number, 1),
            Item("deep", ListKind.Number, 2),
            Item("deeper still", ListKind.Number, 2));

        Assert.Equal("i.", markers[2]);
        Assert.Equal("ii.", markers[3]);
    }

    [Fact]
    public void BulletLevelsUseDifferentGlyphs()
    {
        var markers = Markers(
            Item("a", ListKind.Bullet),
            Item("b", ListKind.Bullet, 1),
            Item("c", ListKind.Bullet, 2));

        Assert.Equal(3, markers.Distinct().Count());
    }

    [Fact]
    public void SwitchingFromBulletsToNumbersRestartsTheCount()
    {
        var markers = Markers(
            Item("a", ListKind.Bullet),
            Item("b", ListKind.Bullet),
            Item("c", ListKind.Number),
            Item("d", ListKind.Number));

        Assert.Equal("1.", markers[2]);
        Assert.Equal("2.", markers[3]);
    }

    [Fact]
    public void MixedNestingUnderBullets()
    {
        var markers = Markers(
            Item("bullet", ListKind.Bullet),
            Item("numbered under it", ListKind.Number, 1),
            Item("also numbered", ListKind.Number, 1));

        Assert.Equal("•", markers[0]);
        Assert.Equal("a.", markers[1]);
        Assert.Equal("b.", markers[2]);
    }

    // ========================================
    // Marker formatting
    // ========================================

    [Theory]
    [InlineData(1, "a")]
    [InlineData(2, "b")]
    [InlineData(26, "z")]
    [InlineData(27, "aa")]
    [InlineData(28, "ab")]
    [InlineData(0, "a")]     // degenerate input is clamped, not crashed
    public void AlphabeticMarkers(int value, string expected)
        => Assert.Equal(expected, ListNumbering.ToAlpha(value));

    [Theory]
    [InlineData(1, "i")]
    [InlineData(4, "iv")]
    [InlineData(9, "ix")]
    [InlineData(14, "xiv")]
    [InlineData(40, "xl")]
    [InlineData(1990, "mcmxc")]
    [InlineData(0, "i")]
    public void RomanMarkers(int value, string expected)
        => Assert.Equal(expected, ListNumbering.ToRoman(value));

    [Fact]
    public void IndentGrowsWithNestingDepth()
    {
        var top = ParagraphFormat.Default with { List = ListKind.Bullet, ListLevel = 0 };
        var nested = ParagraphFormat.Default with { List = ListKind.Bullet, ListLevel = 1 };
        var plain = ParagraphFormat.Default;

        Assert.Equal(0, plain.EffectiveIndentLeft);
        Assert.True(nested.EffectiveIndentLeft > top.EffectiveIndentLeft);
    }

    [Fact]
    public void ListIndentAddsToAnyDirectIndent()
    {
        var format = ParagraphFormat.Default with
        {
            IndentLeft = 36,
            List = ListKind.Bullet,
            ListLevel = 0,
        };

        Assert.Equal(36 + ParagraphFormat.ListIndentPerLevel, format.EffectiveIndentLeft);
    }
}

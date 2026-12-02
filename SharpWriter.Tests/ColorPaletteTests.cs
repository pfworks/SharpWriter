using SharpWriter;

namespace SharpWriter.Tests;

public class ColorPaletteTests
{
    [Fact]
    public void Palette_fills_whole_rows()
    {
        Assert.True(ColorPalette.Standard.Length > 0);
        Assert.Equal(0, ColorPalette.Standard.Length % ColorPalette.Columns);
    }

    [Fact]
    public void Every_swatch_is_a_valid_normalised_hex()
    {
        foreach (var swatch in ColorPalette.Standard)
        {
            Assert.Equal(swatch, ColorPalette.Normalize(swatch));
        }
    }

    [Fact]
    public void Swatches_are_distinct()
    {
        Assert.Equal(ColorPalette.Standard.Length, ColorPalette.Standard.Distinct().Count());
    }

    [Theory]
    [InlineData("#ff0000", "#FF0000")]
    [InlineData("FF0000", "#FF0000")]
    [InlineData("  #00ff00  ", "#00FF00")]
    [InlineData("f00", "#FF0000")]
    [InlineData("#abc", "#AABBCC")]
    public void Normalize_accepts_what_people_type(string input, string expected)
    {
        Assert.Equal(expected, ColorPalette.Normalize(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("#ff00")]
    [InlineData("#ff00000")]
    [InlineData("#gggggg")]
    [InlineData("red")]
    public void Normalize_rejects_anything_else(string? input)
    {
        Assert.Null(ColorPalette.Normalize(input));
        Assert.False(ColorPalette.IsValid(input));
    }

    [Fact]
    public void An_empty_foreground_means_automatic_not_black()
    {
        // The model stores "" for "follow the theme"; the picker must read that
        // as no colour rather than normalising it into one.
        Assert.Null(ColorPalette.Normalize(""));
    }

    [Theory]
    [InlineData("#000000", true)]
    [InlineData("#0000FF", true)]
    [InlineData("#980000", true)]
    [InlineData("#FFFFFF", false)]
    [InlineData("#FFFF00", false)]
    [InlineData("#CCCCCC", false)]
    public void IsDark_follows_perceived_luminance(string hex, bool dark)
    {
        // Yellow is bright despite being saturated, navy is dark despite being
        // saturated — which is the whole reason for weighting the channels.
        Assert.Equal(dark, ColorPalette.IsDark(hex));
    }

    [Fact]
    public void TryParse_splits_the_channels()
    {
        Assert.True(ColorPalette.TryParse("#4A86E8", out var r, out var g, out var b));
        Assert.Equal(0x4A, r);
        Assert.Equal(0x86, g);
        Assert.Equal(0xE8, b);
    }

    [Fact]
    public void TryParse_reports_failure_without_throwing()
    {
        Assert.False(ColorPalette.TryParse("nonsense", out var r, out var g, out var b));
        Assert.Equal(0, r + g + b);
    }
}

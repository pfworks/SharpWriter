using SharpWriter.TextMode;

namespace SharpWriter.Tests;

public class DisplayColoursTests
{
    private const string Amber = "#FFB000";

    [Fact]
    public void AFullColourScreenShowsTheColourAsItIs() =>
        Assert.Equal("#D02020", DisplayColourMap.Foreground("#D02020", DisplayColours.Full, Amber));

    [Theory]
    [InlineData("#D02020", "#AA0000")]   // red → CGA red
    [InlineData("#3060C0", "#0000AA")]   // a document blue → CGA blue
    [InlineData("#FFFF00", "#FFFF55")]   // yellow → CGA yellow
    public void ACgaScreenShowsTheNearestOfItsSixteen(string colour, string shown) =>
        Assert.Equal(shown, DisplayColourMap.Foreground(colour, DisplayColours.Cga, Amber));

    [Fact]
    public void APhosphorScreenShowsWhiteAtFullBrightness() =>
        Assert.Equal(Amber, DisplayColourMap.Foreground("#FFFFFF", DisplayColours.Monochrome, Amber));

    [Fact]
    public void AndBlackDimmedButStillReadable()
    {
        // 45% of amber, not invisible against the dark screen.
        Assert.Equal("#734F00", DisplayColourMap.Foreground("#000000", DisplayColours.Monochrome, Amber));
    }

    [Fact]
    public void AColourOnAPhosphorScreenIsOnlyBrighterOrDimmer()
    {
        var red = DisplayColourMap.Foreground("#FF0000", DisplayColours.Monochrome, Amber);
        var green = DisplayColourMap.Foreground("#00FF00", DisplayColours.Monochrome, Amber);

        // Green, being brighter to the eye, is the brighter amber...
        Assert.True(DisplayColourMap.Luminance(green) > DisplayColourMap.Luminance(red));

        // ...and both are amber: the same hue, so the same green-to-red ratio.
        static double Hue(string hex) =>
            int.Parse(hex[3..5], System.Globalization.NumberStyles.HexNumber) /
            (double)int.Parse(hex[1..3], System.Globalization.NumberStyles.HexNumber);

        Assert.Equal(Hue(Amber), Hue(red), 2);
        Assert.Equal(Hue(Amber), Hue(green), 2);
    }

    [Fact]
    public void APhosphorHighlightIsAFaintWashOfThePhosphor() =>
        Assert.Equal("#4DFFB000", DisplayColourMap.Highlight("#FFFF00", DisplayColours.Monochrome, Amber));

    [Fact]
    public void ACgaHighlightIsOneOfTheSixteen() =>
        Assert.Equal("#FFFF55", DisplayColourMap.Highlight("#FFFF00", DisplayColours.Cga, Amber));

    [Theory]
    [InlineData("#000000", 0)]
    [InlineData("#FFFFFF", 1)]
    public void LuminanceRunsFromNoneToFull(string hex, double expected) =>
        Assert.Equal(expected, DisplayColourMap.Luminance(hex), 6);

    // ---- Modern Dark's dark page ----

    [Theory]
    [InlineData("#000000", "#FFFFFF")]   // black text shows white
    [InlineData("#FFFFFF", "#000000")]
    [InlineData("#808080", "#7F7F7F")]   // mid grey stays mid grey
    [InlineData("#FF0000", "#FF0000")]   // pure red is at half lightness: unchanged
    public void ADarkPageTurnsLightnessOver(string colour, string shown) =>
        Assert.Equal(shown, DisplayColourMap.Foreground(colour, DisplayColours.Dark, Amber));

    [Fact]
    public void NavyTextBecomesALightBlueOfTheSameHue()
    {
        var shown = DisplayColourMap.Foreground("#1F3864", DisplayColours.Dark, Amber);   // Word's dark heading blue
        Assert.True(DisplayColourMap.Luminance(shown) > 0.6, shown);
        var (r, g, b) = (Convert.ToInt32(shown[1..3], 16), Convert.ToInt32(shown[3..5], 16), Convert.ToInt32(shown[5..7], 16));
        Assert.True(b > g && g > r, $"still blue: {shown}");
    }

    [Fact]
    public void ShadingAndBordersTurnToo()
    {
        Assert.True(DisplayColourMap.Luminance(DisplayColourMap.PageInk("#D9D9D9", DisplayColours.Dark)) < 0.2);   // light grey heading row
        Assert.Equal("#FFFFFF", DisplayColourMap.PageInk("#000000", DisplayColours.Dark));
        Assert.Equal("#D9D9D9", DisplayColourMap.PageInk("#D9D9D9", DisplayColours.Full));
    }

    [Fact]
    public void AHighlightKeepsItsColourAndTheTextOnItStaysDark()
    {
        Assert.Equal("#FFFF00", DisplayColourMap.Highlight("#FFFF00", DisplayColours.Dark, Amber));
        Assert.True(DisplayColourMap.OnLightHighlight("#FFFF00", DisplayColours.Dark));
        Assert.False(DisplayColourMap.OnLightHighlight("#000080", DisplayColours.Dark));   // a dark highlight: text turns light as usual
        Assert.False(DisplayColourMap.OnLightHighlight("#FFFF00", DisplayColours.Full));
        Assert.False(DisplayColourMap.OnLightHighlight(null, DisplayColours.Dark));
    }

    // ---- the few-colour machines (experimental themes) ----

    private static readonly string[] OneBit = { "#000000", "#FFFFFF" };
    private static readonly string[] Workbench = { "#0055AA", "#FFFFFF", "#000022", "#FF8800" };

    [Theory]
    [InlineData("#D02020", "#FF8800")]   // red text: orange is the nearest Workbench has
    [InlineData("#1F3864", "#0055AA")]   // navy: Workbench blue...
    [InlineData("#F0F0F0", "#FFFFFF")]
    public void AFewColourScreenShowsTheNearestItHas(string colour, string shown) =>
        Assert.Equal(shown, DisplayColourMap.NearestOf(colour, Workbench));

    [Fact]
    public void ButNeverTheColourBehindIt()
    {
        // ...and navy text on Workbench's blue page takes the next nearest instead of vanishing.
        Assert.NotEqual("#0055AA", DisplayColourMap.NearestOf("#1F3864", Workbench, avoid: "#0055AA"));

        // One bit: a yellow highlight would be white on the white page, so it is black,
        // and black text on it turns white: reverse video, as the Mac did it.
        var highlight = DisplayColourMap.NearestOf("#FFFF00", OneBit, avoid: "#FFFFFF");
        Assert.Equal("#000000", highlight);
        Assert.Equal("#FFFFFF", DisplayColourMap.NearestOf("#000000", OneBit, avoid: highlight));

        // An avoided colour written another way (alpha first, as Avalonia prints it) is still avoided.
        Assert.Equal("#FFFFFF", DisplayColourMap.NearestOf("#000000", OneBit, avoid: "#ff000000"));
    }

    [Fact]
    public void ExperimentalThemesAreLabelledAndSelfConsistent()
    {
        var experimental = ThemeCatalog.All.Values.Where(t => t.Experimental).Select(t => t.Id).OrderBy(i => i).ToArray();
        Assert.Equal(new[] { "amiga", "atari", "mac", "next" }, experimental);

        foreach (var theme in ThemeCatalog.All.Values.Where(t => t.Experimental))
        {
            Assert.Contains("(Beta)", theme.Label);
            Assert.Equal(DisplayColours.Limited, theme.Colours);
            Assert.NotNull(theme.ScreenColours);
            Assert.Contains(theme.EditorBg, theme.ScreenColours!);   // the page is one of the machine's own
            Assert.Contains(theme.EditorFg, theme.ScreenColours!);
        }
        Assert.Equal("amiga", Preferences.FromJson("{\"Theme\":\"amiga\"}").Theme);
    }

    // ---- choosing the theme ----

    [Fact]
    public void MatchWindowsIsModernOrModernDark()
    {
        Assert.Equal("modern-dark", ThemeCatalog.Resolve(ThemeCatalog.MatchSystem, systemDark: true).Id);
        Assert.Equal("modern", ThemeCatalog.Resolve(ThemeCatalog.MatchSystem, systemDark: false).Id);
        Assert.Equal("amber", ThemeCatalog.Resolve("amber", systemDark: false).Id);
        Assert.Equal("modern", ThemeCatalog.Resolve("no-such-theme", systemDark: true).Id);
    }

    [Fact]
    public void AWhitePageKeepsTheDarkChromeAndShowsTheDocumentsOwnColours()
    {
        var dark = ThemeCatalog.Get("modern-dark");
        var white = ThemeCatalog.WithWhitePage(dark);
        Assert.Equal(DisplayColours.Dark, dark.Colours);
        Assert.Equal(DisplayColours.Full, white.Colours);
        Assert.Equal("#FFFFFF", white.EditorBg);
        Assert.Equal(dark.ChromeBg, white.ChromeBg);
        Assert.Equal(dark.Desk, white.Desk);
        Assert.Same(ThemeCatalog.Get("amber"), ThemeCatalog.WithWhitePage(ThemeCatalog.Get("amber")));   // only the dark page has a white one
    }

    [Fact]
    public void TheChoiceAndTheWhitePageAreRemembered()
    {
        var prefs = Preferences.FromJson("{\"Theme\":\"system\",\"WhitePageInDark\":true}");
        Assert.Equal(ThemeCatalog.MatchSystem, prefs.Theme);
        Assert.True(prefs.WhitePageInDark);
        Assert.Equal("modern-dark", Preferences.FromJson("{\"Theme\":\"modern-dark\"}").Theme);
        Assert.Equal("modern", Preferences.FromJson("{\"Theme\":\"bogus\"}").Theme);
    }
}

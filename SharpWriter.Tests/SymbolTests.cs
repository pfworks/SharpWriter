using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>The symbol picker's model (Phase 18): names, blocks, search, Alt+X, code page 437.</summary>
public class SymbolTests
{
    const string Sample = """
        # Unicode 18.0.0, from the Unicode Character Database.
        @0000 007F Basic Latin
        @2190 21FF Arrows
        @4E00 9FFF CJK Unified Ideographs
        0041 Lu LATIN CAPITAL LETTER A
        2190 Sm LEFTWARDS ARROW|LEFT ARROW
        2192 Sm RIGHTWARDS ARROW|RIGHT ARROW
        21A0 Sm RIGHTWARDS TWO HEADED ARROW|RIGHT TWO HEADED ARROW
        4E00..4E02 Lo CJK UNIFIED IDEOGRAPH-
        """;

    static UnicodeCatalog Catalog() => UnicodeCatalog.Parse(new StringReader(Sample));

    /// <summary>The real catalogue, as the app ships it.</summary>
    static readonly Lazy<UnicodeCatalog> Real = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SharpWriter", "SharpWriter.csproj"))) dir = dir.Parent;
        using var stream = File.OpenRead(Path.Combine(dir!.FullName, "SharpWriter", "Assets", "unicode-names.txt.gz"));
        return UnicodeCatalog.Load(stream);
    });

    [Fact]
    public void Names_blocks_and_ranges_are_read()
    {
        var c = Catalog();
        Assert.Equal("Unicode 18.0.0", c.Version);
        Assert.Equal("RIGHTWARDS ARROW", c.NameOf(0x2192));
        Assert.Equal("CJK UNIFIED IDEOGRAPH-4E01", c.NameOf(0x4E01));
        Assert.Null(c.NameOf(0x2191));
        Assert.Equal("Arrows", c.BlockOf(0x2192)?.Name);
        Assert.Equal(new[] { 0x2190, 0x2192, 0x21A0 }, c.CharactersIn(c.Blocks[1]));
        Assert.Equal(new[] { 0x4E00, 0x4E01, 0x4E02 }, c.CharactersIn(c.Blocks[2]));
        Assert.Equal("Sm", c.CategoryOf(0x2190));
    }

    [Fact]
    public void Search_takes_a_code_the_character_or_words_best_first()
    {
        var c = Catalog();
        Assert.Equal(0x2192, c.Search("U+2192")[0]);
        Assert.Equal(0x2192, c.Search("2192")[0]);
        Assert.Equal(0x2192, c.Search("→")[0]);
        Assert.Equal(new[] { 0x2192, 0x21A0 }, c.Search("right arrow"));    // the old name exactly, then words
        Assert.Equal(new[] { 0x2190, 0x2192, 0x21A0 }, c.Search("arr"));   // a word begun, shortest names first
        Assert.Empty(c.Search("arrow left right up"));
    }

    [Fact]
    public void The_real_catalogue_finds_what_people_type()
    {
        var c = Real.Value;
        Assert.Equal(0x20AC, c.Search("euro")[0]);
        Assert.Equal(0x2192, c.Search("right arrow")[0]);
        Assert.Equal(0x2014, c.Search("em dash")[0]);
        Assert.Equal(0x00A9, c.Search("copyright")[0]);
        Assert.All(c.Search("arrow").Take(8), a => Assert.Contains("ARROW", c.NameOf(a)!.Split(' ')));   // arrows, not ARROWHEAD
        Assert.Equal(4, c.Search("arrow").Take(8).Count(a => a is >= 0x2190 and <= 0x2193));        // the four plain ones among the first
        Assert.Equal(0x1F600, c.Search("grinning face")[0]);
        Assert.Equal("Arrows", c.BlockOf(0x2192)?.Name);
        Assert.Equal("Rightwards Arrow", UnicodeCatalog.TitleCase(c.NameOf(0x2192)!));
        Assert.Equal("CJK Unified Ideograph-4E00", UnicodeCatalog.TitleCase(c.NameOf(0x4E00)!));
        Assert.Null(c.NameOf(0x0007));   // controls are left out
    }

    [Theory]
    [InlineData("see 2192", 8, 0, 4, 4, "→")]          // hex before the caret
    [InlineData("see U+2192", 10, 0, 4, 6, "→")]       // with U+, taken too
    [InlineData("1F600", 5, 0, 0, 5, "😀")]            // beyond the BMP
    [InlineData("caf→", 4, 0, 3, 1, "U+2192")]          // a character becomes its code
    [InlineData("a", 1, 0, 0, 1, "U+0061")]            // "a" is hex, but U+000A cannot be typed
    [InlineData("x😀", 3, 0, 1, 2, "U+1F600")]          // a surrogate pair, whole
    [InlineData("pick 00e9 here", 5, 4, 5, 4, "é")]     // a selected code
    [InlineData("pick é here", 5, 1, 5, 1, "U+00E9")]   // a selected character
    public void Alt_x_converts_both_ways(string text, int start, int length, int expectedStart, int expectedLength, string replacement)
    {
        Assert.Equal((expectedStart, expectedLength, replacement), AltX.Convert(text, start, length));
    }

    [Fact]
    public void Alt_x_round_trips_and_leaves_nothing_to_do_at_a_paragraph_start()
    {
        var (s, l, r) = AltX.Convert("x→", 2, 0)!.Value;
        var text = "x→".Remove(s, l).Insert(s, r);
        Assert.Equal("xU+2192", text);
        Assert.Equal((1, 6, "→"), AltX.Convert(text, text.Length, 0));
        Assert.Null(AltX.Convert("one\n", 4, 0));
        Assert.Null(AltX.Convert("", 0, 0));
    }

    [Fact]
    public void Code_page_437_is_what_a_DOS_screen_showed()
    {
        Assert.Equal('\0', Cp437.At(0));
        Assert.Equal('☺', Cp437.At(1));
        Assert.Equal('▼', Cp437.At(0x1F));
        Assert.Equal('A', Cp437.At(0x41));
        Assert.Equal('⌂', Cp437.At(0x7F));
        Assert.Equal('Ç', Cp437.At(0x80));
        Assert.Equal('╬', Cp437.At(0xCE));
        Assert.Equal('■', Cp437.At(0xFE));
        Assert.Equal((char)0xA0, Cp437.At(0xFF));
        Assert.Equal(255, Enumerable.Range(1, 255).Select(Cp437.At).Distinct().Count());
    }

    [Fact]
    public void Recent_symbols_put_the_newest_first_once_and_keep_twenty()
    {
        var list = RecentSymbols.Use(RecentSymbols.Defaults, "→");
        Assert.Equal("→", list[0]);
        Assert.Equal(20, list.Count);
        Assert.DoesNotContain("☺", list);   // the oldest fell off
        list = RecentSymbols.Use(list, "©");
        Assert.Equal(new[] { "©", "→", "€" }, list.Take(3));
        Assert.Single(list, s => s == "©");
        Assert.Equal(list, RecentSymbols.Use(list, char.ConvertFromUtf32(0xF04A)));   // a font's private character: not kept
    }
}

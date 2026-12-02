using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Bookmarks (Phase 63): names, places, and typing at them as Word does.</summary>
public class BookmarkTests
{
    static TextDocument Text(string text) => TextDocument.FromText(text);

    static string Shown(TextDocument d, string name)
    {
        var b = Bookmarks.Find(d, name);
        return b == null ? "none" : $"[{d.GetText(b.Start, b.Length)}] {b.Start}";
    }

    static void Type(TextDocument d, int at, string text)
    {
        var format = Hyperlinks.ForTyping(d, at, d.CharacterFormatAt(at));
        d.Replace(at, 0, DocumentFragment.FromText(text, format, d.ParagraphFormatAt(at)));
    }

    [Theory]
    [InlineData("Good_1", true)]
    [InlineData("Été", true)]
    [InlineData("1bad", false)]
    [InlineData("has space", false)]
    [InlineData("dash-name", false)]
    [InlineData("_hidden", false)]
    [InlineData("", false)]
    public void NamesAreWords(string name, bool good) => Assert.Equal(good, Bookmarks.Problem(name) == null);

    [Fact]
    public void NamesHaveFortyCharactersAtMost()
    {
        Assert.Null(Bookmarks.Problem(new string('a', 40)));
        Assert.NotNull(Bookmarks.Problem(new string('a', 41)));
    }

    [Fact]
    public void ABookmarkIsFoundEitherCase()
    {
        var d = Text("alpha beta gamma");
        Bookmarks.Add(d, "Mark", 6, 4);
        Assert.Equal("[beta] 6", Shown(d, "MARK"));
        Assert.Equal("Mark", Bookmarks.All(d).Single().Name);
    }

    [Fact]
    public void AddingANameAgainMovesIt()
    {
        var d = Text("alpha beta gamma");
        Bookmarks.Add(d, "Mark", 6, 4);
        Bookmarks.Add(d, "mark", 0, 5);
        Assert.Equal("[alpha] 0", Shown(d, "Mark"));
        Assert.Single(Bookmarks.All(d));
    }

    [Fact]
    public void APointIsWhereItWasPut()
    {
        var d = Text("alpha beta");
        Bookmarks.Add(d, "Here", 6, 0);
        Assert.Equal("[] 6", Shown(d, "Here"));
        Bookmarks.Add(d, "End", 10, 0);
        Assert.Equal("[] 10", Shown(d, "End"));
    }

    [Fact]
    public void ABookmarkCrossesParagraphs()
    {
        var d = Text("one\ntwo\nthree");
        Bookmarks.Add(d, "Span", 2, 7);   // "e\ntwo\nt"
        Assert.Equal("[e\ntwo\nt] 2", Shown(d, "Span"));
    }

    [Fact]
    public void BookmarksAreInLocationOrder()
    {
        var d = Text("alpha beta gamma");
        Bookmarks.Add(d, "Zed", 0, 5);
        Bookmarks.Add(d, "Abc", 11, 5);
        Bookmarks.Add(d, "Mid", 6, 0);
        Assert.Equal(new[] { "Zed", "Mid", "Abc" }, Bookmarks.All(d).Select(b => b.Name));
    }

    [Fact]
    public void RemovingLeavesTheText()
    {
        var d = Text("alpha beta gamma");
        Bookmarks.Add(d, "Mark", 6, 4);
        Bookmarks.Add(d, "Other", 0, 5);
        Bookmarks.Remove(d, "MARK");
        Assert.Equal("none", Shown(d, "Mark"));
        Assert.Equal("[alpha] 0", Shown(d, "Other"));
        Assert.Equal("alpha beta gamma", d.GetText());
    }

    // Word, by hidden Word and Selection.TypeText: "alpha [beta] gamma", XY typed at 6, 8 and 10.
    [Theory]
    [InlineData(6, "[XYbeta] 6")]
    [InlineData(8, "[beXYta] 6")]
    [InlineData(10, "[beta] 6")]
    public void TypingAtABookmarkIsWords(int at, string expected)
    {
        var d = Text("alpha beta gamma");
        Bookmarks.Add(d, "Mark", 6, 4);
        Type(d, at, "XY");
        Assert.Equal(expected, Shown(d, "Mark"));
    }

    [Fact]
    public void TypingAtAPointLeavesItBefore()
    {
        var d = Text("alpha beta");
        Bookmarks.Add(d, "Here", 6, 0);
        Type(d, 6, "XY");
        Assert.Equal("[] 6", Shown(d, "Here"));
    }

    [Fact]
    public void DeletingItsTextTakesABookmarkAwayAndUndoBringsItBack()
    {
        var d = Text("alpha beta gamma");
        Bookmarks.Add(d, "Mark", 6, 4);
        var removed = d.Replace(5, 5, DocumentFragment.FromText("", CharacterFormat.Default, ParagraphFormat.Default));
        Assert.Equal("none", Shown(d, "Mark"));
        d.Replace(5, 0, removed);
        Assert.Equal("[beta] 6", Shown(d, "Mark"));
    }
}

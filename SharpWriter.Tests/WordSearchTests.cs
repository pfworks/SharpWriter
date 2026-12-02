using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// Word's Find (Phase 62): its special characters, its wildcards, Match
/// prefix and suffix, and its replacements, each held to what Word found in
/// the same text (hidden Word, Find.Execute, every match read back).
/// </summary>
public class WordSearchTests
{
    // Word's text, its paragraphs as #Writer has them.
    const string Text = "The cat sat on the mat.\tA bat, a hat; that cattle.\nSecond line 42 and 7 apples, 1999 too.\ncolour color colouur. Jean-Luc's tab\there. aaa bbb";

    static string Found(string term, SearchOptions options)
    {
        var (query, error) = SearchQuery.Create(term, options);
        Assert.True(query != null, error);
        return string.Join(" ", query!.All(Text).Select(m => "[" + Text.Substring(m.Index, m.Length).Replace("\n", "^p").Replace("\t", "^t") + "]"));
    }

    static readonly SearchOptions Plain = new();
    static readonly SearchOptions Wild = new(Wildcards: true);

    [Theory]
    [InlineData("^t", "[^t] [^t]")]
    [InlineData("a^?", "[at] [at] [at] [A ] [at] [a ] [at] [at] [at] [an] [ap] [an] [ab] [aa] [a ]")]
    [InlineData("^#^#", "[42] [19] [99]")]
    [InlineData("^$at", "[cat] [sat] [mat] [bat] [hat] [hat] [cat]")]
    [InlineData("at^w", "[at ] [at ] [at ]")]
    [InlineData("CAT", "[cat] [cat]")]
    public void Special_characters_as_Word_finds_them(string term, string expected) => Assert.Equal(expected, Found(term, Plain));

    [Fact]
    public void Paragraph_marks_and_whole_words_prefixes_and_suffixes()
    {
        Assert.Equal("[^p] [^p]", Found("^p", Plain));
        Assert.Empty(SearchQuery.Create("at", new SearchOptions(WholeWord: true)).Query!.All(Text));   // "at" is never a word alone here
        Assert.Equal("[cat] [cat]", Found("cat", new SearchOptions(Prefix: true)));
        Assert.Equal("[at] [at] [at] [at] [at] [at]", Found("at", new SearchOptions(Suffix: true)));
    }

    [Theory]
    [InlineData("?at", "[cat] [sat] [mat] [bat] [hat] [hat] [cat]")]
    [InlineData("c*t", "[cat] [cat] [cond line 42 and 7 apples, 1999 t] [colour color colouur. Jean-Luc's t]")]
    [InlineData("<cat", "[cat] [cat]")]
    [InlineData("at>", "[at] [at] [at] [at] [at] [at]")]
    [InlineData("[bcm]at", "[cat] [mat] [bat] [cat]")]
    [InlineData("[!bcm]at", "[sat] [hat] [hat]")]
    [InlineData("[a-c]at", "[cat] [bat] [cat]")]
    [InlineData("colou{1,2}r", "[colour] [colouur]")]
    [InlineData("colo@r", "[color]")]
    [InlineData("a{3}", "[aaa]")]
    [InlineData("[0-9]{1,4}", "[42] [7] [1999]")]
    [InlineData("<[A-Z]*>", "[The] [A] [Second] [Jean] [Luc's]")]
    [InlineData("Jean-Luc", "[Jean-Luc]")]
    [InlineData("(cat)(tle)", "[cattle]")]
    [InlineData("b?t", "[bat]")]
    [InlineData("t*e", "[t sat on the] [t.^tA bat, a hat; that cattle] [too.^pcolour color colouur. Je] [tab^the]")]
    public void Wildcards_as_Word_finds_them(string term, string expected) => Assert.Equal(expected, Found(term, Wild));

    static string ReplaceAll(string text, string term, string replacement, SearchOptions options)
    {
        var query = SearchQuery.Create(term, options).Query!;
        var result = text;
        foreach (var m in query.All(text).OrderByDescending(m => m.Index))
            result = result[..m.Index] + query.Expand(m, replacement, text.Substring(m.Index, m.Length)) + result[(m.Index + m.Length)..];
        return result;
    }

    [Fact]
    public void Replacements_as_Word_makes_them()
    {
        Assert.Equal("attle-c and attle-b", ReplaceAll("cattle and battle", "(?)(attle)", "\\2-\\1", Wild));
        Assert.Equal("c[at] and b[at]", ReplaceAll("cat and bat", "at", "[^&]", Plain));
        Assert.Equal("one\ntwo", ReplaceAll("one two", " ", "^p", Plain));
        Assert.Equal("C[AT]", ReplaceAll("CAT", "at", "[^&]", Plain));   // ^& is the text found, its case and all
        Assert.Equal("a\tb", ReplaceAll("a b", " ", "^t", Plain));
        Assert.Equal("a^b", ReplaceAll("a b", " ", "^^", Plain));
    }

    [Theory]
    [InlineData("cat Cat CAT cAt", "dog", false, "dog Dog DOG dog")]
    [InlineData("cat Cat CAT", "Dog", false, "Dog Dog DOG")]
    [InlineData("cat Cat CAT", "DOG", false, "DOG DOG DOG")]
    [InlineData("cat Cat CAT", "big dog", false, "big dog Big dog BIG DOG")]
    [InlineData("cat Cat CAT", "dog", true, "dog Cat CAT")]
    public void Replace_takes_the_found_words_capitals_as_Word_s(string text, string with, bool matchCase, string expected)
    {
        // Hidden Word, Find.Execute with Replace:=wdReplaceAll, each result read back.
        var target = new StubTarget(text);
        new FindSession(target) { Term = "cat", Replacement = with, MatchCase = matchCase }.ReplaceAll();
        Assert.Equal(expected, target.Text);
        var wild = new StubTarget("cat Cat CAT");
        new FindSession(wild) { Term = "cat", Replacement = "dog", Wildcards = true }.ReplaceAll();
        Assert.Equal("dog Cat CAT", wild.Text);   // wildcards: case-sensitive, and as typed
        Assert.Equal("Dogs are", WordSearch.MatchCaseOf("Cat", "Dog") + "s are");
        Assert.Equal("DOG", WordSearch.MatchCaseOf("C", "dog"));
    }

    /// <summary>A plain text target whose Replace All makes the replacements in its text.</summary>
    sealed class StubTarget : IFindTarget
    {
        public string Text;
        public StubTarget(string text) => Text = text;
        public string DocumentText => Text;
        public (int Start, int Length) Selection => (0, 0);
        public int CaretIndex => 0;
        public void SelectRange(int start, int length) { }
        public void ReplaceRange(int start, int length, string replacement) => Text = Text[..start] + replacement + Text[(start + length)..];
        public void ReplaceSpans(IReadOnlyList<TextReplacement> replacements)
        {
            foreach (var r in replacements.OrderByDescending(r => r.Start)) Text = Text[..r.Start] + r.Text + Text[(r.Start + r.Length)..];
        }
    }

    [Fact]
    public void What_Word_says_of_a_bad_search()
    {
        Assert.Equal("The Find What text contains a Pattern Match expression which is not valid.", SearchQuery.Create("[abc", Wild).Error);
        Assert.Equal("The Find What text contains a Pattern Match expression which is not valid.", SearchQuery.Create("(ab", Wild).Error);
        Assert.Contains("page break is not a character", SearchQuery.Create("^m", Plain).Error);
        Assert.Contains("is not a special character", SearchQuery.Create("^q", Plain).Error);
        Assert.Equal("[42]", Found("^0052^0050", Plain));   // characters by code: 4 and 2
    }

    [Fact]
    public void Notes_and_pictures_are_found_by_their_marks()
    {
        var note = new NoteContent { Kind = NoteKind.Footnote };
        var end = new NoteContent { Kind = NoteKind.Endnote };
        var document = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("A"), Run.ForNote(note), new Run(" b"), Run.ForNote(end) }),
            new Paragraph(new[] { new Run("x"), Run.ForImage(new ImageContent { Data = "", Format = "png", PixelWidth = 1, PixelHeight = 1, Width = 1, Height = 1 }) }),
        });
        var search = document.SearchText();
        Assert.Equal(document.GetText().Length, search.Length);
        Assert.Equal(new[] { 1 }, SearchQuery.Create("^f", Plain).Query!.All(search).Select(m => m.Index));
        Assert.Equal(new[] { 4 }, SearchQuery.Create("^e", Plain).Query!.All(search).Select(m => m.Index));
        Assert.Equal(new[] { 7 }, SearchQuery.Create("^g", Plain).Query!.All(search).Select(m => m.Index));
    }
}

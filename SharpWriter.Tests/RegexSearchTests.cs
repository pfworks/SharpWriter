using System.Text.RegularExpressions;
using SharpWriter;

namespace SharpWriter.Tests;

/// <summary>Find and Replace with regular expressions (Phase 12.1): SearchQuery, and FindSession using it.</summary>
public class RegexSearchTests
{
    private static SearchQuery Pattern(string term, bool matchCase = false, bool wholeWord = false)
    {
        var (query, error) = SearchQuery.Create(term, matchCase, wholeWord, useRegex: true);
        Assert.Null(error);
        return query!;
    }

    private static string Found(SearchQuery query, string text) =>
        string.Join("|", query.All(text).Select(m => text.Substring(m.Index, m.Length)));

    // ========================================
    // SearchQuery
    // ========================================

    [Fact]
    public void APatternFindsMatchesOfDifferentLengths()
    {
        Assert.Equal("12|345|6", Found(Pattern(@"\d+"), "a12 b345 c6"));
    }

    [Fact]
    public void PlainTextIsStillPlain()
    {
        var (query, _) = SearchQuery.Create("a.c", false, false, useRegex: false);
        Assert.Equal("a.c", Found(query!, "abc a.c"));
        Assert.Equal("abc|a.c", Found(Pattern("a.c"), "abc a.c"));
    }

    [Fact]
    public void CaseIsIgnoredUnlessAskedFor()
    {
        Assert.Equal("Cat|cat", Found(Pattern("cat"), "Cat cat"));
        Assert.Equal("cat", Found(Pattern("cat", matchCase: true), "Cat cat"));
    }

    [Fact]
    public void WholeWordMeansWhatItDoesForPlainText()
    {
        // "cat" alone, not in "concat" or "cats"; a pattern's own alternatives are kept together.
        Assert.Equal("cat|dog", Found(Pattern("cat|dog", wholeWord: true), "concat cat cats dog dogs"));
        Assert.Equal("été", Found(Pattern("été", wholeWord: true), "étés été"));
    }

    [Fact]
    public void CaretAndDollarAreAParagraphsStartAndEnd()
    {
        const string text = "first line\nsecond line\nthird";
        Assert.Equal("first|second|third", Found(Pattern(@"^\w+"), text));
        Assert.Equal("line|line|third", Found(Pattern(@"\w+$"), text));
        Assert.Equal("first line", Found(Pattern(@"^.*$"), text).Split('|')[0]);
    }

    [Fact]
    public void ADotStaysInItsParagraphButAPatternCanReachAcross()
    {
        const string text = "one\ntwo";
        Assert.Equal("", Found(Pattern("one.two"), text));
        Assert.Equal("one\ntwo", Found(Pattern(@"one\ntwo"), text));
    }

    [Fact]
    public void EmptyMatchesAreNotMatches()
    {
        Assert.Equal("aa", Found(Pattern("a*"), "baab"));
        Assert.Empty(Pattern("^").All("one\ntwo"));
    }

    [Theory]
    [InlineData("(", "Not enough )'s")]
    [InlineData("a)", "Too many )'s")]
    [InlineData("[a", "Unterminated [] set")]
    [InlineData("*a", "Quantifier '*' following nothing")]
    public void ABrokenPatternSaysWhatIsWrong(string term, string words)
    {
        var (query, error) = SearchQuery.Create(term, false, false, useRegex: true);
        Assert.Null(query);
        Assert.StartsWith("Pattern error: ", error);
        Assert.Contains(words, error);
        Assert.Matches(@"\(at character \d+\)\.$", error!);
    }

    [Fact]
    public void ABrokenPatternIsReportedAsTypedEvenWithWholeWord()
    {
        var (_, error) = SearchQuery.Create("(", false, true, useRegex: true);
        Assert.Contains("Not enough )'s", error);
    }

    [Fact]
    public void TheReplacementCanUseWhatWasCaptured()
    {
        var query = Pattern(@"(?<last>\w+), (\w+)");
        var match = query.All("Smith, Ada").Single();
        // .NET numbers unnamed groups first: (\w+) is $1, and "last" is $2.
        Assert.Equal("Ada Smith", query.Expand(match, "$1 ${last}"));
        Assert.Equal("Smith", query.Expand(match, "$2"));
        Assert.Equal("[Smith, Ada] costs $5", query.Expand(match, "[$0] costs $$5"));
    }

    [Fact]
    public void TheReplacementCanHoldATabAParagraphMarkAndABackslash()
    {
        var query = Pattern(@"(\w+) (\w+)");
        var match = query.All("left right").Single();
        Assert.Equal("left\tright", query.Expand(match, @"$1\t$2"));
        Assert.Equal("left\nright", query.Expand(match, @"$1\n$2"));
        Assert.Equal(@"left\right", query.Expand(match, @"$1\\$2"));
        Assert.Equal(@"left\qright", query.Expand(match, @"$1\q$2"));   // anything else is as typed
    }

    [Fact]
    public void PlainTextReplacementIsAsTyped()
    {
        var (query, _) = SearchQuery.Create("x", false, false, useRegex: false);
        var match = query!.All("x").Single();
        Assert.Equal(@"$1\t", query.Expand(match, @"$1\t"));
    }

    [Fact]
    public void ARunawayPatternIsGivenUpOn()
    {
        var text = new string('a', 30) + "!";
        Assert.Throws<RegexMatchTimeoutException>(() => Pattern(@"^(a+)+$").All(text));
    }

    // ========================================
    // FindSession with a pattern
    // ========================================

    private sealed class Target : IFindTarget
    {
        public string DocumentText { get; set; } = "";
        public (int Start, int Length) Selection { get; set; }
        public int CaretIndex => Selection.Start + Selection.Length;
        public int Edits;

        public void SelectRange(int start, int length) => Selection = (start, length);

        public void ReplaceRange(int start, int length, string replacement)
        {
            DocumentText = DocumentText.Remove(start, length).Insert(start, replacement);
            Selection = (start + replacement.Length, 0);
            Edits++;
        }

        public void ReplaceSpans(IReadOnlyList<TextReplacement> replacements)
        {
            foreach (var r in replacements.Reverse())
                DocumentText = DocumentText.Remove(r.Start, r.Length).Insert(r.Start, r.Text);
            Edits++;
        }
    }

    [Fact]
    public void FindNextSelectsTheWholeMatchAndCountsThem()
    {
        var doc = new Target { DocumentText = "call 555-1234 or 555-98765" };
        var find = new FindSession(doc) { Term = @"\d{3}-\d+", UseRegex = true };

        Assert.Equal("Match 1 of 2.", find.FindNext());
        Assert.Equal((5, 8), doc.Selection);
        Assert.Equal("Match 2 of 2.", find.FindNext());
        Assert.Equal((17, 9), doc.Selection);
        Assert.Equal("Match 1 of 2.", find.FindPrevious());
        Assert.Equal("2 matches.", find.Count());
    }

    [Fact]
    public void ReplaceUsesTheMatchesOwnGroups()
    {
        var doc = new Target { DocumentText = "2026-10-16 and 2025-01-02" };
        var find = new FindSession(doc) { Term = @"(\d{4})-(\d\d)-(\d\d)", Replacement = "$3/$2/$1", UseRegex = true };

        find.ReplaceOne();                                  // finds
        Assert.StartsWith("Replaced 1 occurrence — Match 1 of 1", find.ReplaceOne());
        Assert.Equal("16/10/2026 and 2025-01-02", doc.DocumentText);
        Assert.Equal((15, 10), doc.Selection);              // on to the next
    }

    [Fact]
    public void ReplaceAllIsOneEditWithEachMatchsOwnText()
    {
        var doc = new Target { DocumentText = "Smith, Ada\nLovelace, Augusta" };
        var find = new FindSession(doc) { Term = @"^(\w+), (\w+)$", Replacement = "$2 $1", UseRegex = true };

        Assert.Equal("Replaced 2 occurrences.", find.ReplaceAll());
        Assert.Equal("Ada Smith\nAugusta Lovelace", doc.DocumentText);
        Assert.Equal(1, doc.Edits);
    }

    [Fact]
    public void ABrokenPatternIsSaidRatherThanSearched()
    {
        var doc = new Target { DocumentText = "text (with brackets)" };
        var find = new FindSession(doc) { Term = "(with", UseRegex = true };

        Assert.StartsWith("Pattern error: Not enough )'s", find.Count());
        Assert.StartsWith("Pattern error:", find.FindNext());
        Assert.StartsWith("Pattern error:", find.ReplaceAll());
        Assert.Equal(0, doc.Edits);
    }

    [Fact]
    public void ARunawayPatternIsSaidRatherThanHanging()
    {
        var doc = new Target { DocumentText = new string('a', 30) + "!" };
        var find = new FindSession(doc) { Term = @"^(a+)+$", UseRegex = true };

        Assert.Equal("The pattern took too long to search with. Try a simpler one.", find.FindNext());
    }

    [Fact]
    public void ASelectionSeedsAPatternThatFindsItself()
    {
        var doc = new Target { DocumentText = "costs $5.00 (each)", Selection = (6, 12) };
        var find = new FindSession(doc) { UseRegex = true };

        Assert.Equal(@"\$5\.00\ \(each\)", find.SeedFromSelection());
        doc.Selection = (0, 0);
        Assert.Equal("Match 1 of 1.", find.FindNext());
        Assert.Equal((6, 12), doc.Selection);
    }

    [Fact]
    public void WithoutAPatternNothingHasChanged()
    {
        var doc = new Target { DocumentText = "a.c abc" };
        var find = new FindSession(doc) { Term = "a.c" };

        Assert.Equal("1 match.", find.Count());
        Assert.Equal("Enter text to find.", new FindSession(doc).FindNext());
    }
}

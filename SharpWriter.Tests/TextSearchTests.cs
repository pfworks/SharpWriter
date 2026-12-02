using SharpWriter;

namespace SharpWriter.Tests;

public class TextSearchTests
{
    // Offsets used throughout: "cat" begins at 4 and 19, "CAT" at 28.
    private const string Sample = "The cat sat on the cat mat. CAT!";

    // ========================================
    // FindNext
    // ========================================

    [Theory]
    [InlineData(0, 4)]
    [InlineData(5, 19)]
    [InlineData(20, 28)]
    [InlineData(-5, 4)]       // a negative origin is clamped to the start
    public void FindNext_FindsSubsequentMatches(int from, int expected)
        => Assert.Equal(expected,
            TextSearch.FindNext(Sample, "cat", from, matchCase: false, wholeWord: false, wrap: false));

    [Fact]
    public void FindNext_WrapsToTopWhenNothingAhead()
        => Assert.Equal(4,
            TextSearch.FindNext(Sample, "cat", 29, false, false, wrap: true));

    [Fact]
    public void FindNext_ReturnsNotFoundWhenWrapIsOff()
        => Assert.Equal(-1,
            TextSearch.FindNext(Sample, "cat", 29, false, false, wrap: false));

    [Fact]
    public void FindNext_PastEndOfDocumentStillWraps()
        => Assert.Equal(4, TextSearch.FindNext(Sample, "cat", 999, false, false, wrap: true));

    [Fact]
    public void FindNext_MatchCaseSkipsDifferentlyCasedMatch()
        => Assert.Equal(-1,
            TextSearch.FindNext(Sample, "cat", 20, matchCase: true, wholeWord: false, wrap: false));

    // ========================================
    // FindPrevious
    // ========================================

    [Theory]
    [InlineData(32, 28)]      // regression: a match ending at the very last character
    [InlineData(28, 19)]
    [InlineData(19, 4)]
    public void FindPrevious_FindsEarlierMatches(int from, int expected)
        => Assert.Equal(expected,
            TextSearch.FindPrevious(Sample, "cat", from, false, false, wrap: false));

    [Fact]
    public void FindPrevious_WrapsToBottom()
        => Assert.Equal(28, TextSearch.FindPrevious(Sample, "cat", 4, false, false, wrap: true));

    [Fact]
    public void FindPrevious_ReturnsNotFoundWhenWrapIsOff()
        => Assert.Equal(-1, TextSearch.FindPrevious(Sample, "cat", 4, false, false, wrap: false));

    [Fact]
    public void FindPrevious_FromStartOfDocumentFindsNothing()
        => Assert.Equal(-1, TextSearch.FindPrevious(Sample, "cat", 0, false, false, wrap: false));

    [Fact]
    public void FindPrevious_RespectsWholeWord()
        => Assert.Equal(0,
            TextSearch.FindPrevious("cat cats", "cat", 8, false, wholeWord: true, wrap: false));

    // ========================================
    // Whole word
    // ========================================

    [Theory]
    [InlineData("cats cat", 5)]     // the "cat" inside "cats" is not a word
    [InlineData("_cat cat", 5)]     // underscore counts as a word character
    [InlineData("cat x", 0)]        // start of document is a boundary
    [InlineData("x cat", 2)]        // end of document is a boundary
    [InlineData("(cat)", 1)]        // punctuation is a boundary
    public void FindNext_WholeWordHonoursBoundaries(string text, int expected)
        => Assert.Equal(expected,
            TextSearch.FindNext(text, "cat", 0, false, wholeWord: true, wrap: false));

    // ========================================
    // Counting
    // ========================================

    [Fact]
    public void CountMatches_IgnoringCaseCountsAll()
        => Assert.Equal(3, TextSearch.CountMatches(Sample, "cat", false, false));

    [Fact]
    public void CountMatches_MatchCaseExcludesUppercase()
        => Assert.Equal(2, TextSearch.CountMatches(Sample, "cat", matchCase: true, wholeWord: false));

    [Fact]
    public void CountMatches_WholeWordExcludesSubstrings()
        => Assert.Equal(2, TextSearch.CountMatches("cat cats cat", "cat", false, wholeWord: true));

    [Fact]
    public void CountMatches_CountsNonOverlappingOnly()
        => Assert.Equal(2, TextSearch.CountMatches("aaaa", "aa", false, false));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void CountMatches_EmptyTermCountsNothing(string? term)
        => Assert.Equal(0, TextSearch.CountMatches(Sample, term!, false, false));

    [Fact]
    public void CountMatches_TermLongerThanDocument()
        => Assert.Equal(0, TextSearch.CountMatches("ab", "abc", false, false));

    // ========================================
    // Ordinal (the "3 of 12" readout)
    // ========================================

    [Theory]
    [InlineData(4, 1)]
    [InlineData(19, 2)]
    [InlineData(28, 3)]
    [InlineData(7, 0)]        // not a match start
    public void OrdinalOfMatchAt_NumbersMatchesInOrder(int index, int expected)
        => Assert.Equal(expected, TextSearch.OrdinalOfMatchAt(Sample, "cat", index, false, false));

    // ========================================
    // IsMatchAt
    // ========================================

    [Fact]
    public void IsMatchAt_TrueForRealMatch()
        => Assert.True(TextSearch.IsMatchAt(Sample, "cat", 4, 3, false, false));

    [Fact]
    public void IsMatchAt_FalseWhenLengthDiffers()
        => Assert.False(TextSearch.IsMatchAt(Sample, "cat", 4, 2, false, false));

    [Fact]
    public void IsMatchAt_RespectsMatchCase()
        => Assert.False(TextSearch.IsMatchAt(Sample, "cat", 28, 3, matchCase: true, wholeWord: false));

    [Fact]
    public void IsMatchAt_FalseWhenOutOfRange()
        => Assert.False(TextSearch.IsMatchAt("ab", "abc", 0, 3, false, false));

    // ========================================
    // ReplaceAll
    // ========================================

    [Fact]
    public void ReplaceAll_ReplacesEveryMatch()
    {
        var result = TextSearch.ReplaceAll(Sample, "cat", "dog", false, false, out var count);
        Assert.Equal(3, count);
        Assert.Equal("The dog sat on the dog mat. dog!", result);
    }

    [Fact]
    public void ReplaceAll_MatchCaseLeavesOtherCasingAlone()
    {
        var result = TextSearch.ReplaceAll(Sample, "cat", "dog", matchCase: true, wholeWord: false, out var count);
        Assert.Equal(2, count);
        Assert.Equal("The dog sat on the dog mat. CAT!", result);
    }

    [Fact]
    public void ReplaceAll_WholeWordSkipsSubstrings()
    {
        var result = TextSearch.ReplaceAll("cat cats", "cat", "dog", false, wholeWord: true, out var count);
        Assert.Equal(1, count);
        Assert.Equal("dog cats", result);
    }

    [Fact]
    public void ReplaceAll_ReplacementContainingTermIsNotRematched()
    {
        var result = TextSearch.ReplaceAll("a a", "a", "aa", false, false, out var count);
        Assert.Equal(2, count);
        Assert.Equal("aa aa", result);
    }

    [Fact]
    public void ReplaceAll_EmptyReplacementDeletes()
    {
        var result = TextSearch.ReplaceAll("aaa", "a", "", false, false, out var count);
        Assert.Equal(3, count);
        Assert.Equal("", result);
    }

    [Fact]
    public void ReplaceAll_NoMatchReturnsOriginal()
    {
        var result = TextSearch.ReplaceAll("hello", "xyz", "q", false, false, out var count);
        Assert.Equal(0, count);
        Assert.Equal("hello", result);
    }

    // ========================================
    // Degenerate input
    // ========================================

    [Fact]
    public void EmptyDocumentFindsNothing()
    {
        Assert.Equal(-1, TextSearch.FindNext("", "a", 0, false, false, true));
        Assert.Equal(-1, TextSearch.FindPrevious("", "a", 0, false, false, true));
    }

    [Fact]
    public void EmptyTermFindsNothing()
        => Assert.Equal(-1, TextSearch.FindNext(Sample, "", 0, false, false, true));

    [Fact]
    public void DocumentIdenticalToTerm()
        => Assert.Equal(0, TextSearch.FindNext("cat", "cat", 0, false, wholeWord: true, wrap: false));
}

using SharpWriter;

namespace SharpWriter.Tests;

public class DocumentStatsTests
{
    [Fact]
    public void CountsAProseSample()
    {
        var stats = DocumentStats.Compute("Hello world\n\nSecond para here\n");

        Assert.Equal(5, stats.Words);
        Assert.Equal(30, stats.Characters);
        Assert.Equal(24, stats.CharactersNoSpaces);
        Assert.Equal(2, stats.Paragraphs);   // blank lines are spacing, not content
        Assert.Equal(4, stats.Lines);
        Assert.Equal(1, stats.Pages);
    }

    [Fact]
    public void EmptyDocumentIsOneEmptyLineAndOnePage()
    {
        var stats = DocumentStats.Compute("");

        Assert.Equal(0, stats.Words);
        Assert.Equal(0, stats.Characters);
        Assert.Equal(0, stats.CharactersNoSpaces);
        Assert.Equal(0, stats.Paragraphs);
        Assert.Equal(1, stats.Lines);
        Assert.Equal(1, stats.Pages);
    }

    [Fact]
    public void NullTextIsTreatedAsEmpty()
        => Assert.Equal(0, DocumentStats.Compute(null).Words);

    [Fact]
    public void TabsAndCarriageReturnsSeparateWords()
        => Assert.Equal(4, DocumentStats.Compute("a\tb  c\r\nd").Words);

    [Fact]
    public void ALineBreakSeparatesWordsAndStartsALineButNotAParagraph()
    {
        var stats = DocumentStats.Compute("one" + (char)0x2028 + "two");
        Assert.Equal((2, 2, 1), (stats.Words, stats.Lines, stats.Paragraphs));
    }

    [Fact]
    public void RunsOfWhitespaceDoNotInflateTheWordCount()
        => Assert.Equal(2, DocumentStats.Compute("   one     two   ").Words);

    [Fact]
    public void PageCountGrowsWithLineCount()
    {
        var hundredLines = string.Join("\n", Enumerable.Repeat("x", 100));
        Assert.Equal(3, DocumentStats.Compute(hundredLines).Pages);
    }

    [Fact]
    public void WhitespaceOnlyDocumentHasNoParagraphs()
        => Assert.Equal(0, DocumentStats.Compute("   \n\t\n  ").Paragraphs);
}

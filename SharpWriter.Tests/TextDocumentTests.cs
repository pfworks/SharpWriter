using SharpWriter.Model;

namespace SharpWriter.Tests;

public class TextDocumentTests
{
    private static readonly CharacterFormat Bold = CharacterFormat.Default with { Bold = true };
    private static readonly CharacterFormat Italic = CharacterFormat.Default with { Italic = true };

    private static TextDocument Doc(string text) => TextDocument.FromText(text);

    // ========================================
    // Text and length
    // ========================================

    [Fact]
    public void EmptyDocumentHasOneEmptyParagraph()
    {
        var doc = new TextDocument();
        Assert.Single(doc.Paragraphs);
        Assert.Equal(0, doc.Length);
        Assert.Equal("", doc.GetText());
    }

    [Fact]
    public void ParagraphBreaksCountAsOneCharacter()
    {
        var doc = Doc("ab\ncd");
        Assert.Equal(2, doc.Paragraphs.Count);
        Assert.Equal(5, doc.Length);
        Assert.Equal("ab\ncd", doc.GetText());
    }

    [Fact]
    public void LengthMatchesGetTextLength()
    {
        var doc = Doc("one\ntwo\n\nthree");
        Assert.Equal(doc.GetText().Length, doc.Length);
    }

    [Theory]
    [InlineData("a\r\nb")]
    [InlineData("a\rb")]
    public void LineEndingsAreNormalised(string text)
    {
        var doc = Doc(text);
        Assert.Equal("a\nb", doc.GetText());
        Assert.Equal(2, doc.Paragraphs.Count);
    }

    // ========================================
    // Positions
    // ========================================

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(2, 0, 2)]   // end of first paragraph
    [InlineData(3, 1, 0)]   // start of second
    [InlineData(5, 1, 2)]
    [InlineData(99, 1, 2)]  // clamped
    public void LocateMapsOffsets(int absolute, int index, int offset)
    {
        var (i, o) = Doc("ab\ncd").Locate(absolute);
        Assert.Equal(index, i);
        Assert.Equal(offset, o);
    }

    [Fact]
    public void StartOfParagraphAccountsForBreaks()
    {
        var doc = Doc("ab\ncd\nef");
        Assert.Equal(0, doc.StartOfParagraph(0));
        Assert.Equal(3, doc.StartOfParagraph(1));
        Assert.Equal(6, doc.StartOfParagraph(2));
    }

    // ========================================
    // Extract
    // ========================================

    [Fact]
    public void ExtractWithinOneParagraph()
    {
        Assert.Equal("bc", Doc("abcd").Extract(1, 2).Text);
    }

    [Fact]
    public void ExtractAcrossParagraphs()
    {
        var f = Doc("ab\ncd").Extract(1, 3);
        Assert.Equal("b\nc", f.Text);
        Assert.Equal(2, f.Paragraphs.Count);
        Assert.Equal(3, f.Length);
    }

    [Fact]
    public void ExtractWholeDocumentRoundTrips()
    {
        var doc = Doc("one\ntwo\nthree");
        Assert.Equal(doc.GetText(), doc.Extract(0, doc.Length).Text);
    }

    // ========================================
    // Insert / delete
    // ========================================

    [Fact]
    public void InsertInline()
    {
        var doc = Doc("ad");
        doc.Insert(1, DocumentFragment.FromText("bc"));
        Assert.Equal("abc" + "d", doc.GetText());
        Assert.Single(doc.Paragraphs);
    }

    [Fact]
    public void InsertParagraphBreakSplitsParagraph()
    {
        var doc = Doc("abcd");
        doc.Insert(2, DocumentFragment.ParagraphBreak());
        Assert.Equal("ab\ncd", doc.GetText());
        Assert.Equal(2, doc.Paragraphs.Count);
    }

    [Fact]
    public void DeleteAcrossBreakJoinsParagraphs()
    {
        var doc = Doc("ab\ncd");
        doc.Delete(2, 1);                  // remove the break itself
        Assert.Equal("abcd", doc.GetText());
        Assert.Single(doc.Paragraphs);
    }

    [Fact]
    public void DeleteSpanningMultipleParagraphs()
    {
        var doc = Doc("one\ntwo\nthree");
        doc.Delete(2, 7);                  // "e\ntwo\nt"
        Assert.Equal("onhree", doc.GetText());
        Assert.Single(doc.Paragraphs);
    }

    [Fact]
    public void ReplaceReturnsWhatItDisplaced()
    {
        var doc = Doc("hello world");
        var removed = doc.Replace(6, 5, DocumentFragment.FromText("there"));
        Assert.Equal("world", removed.Text);
        Assert.Equal("hello there", doc.GetText());
    }

    // ========================================
    // Formatting
    // ========================================

    [Fact]
    public void ApplyingFormatSplitsRuns()
    {
        var doc = Doc("abcdef");
        doc.MapCharacterFormat(2, 2, f => f.WithBold(true));

        var runs = doc.Paragraphs[0].Runs;
        Assert.Equal(3, runs.Count);
        Assert.Equal("ab", runs[0].Text);
        Assert.Equal("cd", runs[1].Text);
        Assert.Equal("ef", runs[2].Text);
        Assert.True(runs[1].Format.Bold);
        Assert.False(runs[0].Format.Bold);
    }

    [Fact]
    public void AdjacentRunsWithEqualFormatMerge()
    {
        var doc = Doc("abcdef");
        doc.MapCharacterFormat(0, 3, f => f.WithBold(true));
        doc.MapCharacterFormat(3, 3, f => f.WithBold(true));

        Assert.Single(doc.Paragraphs[0].Runs);
        Assert.Equal("abcdef", doc.Paragraphs[0].Runs[0].Text);
    }

    [Fact]
    public void FormattingSurvivesUnformatting()
    {
        var doc = Doc("abcdef");
        doc.MapCharacterFormat(2, 2, f => f.WithBold(true));
        doc.MapCharacterFormat(2, 2, f => f.WithBold(false));

        Assert.Single(doc.Paragraphs[0].Runs);
        Assert.Equal("abcdef", doc.GetText());
    }

    [Fact]
    public void FormatAppliesAcrossParagraphs()
    {
        var doc = Doc("ab\ncd");
        doc.MapCharacterFormat(1, 3, f => f.WithItalic(true));

        Assert.True(doc.Paragraphs[0].Runs[^1].Format.Italic);   // "b"
        Assert.True(doc.Paragraphs[1].Runs[0].Format.Italic);    // "c"
        Assert.False(doc.Paragraphs[1].Runs[^1].Format.Italic);  // "d"
    }

    [Fact]
    public void TextKeepsItsFormattingThroughAnEdit()
    {
        var doc = Doc("abcdef");
        doc.MapCharacterFormat(3, 3, f => f.WithBold(true));
        doc.Delete(0, 1);

        Assert.Equal("bcdef", doc.GetText());
        var bolded = string.Concat(doc.Paragraphs[0].Runs.Where(r => r.Format.Bold).Select(r => r.Text));
        Assert.Equal("def", bolded);
    }

    [Fact]
    public void ParagraphFormatAppliesToEveryTouchedParagraph()
    {
        var doc = Doc("one\ntwo\nthree");
        doc.MapParagraphFormat(1, 5, f => f with { Alignment = ParagraphAlignment.Center });

        Assert.Equal(ParagraphAlignment.Center, doc.Paragraphs[0].Format.Alignment);
        Assert.Equal(ParagraphAlignment.Center, doc.Paragraphs[1].Format.Alignment);
        Assert.Equal(ParagraphAlignment.Left, doc.Paragraphs[2].Format.Alignment);
    }

    [Fact]
    public void ParagraphFormatCarriesToTheNewParagraphOnSplit()
    {
        var doc = Doc("abcd");
        doc.MapParagraphFormat(0, 0, f => f with { Alignment = ParagraphAlignment.Right });
        doc.Insert(2, DocumentFragment.ParagraphBreak(doc.ParagraphFormatAt(2)));

        Assert.Equal(ParagraphAlignment.Right, doc.Paragraphs[0].Format.Alignment);
        Assert.Equal(ParagraphAlignment.Right, doc.Paragraphs[1].Format.Alignment);
    }

    [Fact]
    public void TypedTextInheritsTheFormatToItsLeft()
    {
        var doc = Doc("abcd");
        doc.MapCharacterFormat(0, 2, f => f.WithBold(true));

        Assert.True(doc.CharacterFormatAt(2).Bold);    // right edge of the bold run
        Assert.False(doc.CharacterFormatAt(3).Bold);
    }

    [Fact]
    public void CharacterFormatsInReportsEveryFormatInRange()
    {
        var doc = Doc("abcdef");
        doc.MapCharacterFormat(0, 3, f => f.WithBold(true));

        var all = doc.CharacterFormatsIn(0, 6);
        Assert.Equal(2, all.Count);
        Assert.Contains(all, f => f.Bold);
        Assert.Contains(all, f => !f.Bold);

        var boldOnly = doc.CharacterFormatsIn(0, 3);
        Assert.All(boldOnly, f => Assert.True(f.Bold));
    }

    // ========================================
    // Invertibility — the property undo depends on
    // ========================================

    [Theory]
    [InlineData(0, 0, "x")]
    [InlineData(3, 1, "")]
    [InlineData(0, 11, "replaced")]
    [InlineData(5, 3, "a\nb")]
    [InlineData(2, 0, "\n")]
    public void ReplaceIsExactlyInvertible(int start, int length, string replacement)
    {
        var doc = Doc("one\ntwo\nthree");
        var original = doc.GetText();

        var removed = doc.Replace(start, length, DocumentFragment.FromText(replacement));
        doc.Replace(start, DocumentFragment.FromText(replacement).Length, removed);

        Assert.Equal(original, doc.GetText());
    }

    [Fact]
    public void InvertingAnEditRestoresFormattingToo()
    {
        var doc = Doc("abcdef");
        doc.MapCharacterFormat(2, 2, f => f.WithBold(true));

        var before = Snapshot(doc);
        var removed = doc.Replace(1, 4, DocumentFragment.FromText("XY"));
        doc.Replace(1, 2, removed);

        Assert.Equal(before, Snapshot(doc));
    }

    [Fact]
    public void InvertingAcrossParagraphsRestoresParagraphFormats()
    {
        var doc = Doc("one\ntwo\nthree");
        doc.MapParagraphFormat(4, 3, f => f with { Alignment = ParagraphAlignment.Center });

        var before = Snapshot(doc);
        var removed = doc.Replace(2, 8, DocumentFragment.FromText("Z"));
        doc.Replace(2, 1, removed);

        Assert.Equal(before, Snapshot(doc));
    }

    /// <summary>Text plus formatting, so comparisons catch lost runs as well as lost characters.</summary>
    internal static string Snapshot(TextDocument doc) =>
        string.Join("¶", doc.Paragraphs.Select(p =>
            $"[{p.Format.Alignment}]" +
            string.Join("|", p.Runs.Select(r =>
                $"{r.Text}<{(r.Format.Bold ? "b" : "")}{(r.Format.Italic ? "i" : "")}" +
                $"{(r.Format.Underline ? "u" : "")}{r.Format.FontSize}>"))));
}

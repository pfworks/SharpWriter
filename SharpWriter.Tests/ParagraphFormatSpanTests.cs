using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// The editor applies paragraph formatting by extracting the affected span,
/// mutating it, rewinding, and re-applying through the undo stack so the change
/// lands as one entry. These cover that dance directly.
/// </summary>
public class ParagraphFormatSpanTests
{
    private static (int Start, int Length) SpanOf(TextDocument doc, int start, int length)
    {
        var (fromIndex, _) = doc.Locate(start);
        var (toIndex, _) = doc.Locate(start + length);

        var spanStart = doc.StartOfParagraph(fromIndex);
        var spanEnd = doc.StartOfParagraph(toIndex) + doc.Paragraphs[toIndex].Length;
        return (spanStart, spanEnd - spanStart);
    }

    /// <summary>Mirrors DocumentEditor.ApplyParagraphFormat, without the UI.</summary>
    private static void ApplyAcross(
        TextDocument doc, int start, int length, Func<ParagraphFormat, ParagraphFormat> transform,
        UndoStack? undo = null)
    {
        var (spanStart, spanLength) = SpanOf(doc, start, length);

        var before = doc.Extract(spanStart, spanLength).AsAuthoritative();
        doc.MapParagraphFormat(start, length, transform);
        var after = doc.Extract(spanStart, spanLength).AsAuthoritative();

        doc.Replace(spanStart, spanLength, before);
        (undo ?? new UndoStack()).Apply(doc, spanStart, spanLength, after, 0);
    }

    [Theory]
    [InlineData("alpha\nbravo", 0, 0)]      // one paragraph: the case that used not to undo
    [InlineData("alpha\nbravo", 0, 8)]      // two
    public void UndoPutsTheOldFormatBack(string text, int start, int length)
    {
        var doc = TextDocument.FromText(text);
        var undo = new UndoStack();

        ApplyAcross(doc, start, length, f => f with { Alignment = ParagraphAlignment.Center }, undo);
        Assert.Equal(ParagraphAlignment.Center, doc.Paragraphs[0].Format.Alignment);

        undo.Undo(doc);
        Assert.Equal(ParagraphAlignment.Left, doc.Paragraphs[0].Format.Alignment);
        Assert.Equal(text, doc.GetText());

        undo.Redo(doc);
        Assert.Equal(ParagraphAlignment.Center, doc.Paragraphs[0].Format.Alignment);
    }

    [Fact]
    public void ApplyingAcrossOneParagraphKeepsTheText()
    {
        var doc = TextDocument.FromText("alpha\nbravo\ncharlie");
        ApplyAcross(doc, 0, 0, f => f with { List = ListKind.Bullet });

        Assert.Equal("alpha\nbravo\ncharlie", doc.GetText());
        Assert.Equal(ListKind.Bullet, doc.Paragraphs[0].Format.List);
    }

    [Fact]
    public void ApplyingAcrossSeveralParagraphsKeepsEveryOne()
    {
        var doc = TextDocument.FromText("alpha\nbravo\ncharlie\ndelta");

        // Select from the start of "alpha" to the start of "charlie".
        ApplyAcross(doc, 0, 12, f => f with { List = ListKind.Bullet });

        Assert.Equal("alpha\nbravo\ncharlie\ndelta", doc.GetText());
    }

    [Fact]
    public void ApplyingAcrossSeveralParagraphsFormatsEveryOne()
    {
        var doc = TextDocument.FromText("alpha\nbravo\ncharlie\ndelta");
        ApplyAcross(doc, 0, 12, f => f with { List = ListKind.Bullet });

        Assert.Equal(ListKind.Bullet, doc.Paragraphs[0].Format.List);
        Assert.Equal(ListKind.Bullet, doc.Paragraphs[1].Format.List);
        Assert.Equal(ListKind.Bullet, doc.Paragraphs[2].Format.List);
        Assert.Equal(ListKind.None, doc.Paragraphs[3].Format.List);
    }

    [Fact]
    public void ApplyingInTheMiddleOfTheDocumentKeepsTheText()
    {
        var doc = TextDocument.FromText("one\ntwo\nthree\nfour\nfive");
        ApplyAcross(doc, 8, 6, f => f with { Alignment = ParagraphAlignment.Center });

        Assert.Equal("one\ntwo\nthree\nfour\nfive", doc.GetText());
    }

    [Fact]
    public void RunFormattingSurvivesTheRoundTrip()
    {
        var doc = TextDocument.FromText("alpha\nbravo");
        doc.MapCharacterFormat(0, 5, f => f.WithBold(true));

        ApplyAcross(doc, 0, 8, f => f with { List = ListKind.Number });

        Assert.Equal("alpha\nbravo", doc.GetText());
        Assert.True(doc.Paragraphs[0].Runs[0].Format.Bold);
    }
}

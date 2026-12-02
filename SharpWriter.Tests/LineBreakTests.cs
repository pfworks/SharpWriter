using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Line breaks within a paragraph: one character, kept by the model and the importers.</summary>
public class LineBreakTests
{
    private static readonly string Br = TextDocument.LineBreak.ToString();

    [Fact]
    public void ALineBreakIsOneCharacterOfItsParagraph()
    {
        var d = TextDocument.FromText("one" + Br + "two\nthree");
        Assert.Equal(2, d.Paragraphs.Count);
        Assert.Equal(13, d.Length);
        Assert.Equal(TextDocument.LineBreak, d.Paragraphs[0].CharAt(3));
        Assert.Equal('\0', d.Paragraphs[0].CharAt(7));
    }

    [Fact]
    public void WordsVerticalTabIsALineBreakWhenPasted()
    {
        var fragment = DocumentFragment.FromText("one\vtwo\r\nthree");
        Assert.Equal(new[] { "one" + Br + "two", "three" }, fragment.Paragraphs.Select(p => p.Text));
    }

    [Fact]
    public void ALineBreakSurvivesTheFile()
    {
        var d = TextDocument.FromText("one" + Br + "two");
        Assert.Equal("one" + Br + "two", DocumentFile.Deserialize(DocumentFile.Serialize(d)).GetText());
    }

    [Fact]
    public void RtfLineBreaksInACellStayInTheCell()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi\trowd\cellx2000\pard\intbl a\line b\cell\row\pard after\par}");
        Assert.Equal("a" + Br + "b", d.Paragraphs.First(p => p.Format.InTable).Text);
    }

    [Fact]
    public void AHeaderLineBreakIsASpace()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi{\header\pard one\line two\par}\pard body\par}");
        Assert.Equal("one two", d.Header.Left + d.Header.Center + d.Header.Right);
    }
}

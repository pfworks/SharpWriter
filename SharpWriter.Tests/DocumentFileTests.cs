using SharpWriter.Model;

namespace SharpWriter.Tests;

public class DocumentFileTests
{
    private static TextDocument Formatted()
    {
        var doc = TextDocument.FromText("Heading here\nBody text with bold and italic.\n\nLast one.");
        doc.MapCharacterFormat(0, 12, f => f with { Bold = true, FontSize = 24, FontFamily = "Georgia" });
        doc.MapParagraphFormat(0, 0, f => f with { Alignment = ParagraphAlignment.Center });
        doc.MapCharacterFormat(28, 4, f => f.WithBold(true));
        doc.MapCharacterFormat(37, 6, f => f with { Italic = true, Foreground = "#CC0000" });
        doc.MapParagraphFormat(13, 5, f => f with
        {
            LineSpacing = 1.5,
            IndentLeft = 36,
            SpaceAfter = 6,
        });
        return doc;
    }

    [Fact]
    public void RoundTripPreservesTextAndFormatting()
    {
        var original = Formatted();
        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(original));

        Assert.Equal(original.GetText(), reloaded.GetText());
        Assert.Equal(TextDocumentTests.Snapshot(original), TextDocumentTests.Snapshot(reloaded));
    }

    [Fact]
    public void RoundTripPreservesEveryRunDetail()
    {
        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(Formatted()));

        var headingRun = reloaded.Paragraphs[0].Runs[0];
        Assert.True(headingRun.Format.Bold);
        Assert.Equal(24, headingRun.Format.FontSize);
        Assert.Equal("Georgia", headingRun.Format.FontFamily);
        Assert.Equal(ParagraphAlignment.Center, reloaded.Paragraphs[0].Format.Alignment);

        var body = reloaded.Paragraphs[1];
        Assert.Equal(1.5, body.Format.LineSpacing);
        Assert.Equal(36, body.Format.IndentLeft);
        Assert.Equal(6, body.Format.SpaceAfter);
        Assert.Contains(body.Runs, r => r.Format.Italic && r.Format.Foreground == "#CC0000");
    }

    [Fact]
    public void EmptyDocumentRoundTrips()
    {
        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(new TextDocument()));
        Assert.Equal("", reloaded.GetText());
        Assert.Single(reloaded.Paragraphs);
    }

    [Fact]
    public void BlankParagraphsSurvive()
    {
        var doc = TextDocument.FromText("a\n\n\nb");
        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(doc));

        Assert.Equal("a\n\n\nb", reloaded.GetText());
        Assert.Equal(4, reloaded.Paragraphs.Count);
    }

    [Fact]
    public void DefaultFormattingIsOmittedFromTheFile()
    {
        var json = DocumentFile.Serialize(TextDocument.FromText("plain"));

        // The style definitions legitimately carry fonts, so only the
        // paragraphs are checked: unformatted runs should carry no format block.
        var paragraphs = json[json.IndexOf("\"Paragraphs\"", StringComparison.Ordinal)..];

        Assert.DoesNotContain("\"FontFamily\"", paragraphs);
        Assert.Contains("plain", paragraphs);
    }

    [Fact]
    public void StylesRoundTripIncludingEdits()
    {
        var doc = TextDocument.FromText("A heading\nBody");
        doc.ApplyStyle(0, 0, doc.Styles.Get("Heading 1"));

        var recoloured = doc.Styles.Get("Heading 1") with
        {
            Character = doc.Styles.Get("Heading 1").Character with { Foreground = "#123456" },
        };
        doc.UpdateStyle(recoloured);

        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(doc));

        Assert.Equal("#123456", reloaded.Styles.Get("Heading 1").Character.Foreground);
        Assert.Equal("Heading 1", reloaded.Paragraphs[0].Format.StyleName);
        Assert.Equal("#123456", reloaded.Paragraphs[0].Runs[0].Format.Foreground);
    }

    [Fact]
    public void ListMembershipRoundTrips()
    {
        var doc = TextDocument.FromText("one\ntwo\nthree");
        doc.MapParagraphFormat(0, 4, f => f with { List = ListKind.Number });
        doc.MapParagraphFormat(8, 0, f => f with { List = ListKind.Bullet, ListLevel = 2 });

        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(doc));

        Assert.Equal(ListKind.Number, reloaded.Paragraphs[0].Format.List);
        Assert.Equal(ListKind.Number, reloaded.Paragraphs[1].Format.List);
        Assert.Equal(ListKind.Bullet, reloaded.Paragraphs[2].Format.List);
        Assert.Equal(2, reloaded.Paragraphs[2].Format.ListLevel);

        // And the derived markers come back the same.
        Assert.Equal(new[] { "1.", "2.", "▪" }, reloaded.ListMarkers());
    }

    [Fact]
    public void AFileWrittenBeforeStylesExistedStillLoads()
    {
        // No "Styles" key: the built-in set is what those paragraphs were
        // formatted against anyway.
        const string legacy = """
        {
          "Version": 1,
          "Generator": "SharpWriter",
          "Paragraphs": [ { "Runs": [ { "Text": "hello" } ] } ]
        }
        """;

        var doc = DocumentFile.Deserialize(legacy);

        Assert.Equal("hello", doc.GetText());
        Assert.True(doc.Styles.Contains("Heading 1"));
    }

    [Fact]
    public void AFutureFormatVersionIsRejectedClearly()
    {
        var json = DocumentFile.Serialize(TextDocument.FromText("x")).Replace("\"Version\": 1", "\"Version\": 99");

        var ex = Assert.Throws<InvalidDataException>(() => DocumentFile.Deserialize(json));
        Assert.Contains("newer version", ex.Message);
    }

    [Fact]
    public void GarbageIsRejectedRatherThanSilentlyEmpty()
        => Assert.ThrowsAny<Exception>(() => DocumentFile.Deserialize("this is not json"));

    [Theory]
    [InlineData("doc.swdoc", true)]
    [InlineData("doc.SWDOC", true)]
    [InlineData("doc.txt", false)]
    [InlineData("doc", false)]
    [InlineData(null, false)]
    public void NativePathDetection(string? path, bool expected)
        => Assert.Equal(expected, DocumentFile.IsNativePath(path));
}

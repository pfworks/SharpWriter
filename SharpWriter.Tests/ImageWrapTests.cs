using SharpWriter.Model;

namespace SharpWriter.Tests;

public class ImageWrapTests
{
    private static ImageContent Picture(ImageWrap wrap = ImageWrap.None) => new()
    {
        Data = Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }),
        Format = "png",
        PixelWidth = 200,
        PixelHeight = 100,
        Width = 150,
        Height = 75,
        AltText = "a picture",
        Wrap = wrap,
    };

    private static TextDocument WithPicture(ImageWrap wrap) =>
        new(new[]
        {
            new Paragraph(new[] { new Run("see "), Run.ForImage(Picture(wrap)), new Run(" here") }),
        });

    // ========================================
    // The property itself
    // ========================================

    [Fact]
    public void APictureIsInlineUnlessToldOtherwise()
    {
        Assert.Equal(ImageWrap.None, Picture().Wrap);
        Assert.False(Picture().IsFloating);
    }

    [Theory]
    [InlineData(ImageWrap.Left)]
    [InlineData(ImageWrap.Right)]
    public void BothSidesCountAsFloating(ImageWrap wrap)
    {
        Assert.True(Picture(wrap).IsFloating);
    }

    [Fact]
    public void AFloatDeniesItsWidthPlusTheGutterToTheText()
    {
        Assert.Equal(150 + ImageContent.FloatGutter, Picture(ImageWrap.Left).FloatFootprint);
        Assert.Equal(150 + ImageContent.FloatGutter, Picture(ImageWrap.Right).FloatFootprint);
    }

    [Fact]
    public void AnInlinePictureDeniesNothing()
    {
        Assert.Equal(0, Picture().FloatFootprint);
    }

    [Fact]
    public void ResizingKeepsTheWrapping()
    {
        // Resizing and re-wrapping are separate edits; neither may undo the other.
        var resized = Picture(ImageWrap.Right).Resized(300, 150, keepAspect: true);

        Assert.Equal(ImageWrap.Right, resized.Wrap);
        Assert.Equal(300, resized.Width);
    }

    [Fact]
    public void FittingToAColumnKeepsTheWrapping()
    {
        Assert.Equal(ImageWrap.Left, Picture(ImageWrap.Left).FitTo(100).Wrap);
    }

    // ========================================
    // It is still one character
    // ========================================

    [Theory]
    [InlineData(ImageWrap.None)]
    [InlineData(ImageWrap.Left)]
    [InlineData(ImageWrap.Right)]
    public void AFloatedPictureIsStillOneCharacter(ImageWrap wrap)
    {
        // The whole design rests on this: floating changes layout, never the
        // document's offsets, so Find, word count and undo are untouched.
        var doc = WithPicture(wrap);

        Assert.Equal(4 + 1 + 5, doc.Length);
        Assert.Equal(doc.GetText().Length, doc.Length);
        Assert.Equal('￼', doc.GetText()[4]);
        Assert.NotNull(doc.ImageAt(4));
    }

    [Fact]
    public void DeletingTheAnchorRemovesTheFloat()
    {
        var doc = WithPicture(ImageWrap.Left);
        doc.Replace(4, 1, DocumentFragment.Empty);

        // Both surrounding spaces remain: only the anchor went.
        Assert.Equal("see  here", doc.GetText());
        Assert.Empty(doc.Images());
    }

    [Fact]
    public void ReWrappingIsAOneCharacterReplacement()
    {
        var doc = WithPicture(ImageWrap.None);
        var before = doc.Length;

        var image = doc.ImageAt(4)!;
        Assert.True(doc.ReplaceImageAt(4, image with { Wrap = ImageWrap.Left }));

        Assert.Equal(before, doc.Length);
        Assert.Equal(ImageWrap.Left, doc.ImageAt(4)!.Wrap);
    }

    [Fact]
    public void ReWrappingIsUndoable()
    {
        var doc = WithPicture(ImageWrap.None);
        var undo = new UndoStack();

        var image = doc.ImageAt(4)!;
        var fragment = new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForImage(image with { Wrap = ImageWrap.Right }) },
                          doc.ParagraphFormatAt(4)),
        });

        undo.Apply(doc, 4, 1, fragment, 4);
        Assert.Equal(ImageWrap.Right, doc.ImageAt(4)!.Wrap);

        undo.Undo(doc);
        Assert.Equal(ImageWrap.None, doc.ImageAt(4)!.Wrap);
        Assert.Equal(4 + 1 + 5, doc.Length);
    }

    // ========================================
    // It has to survive a save
    // ========================================

    [Theory]
    [InlineData(ImageWrap.None)]
    [InlineData(ImageWrap.Left)]
    [InlineData(ImageWrap.Right)]
    public void WrappingSurvivesARoundTrip(ImageWrap wrap)
    {
        var restored = DocumentFile.Deserialize(DocumentFile.Serialize(WithPicture(wrap)));

        Assert.Equal(wrap, restored.ImageAt(4)!.Wrap);
        Assert.Equal(WithPicture(wrap).GetText(), restored.GetText());
    }

    [Fact]
    public void WrappingIsWrittenAsAName()
    {
        // Readable in the file, and immune to the enum being reordered later.
        var json = DocumentFile.Serialize(WithPicture(ImageWrap.Right));

        Assert.Contains("\"Right\"", json);
        Assert.DoesNotContain("\"Wrap\": 2", json);
    }

    [Fact]
    public void AnInlinePictureStillRecordsItsWrapping()
    {
        // None is the CLR default for the enum, which is exactly the shape of
        // value that a WhenWritingDefault policy would silently drop — the bug
        // that once lost table borders.
        var json = DocumentFile.Serialize(WithPicture(ImageWrap.None));

        Assert.Contains("\"Wrap\"", json);
        Assert.Equal(ImageWrap.None, DocumentFile.Deserialize(json).ImageAt(4)!.Wrap);
    }

    [Fact]
    public void AnOlderFileWithoutWrappingReadsAsInline()
    {
        // Files written before floating existed have no Wrap at all.
        var json = DocumentFile.Serialize(WithPicture(ImageWrap.Left))
            .Replace("\"Wrap\": \"Left\",", "")
            .Replace("\"Wrap\": \"Left\"", "");

        Assert.Equal(ImageWrap.None, DocumentFile.Deserialize(json).ImageAt(4)!.Wrap);
    }
}

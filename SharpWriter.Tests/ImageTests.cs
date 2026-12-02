using SharpWriter.Model;

namespace SharpWriter.Tests;

public class ImageTests
{
    private static ImageContent Picture(int pixelWidth = 200, int pixelHeight = 100) => new()
    {
        Data = Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }),
        Format = "png",
        PixelWidth = pixelWidth,
        PixelHeight = pixelHeight,
        Width = pixelWidth * 0.75,      // 96dpi pixels into points
        Height = pixelHeight * 0.75,
        AltText = "a picture",
    };

    private static TextDocument WithImage(string before = "see ", string after = " here")
    {
        var runs = new List<Run>();
        if (before.Length > 0) runs.Add(new Run(before));
        runs.Add(Run.ForImage(Picture()));
        if (after.Length > 0) runs.Add(new Run(after));

        return new TextDocument(new[] { new Paragraph(runs) });
    }

    // ========================================
    // An image is one character
    // ========================================

    [Fact]
    public void AnImageOccupiesExactlyOneCharacter()
    {
        var doc = WithImage();

        // "see " + 1 + " here"
        Assert.Equal(4 + 1 + 5, doc.Length);
        Assert.Equal(doc.GetText().Length, doc.Length);
    }

    [Fact]
    public void TheImageCharacterIsTheObjectReplacement()
    {
        var doc = WithImage();
        Assert.Equal(Run.ObjectReplacement, doc.GetText()[4]);
    }

    [Fact]
    public void AnImageRunMustHoldExactlyThatCharacter()
        => Assert.Throws<ArgumentException>(() => new Run("xy", null, Picture()));

    [Fact]
    public void ImageAtFindsThePictureByOffset()
    {
        var doc = WithImage();

        Assert.NotNull(doc.ImageAt(4));
        Assert.Null(doc.ImageAt(0));
        Assert.Null(doc.ImageAt(6));
    }

    [Fact]
    public void ImagesEnumeratesEveryPictureWithItsOffset()
    {
        var doc = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("a"), Run.ForImage(Picture()) }),
            new Paragraph(new[] { Run.ForImage(Picture()), new Run("b") }),
        });

        var found = doc.Images().ToList();

        Assert.Equal(2, found.Count);
        Assert.Equal(1, found[0].Offset);
        Assert.Equal(3, found[1].Offset);   // "a" + image + break
    }

    // ========================================
    // Editing treats it as an ordinary character
    // ========================================

    [Fact]
    public void DeletingTheImageCharacterRemovesThePicture()
    {
        var doc = WithImage();
        doc.Delete(4, 1);

        Assert.Equal("see  here", doc.GetText());
        Assert.Empty(doc.Images());
    }

    [Fact]
    public void TypingAroundAnImageLeavesItAlone()
    {
        var doc = WithImage();
        doc.Insert(0, DocumentFragment.FromText("X"));

        Assert.Single(doc.Images());
        Assert.NotNull(doc.ImageAt(5));      // shifted along by one
    }

    [Fact]
    public void DeletingAnImageIsUndoable()
    {
        var doc = WithImage();
        var stack = new UndoStack { CoalesceWindow = TimeSpan.Zero };

        stack.Apply(doc, 4, 1, DocumentFragment.Empty, caretBefore: 5);
        Assert.Empty(doc.Images());

        stack.Undo(doc);

        // The picture comes back, not just its character.
        Assert.Single(doc.Images());
        Assert.Equal("a picture", doc.ImageAt(4)!.AltText);
    }

    [Fact]
    public void ExtractingAcrossAnImageCarriesIt()
    {
        var doc = WithImage();
        var fragment = doc.Extract(3, 3);      // " " + image + " "

        var runs = fragment.Paragraphs[0].Runs;
        Assert.Contains(runs, r => r.IsImage);
    }

    [Fact]
    public void ImageRunsAreNeverMergedTogether()
    {
        // Two pictures with identical formatting must stay separate runs, or
        // one would swallow the other and the text would gain a character.
        var paragraph = new Paragraph(new[]
        {
            Run.ForImage(Picture()),
            Run.ForImage(Picture(50, 50)),
        });

        Assert.Equal(2, paragraph.Runs.Count);
        Assert.Equal(2, paragraph.Length);
    }

    [Fact]
    public void FormattingAnImageRunKeepsThePicture()
    {
        var doc = WithImage();
        doc.MapCharacterFormat(4, 1, f => f.WithBold(true));

        Assert.Single(doc.Images());
        Assert.NotNull(doc.ImageAt(4));
    }

    // ========================================
    // Sizing
    // ========================================

    [Fact]
    public void NaturalSizeTreatsPixelsAsNinetySixDpi()
    {
        var (width, height) = ImageContent.NaturalSize(96, 48);

        Assert.Equal(72, width, 3);      // 96px at 96dpi is one inch, 72pt
        Assert.Equal(36, height, 3);
    }

    [Fact]
    public void FittingToAWidthKeepsTheAspectRatio()
    {
        var fitted = Picture(200, 100).FitTo(75);

        Assert.Equal(75, fitted.Width, 3);
        Assert.Equal(37.5, fitted.Height, 3);
    }

    [Fact]
    public void FittingDoesNothingToAnImageThatAlreadyFits()
    {
        var picture = Picture(200, 100);
        Assert.Same(picture, picture.FitTo(1000));
    }

    [Fact]
    public void ResizingWithAspectLockDerivesTheHeight()
    {
        var resized = Picture(200, 100).Resized(300, 999, keepAspect: true);

        Assert.Equal(300, resized.Width, 3);
        Assert.Equal(150, resized.Height, 3);
    }

    [Fact]
    public void ResizingWithoutAspectLockTakesBoth()
    {
        var resized = Picture(200, 100).Resized(300, 40, keepAspect: false);

        Assert.Equal(300, resized.Width, 3);
        Assert.Equal(40, resized.Height, 3);
    }

    [Fact]
    public void ResizingClampsAbsurdValues()
    {
        var tiny = Picture().Resized(-5, -5, keepAspect: false);
        Assert.True(tiny.Width >= 4 && tiny.Height >= 4);
    }

    [Fact]
    public void ReplacingAnImageInPlaceKeepsTheOffset()
    {
        var doc = WithImage();
        var bigger = doc.ImageAt(4)!.Resized(400, 200, keepAspect: true);

        Assert.True(doc.ReplaceImageAt(4, bigger));
        Assert.Equal(400, doc.ImageAt(4)!.Width, 3);
        Assert.Equal(doc.GetText().Length, doc.Length);
    }

    [Fact]
    public void ReplacingWhereThereIsNoImageReportsFailure()
        => Assert.False(WithImage().ReplaceImageAt(0, Picture()));

    // ========================================
    // Media types and persistence
    // ========================================

    [Theory]
    [InlineData("png", "image/png")]
    [InlineData("jpeg", "image/jpeg")]
    [InlineData("jpg", "image/jpeg")]
    [InlineData("gif", "image/gif")]
    [InlineData("bmp", "image/bmp")]
    [InlineData("weird", "image/png")]
    public void MediaTypeFollowsTheFormat(string format, string expected)
        => Assert.Equal(expected, (Picture() with { Format = format }).MediaType);

    [Fact]
    public void AnImageRoundTripsThroughTheNativeFormat()
    {
        var doc = WithImage();
        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(doc));

        Assert.Equal(doc.GetText(), reloaded.GetText());

        var image = reloaded.ImageAt(4);
        Assert.NotNull(image);
        Assert.Equal("png", image!.Format);
        Assert.Equal(200, image.PixelWidth);
        Assert.Equal("a picture", image.AltText);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, image.ToBytes());
    }

    [Fact]
    public void AResizedImageRoundTripsAtItsDisplaySize()
    {
        var doc = WithImage();
        doc.ReplaceImageAt(4, doc.ImageAt(4)!.Resized(123, 456, keepAspect: false));

        var reloaded = DocumentFile.Deserialize(DocumentFile.Serialize(doc));

        Assert.Equal(123, reloaded.ImageAt(4)!.Width, 3);
        Assert.Equal(456, reloaded.ImageAt(4)!.Height, 3);
    }

    [Fact]
    public void AnImageIsNotCountedAsAWord()
    {
        var doc = WithImage("two words ", " here");

        // An illustration is not a word, and not a character either.
        var stats = DocumentStats.Compute(doc.GetText());

        Assert.Equal(3, stats.Words);
        Assert.Equal(doc.GetText().Length - 1, stats.Characters);
    }

    [Fact]
    public void AnImageSeparatesWordsRatherThanJoiningThem()
    {
        var doc = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("one"), Run.ForImage(Picture()), new Run("two") }),
        });

        Assert.Equal(2, DocumentStats.Compute(doc.GetText()).Words);
    }
}

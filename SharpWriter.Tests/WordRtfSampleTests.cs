using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// RTF exactly as Microsoft Word (Microsoft 365, October 2026) saves it: built
/// through Word's own object model and saved as RTF, then kept as a fixture so
/// the check needs no Word to run. Word's RTF is the RTF most people have —
/// list tables, style sheets, theme data, revision ids, a picture with a
/// metafile fallback, a floating picture as a drawing shape, left- and
/// right-page headers — so this is the importer against the real thing rather
/// than against SharpWriter's own export.
///
/// The same document as <see cref="WordDocxSampleTests"/>.
/// </summary>
public class WordRtfSampleTests
{
    private static readonly TextDocument Sample =
        RtfImporter.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "word-sample.rtf")));

    private static Paragraph Find(string text) => Sample.Paragraphs.First(p => p.Text == text);

    private static Run RunOf(string text) => Sample.Paragraphs.SelectMany(p => p.Runs).First(r => r.Text.Contains(text));

    [Fact]
    public void EveryParagraphArrivesInOrder()
    {
        var texts = Sample.Paragraphs.Select(p => p.Text).ToList();
        var expected = new[]
        {
            "Quarterly Report",
            "Plain, bold, italic, red and highlighted.",
            "Unicode: café — 東京 €",
            "First bullet", "Second bullet",
            "Step one", "Step one a", "Step two",
            "Centred line",
            "Wide", "Tall", "b1", "c1", "b2", "c2",
            "Picture: " + Run.ObjectReplacementText + " after.",
            Run.ObjectReplacementText + "Text flowing beside a picture floated to the right of the column.",
        };
        Assert.Equal(expected, texts.Take(expected.Length));
        Assert.All(texts.Skip(expected.Length), t => Assert.Equal("", t));
    }

    [Fact]
    public void TheHeadingKeepsItsStyle() =>
        Assert.Equal("Heading 1", Find("Quarterly Report").Format.StyleName);

    [Fact]
    public void CharacterFormattingSurvives()
    {
        Assert.True(RunOf("bold").Format.Bold);
        Assert.True(RunOf("italic").Format.Italic);
        Assert.Equal("#FF0000", RunOf("red").Format.Foreground);
        Assert.Equal("#FFFF00", RunOf("highlighted").Format.Highlight);
        Assert.Null(RunOf("Plain").Format.Highlight);
        Assert.Equal(12, RunOf("Plain").Format.FontSize);
    }

    [Fact]
    public void ListsKeepTheirKindAndLevel()
    {
        Assert.Equal(ListKind.Bullet, Find("First bullet").Format.List);
        Assert.Equal(ListKind.Bullet, Find("Second bullet").Format.List);
        Assert.Equal((ListKind.Number, 0), (Find("Step one").Format.List, Find("Step one").Format.ListLevel));
        Assert.Equal((ListKind.Number, 1), (Find("Step one a").Format.List, Find("Step one a").Format.ListLevel));
        Assert.Equal(ListKind.None, Find("Centred line").Format.List);
    }

    [Fact]
    public void AlignmentSurvives() =>
        Assert.Equal(ParagraphAlignment.Center, Find("Centred line").Format.Alignment);

    [Fact]
    public void TheTableKeepsItsMergesAndItsHeaderRow()
    {
        var table = Sample.Tables().Single();
        Assert.Equal((3, 3), (table.RowCount, table.ColumnCount));
        Assert.Equal("r0c0[1x3] r1c0[2x1] r1c1 r1c2 r2c1 r2c2", string.Join(" ", table.Cells()));
        Assert.Equal("Tall", Sample.Paragraphs[table.Cell(1, 0)[0]].Text);
        Assert.True(table.Format.BorderWidth > 0);
        Assert.True(table.Format.HeaderRow);
        Assert.Equal("#C0C0C0", table.Format.HeaderShading);
    }

    [Fact]
    public void PicturesAreThePngsNotTheirFallbacksAndTheFloatFloats()
    {
        // Each picture comes with a fallback (a metafile, or the shape's
        // result): one picture each, not two.
        var images = Sample.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsImage).Select(r => r.Image!).ToList();
        Assert.Equal(2, images.Count);
        Assert.All(images, i =>
        {
            Assert.Equal("png", i.Format);
            Assert.Equal((64, 32), (i.PixelWidth, i.PixelHeight));
            Assert.Equal(48, i.Width, 1);
            Assert.Equal(24, i.Height, 1);
        });
        Assert.Equal(ImageWrap.None, images[0].Wrap);
        Assert.Equal(ImageWrap.Right, images[1].Wrap);
    }

    [Fact]
    public void TheHeaderIsTheOneThatShowsNotTheEmptyLeftPageOne()
    {
        Assert.Equal(("Report", "", "Page {page}"), (Sample.Header.Left, Sample.Header.Center, Sample.Header.Right));
        Assert.Equal(("", "Confidential", ""), (Sample.Footer.Left, Sample.Footer.Center, Sample.Footer.Right));
        Assert.True(Sample.Header.ShowOnFirstPage);
    }
}

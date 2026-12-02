using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// A .docx exactly as Microsoft Word (Microsoft 365, October 2026) saves it,
/// built through Word's object model and kept as a fixture so the check needs
/// no Word to run. Almost nothing in it is direct formatting: fonts come from
/// the theme, sizes and spacing from the document defaults, headings from their
/// style, list indents from the numbering part — so this is the importer's
/// inheritance chain against the real thing.
///
/// The same document as <see cref="WordRtfSampleTests"/>, plus a picture
/// floated right and a shaded, repeating header row.
/// </summary>
public class WordDocxSampleTests
{
    private static readonly TextDocument Sample =
        DocxImporter.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "word-sample.docx")));

    private static Paragraph Find(string text) => Sample.Paragraphs.First(p => p.Text == text);

    private static Run RunOf(string text) => Sample.Paragraphs.SelectMany(p => p.Runs).First(r => r.Text.Contains(text));

    [Fact]
    public void EveryParagraphArrivesInOrder()
    {
        var picture = Run.ObjectReplacementText;
        var expected = new[]
        {
            "Quarterly Report",
            "Plain, bold, italic, red and highlighted.",
            "Unicode: caf" + (char)0xE9 + " " + (char)0x2014 + " " + (char)0x6771 + (char)0x4EAC + " " + (char)0x20AC,
            "First bullet", "Second bullet",
            "Step one", "Step one a", "Step two",
            "Centred line",
            "Wide", "Tall", "b1", "c1", "b2", "c2",
            "Picture: " + picture + " after.",
            picture + "Text flowing beside a picture floated to the right of the column.",
        };
        var texts = Sample.Paragraphs.Select(p => p.Text).ToList();
        Assert.Equal(expected, texts.Take(expected.Length));
        Assert.All(texts.Skip(expected.Length), t => Assert.Equal("", t));
    }

    [Fact]
    public void FontsComeFromTheThemeAndSizesFromTheDefaults()
    {
        // Neither is on any run: Word 365 puts Aptos in the theme and 12pt in docDefaults.
        Assert.Equal("Aptos", RunOf("Plain").Format.FontFamily);
        Assert.Equal(12, RunOf("Plain").Format.FontSize);
    }

    [Fact]
    public void TheHeadingIsFormattedByItsStyle()
    {
        var heading = Find("Quarterly Report");
        Assert.Equal("Heading 1", heading.Format.StyleName);
        Assert.Equal(20, heading.Runs[0].Format.FontSize);
        Assert.NotEqual("Aptos", heading.Runs[0].Format.FontFamily);   // the theme's heading font
        Assert.NotEqual("", heading.Runs[0].Format.Foreground);
    }

    [Fact]
    public void SpacingComesFromTheDefaults()
    {
        var body = Find("Centred line").Format;
        Assert.Equal(8, body.SpaceAfter);
        Assert.Equal(1.16, body.LineSpacing, 2);
    }

    [Fact]
    public void CharacterFormattingSurvives()
    {
        Assert.True(RunOf("bold").Format.Bold);
        Assert.True(RunOf("italic").Format.Italic);
        Assert.Equal("#FF0000", RunOf("red").Format.Foreground);
        Assert.Equal("#FFFF00", RunOf("highlighted").Format.Highlight);
        Assert.Null(RunOf("Plain").Format.Highlight);
    }

    [Fact]
    public void ListsKeepTheirKindAndLevel()
    {
        Assert.Equal(ListKind.Bullet, Find("First bullet").Format.List);
        Assert.Equal((ListKind.Number, 0), (Find("Step one").Format.List, Find("Step one").Format.ListLevel));
        Assert.Equal((ListKind.Number, 1), (Find("Step one a").Format.List, Find("Step one a").Format.ListLevel));
        Assert.Equal(ListKind.None, Find("Centred line").Format.List);
    }

    [Fact]
    public void TheTableKeepsItsMergesAndItsHeaderRow()
    {
        var table = Sample.Tables().Single();
        Assert.Equal("r0c0[1x3] r1c0[2x1] r1c1 r1c2 r2c1 r2c2", string.Join(" ", table.Cells()));
        Assert.True(table.Format.HeaderRow);
        Assert.Equal("#C0C0C0", table.Format.HeaderShading);
        Assert.True(table.Format.BorderWidth > 0);
        Assert.Equal(3, table.Format.ColumnWidths.Count);
    }

    [Fact]
    public void PicturesAreInlineOrFloatedAsInWord()
    {
        var images = Sample.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsImage).Select(r => r.Image!).ToList();
        Assert.Equal(2, images.Count);
        Assert.All(images, i =>
        {
            Assert.Equal((64, 32), (i.PixelWidth, i.PixelHeight));
            Assert.Equal(48, i.Width, 1);    // Word rounds its EMUs: 48.007pt
            Assert.Equal(24, i.Height, 1);
        });
        Assert.Equal(ImageWrap.None, images[0].Wrap);
        Assert.Equal(ImageWrap.Right, images[1].Wrap);
    }

    [Fact]
    public void TheHeaderAndFooterFillTheirSlots()
    {
        Assert.Equal(("Report", "", "Page {page}"), (Sample.Header.Left, Sample.Header.Center, Sample.Header.Right));
        Assert.Equal(("", "Confidential", ""), (Sample.Footer.Left, Sample.Footer.Center, Sample.Footer.Right));
        Assert.True(Sample.Header.ShowOnFirstPage);
    }
}

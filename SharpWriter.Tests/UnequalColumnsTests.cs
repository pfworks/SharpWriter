using System.Text;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Newspaper columns of different widths: the arithmetic, the file, and the importers.</summary>
public class UnequalColumnsTests
{
    // Letter, 1" margins: 468pt of text; two columns with a 36pt gap leave 432.
    private static readonly PageSetup Two = PageSetup.Default with { Columns = 2 };

    [Fact]
    public void ANarrowLeftColumnTakesAThird()
    {
        var setup = Two with { ColumnShares = PageSetup.NarrowLeft };
        Assert.True(setup.HasUnequalColumns);
        Assert.Equal(new[] { 144.0, 288.0 }, setup.ColumnWidths());
        Assert.Equal(new[] { 0.0, 180.0 }, setup.ColumnLefts());
        Assert.Equal(144.0, setup.ColumnWidth);   // the narrowest
    }

    [Fact]
    public void EqualColumnsAreAsTheyWere()
    {
        Assert.False(Two.HasUnequalColumns);
        Assert.Equal(new[] { 216.0, 216.0 }, Two.ColumnWidths());
        Assert.Equal(new[] { 0.0, 252.0 }, Two.ColumnLefts());
    }

    [Fact]
    public void SharesThatDoNotFitAreDropped()
    {
        Assert.Null((PageSetup.Default with { Columns = 3, ColumnShares = PageSetup.NarrowLeft }).Sanitized().ColumnShares);
        Assert.Null((Two with { ColumnShares = new ColumnShares(new double[] { 1, 40 }) }).Sanitized().ColumnShares);   // under half an inch
        Assert.Equal(PageSetup.NarrowRight, (Two with { ColumnShares = PageSetup.NarrowRight }).Sanitized().ColumnShares);
    }

    [Fact]
    public void SharesCompareByValue()
    {
        Assert.Equal(Two with { ColumnShares = new ColumnShares(new double[] { 1, 2 }) }, Two with { ColumnShares = PageSetup.NarrowLeft });
        Assert.NotEqual(Two with { ColumnShares = PageSetup.NarrowLeft }, Two with { ColumnShares = PageSetup.NarrowRight });
    }

    [Fact]
    public void WidthsInPointsStillReadAsThePresetTheyAre() =>
        Assert.True(new ColumnShares(new double[] { 236.1, 471.9 }).SameProportions(PageSetup.NarrowLeft) &&
                    !new ColumnShares(new double[] { 236.1, 471.9 }).SameProportions(PageSetup.NarrowRight));

    [Fact]
    public void TheWidthsTravelInTheFile()
    {
        var document = new TextDocument(new[] { new Paragraph("x") }) { PageSetup = Two with { ColumnShares = PageSetup.NarrowLeft } };
        Assert.Equal(PageSetup.NarrowLeft, DocumentFile.Deserialize(DocumentFile.Serialize(document)).PageSetup.ColumnShares);
        Assert.DoesNotContain("ColumnShares", DocumentFile.Serialize(TextDocument.FromText("x")));
    }

    [Fact]
    public void RtfColumnWidthsAreRead()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi\sectd\cols2\colsx720\colno1\colw2880\colsr720\colno2\colw5760\pard x\par}");
        Assert.Equal(new double[] { 144, 288 }, d.PageSetup.ColumnShares!.Values);
    }

    [Fact]
    public void DocxColumnWidthsAreRead()
    {
        const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        using var stream = new MemoryStream();
        using (var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var xml = $"<w:document {ns}><w:body><w:p><w:r><w:t>x</w:t></w:r></w:p>" +
                      "<w:sectPr><w:cols w:space=\"720\" w:equalWidth=\"0\"><w:col w:w=\"5760\" w:space=\"540\"/><w:col w:w=\"2880\"/></w:cols></w:sectPr>" +
                      "</w:body></w:document>";
            main.FeedData(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        }

        var setup = DocxImporter.Read(stream.ToArray()).PageSetup;
        Assert.Equal((2, 27.0), (setup.Columns, setup.ColumnSpacing));
        Assert.Equal(new double[] { 288, 144 }, setup.ColumnShares!.Values);
    }
}

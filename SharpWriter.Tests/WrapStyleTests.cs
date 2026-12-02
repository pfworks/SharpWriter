using System.Text;
using DocumentFormat.OpenXml.Packaging;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Tight and through wrapping: the file, and what the importers read.</summary>
public class WrapStyleTests
{
    // A 1×1 PNG, enough for an importer to accept a picture.
    private const string Png =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private static ImageWrapStyle StyleOf(TextDocument d) =>
        d.Paragraphs.SelectMany(p => p.Runs).First(r => r.IsImage).Image!.WrapStyle;

    [Fact]
    public void TheStyleTravelsInTheFileAndSquareIsNotWritten()
    {
        var image = new ImageContent { Data = Png, Wrap = ImageWrap.Left, WrapStyle = ImageWrapStyle.Through };
        var document = new TextDocument(new[] { new Paragraph(new[] { Run.ForImage(image), new Run("text") }, ParagraphFormat.Default) });

        Assert.Equal(ImageWrapStyle.Through, StyleOf(DocumentFile.Deserialize(DocumentFile.Serialize(document))));

        var square = new TextDocument(new[] { new Paragraph(new[] { Run.ForImage(image with { WrapStyle = ImageWrapStyle.Square }) }, ParagraphFormat.Default) });
        Assert.DoesNotContain("WrapStyle", DocumentFile.Serialize(square));
    }

    [Fact]
    public void OnlyAFloatingPictureWrapsToItsOutline()
    {
        Assert.True(new ImageContent { Wrap = ImageWrap.Right, WrapStyle = ImageWrapStyle.Tight }.WrapsToOutline);
        Assert.False(new ImageContent { Wrap = ImageWrap.None, WrapStyle = ImageWrapStyle.Tight }.WrapsToOutline);
        Assert.False(new ImageContent { Wrap = ImageWrap.Left }.WrapsToOutline);
    }

    [Theory]
    [InlineData(2, ImageWrapStyle.Square)]
    [InlineData(4, ImageWrapStyle.Tight)]
    [InlineData(5, ImageWrapStyle.Through)]
    public void RtfShapesSayHowTightly(int shpwr, ImageWrapStyle expected)
    {
        var hex = Convert.ToHexString(Convert.FromBase64String(Png));
        var rtf = @"{\rtf1\ansi\pard{\shp{\*\shpinst\shpleft0\shptop0\shpright1440\shpbottom1440\shpwr" + shpwr +
                  @"\shpwrk2{\sp{\sn pib}{\sv {\pict\pngblip\picw1\pich1 " + hex + @"}}}}}text\par}";
        var d = RtfImporter.Read(rtf);
        var image = d.Paragraphs.SelectMany(p => p.Runs).First(r => r.IsImage).Image!;
        Assert.Equal((ImageWrap.Left, expected), (image.Wrap, image.WrapStyle));
    }

    [Theory]
    [InlineData("wrapSquare", ImageWrapStyle.Square)]
    [InlineData("wrapTight", ImageWrapStyle.Tight)]
    [InlineData("wrapThrough", ImageWrapStyle.Through)]
    public void DocxAnchorsSayHowTightly(string element, ImageWrapStyle expected)
    {
        const string ns =
            "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" " +
            "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" " +
            "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
            "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
            "xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"";
        using var stream = new MemoryStream();
        using (var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var picture = main.AddImagePart(ImagePartType.Png);
            picture.FeedData(new MemoryStream(Convert.FromBase64String(Png)));
            var id = main.GetIdOfPart(picture);

            var polygon = element == "wrapSquare" ? "" :
                "<wp:wrapPolygon edited=\"0\"><wp:start x=\"0\" y=\"0\"/><wp:lineTo x=\"0\" y=\"21600\"/><wp:lineTo x=\"21600\" y=\"21600\"/><wp:lineTo x=\"0\" y=\"0\"/></wp:wrapPolygon>";
            var xml = $"<w:document {ns}><w:body><w:p><w:r><w:drawing>" +
                      "<wp:anchor simplePos=\"0\" relativeHeight=\"1\" behindDoc=\"0\" locked=\"0\" layoutInCell=\"1\" allowOverlap=\"1\">" +
                      "<wp:simplePos x=\"0\" y=\"0\"/><wp:positionH relativeFrom=\"column\"><wp:align>left</wp:align></wp:positionH>" +
                      "<wp:positionV relativeFrom=\"paragraph\"><wp:posOffset>0</wp:posOffset></wp:positionV>" +
                      "<wp:extent cx=\"914400\" cy=\"914400\"/>" +
                      $"<wp:{element} wrapText=\"right\">{polygon}</wp:{element}>" +
                      "<wp:docPr id=\"1\" name=\"Picture 1\"/>" +
                      "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic>" +
                      $"<pic:blipFill><a:blip r:embed=\"{id}\"/></pic:blipFill>" +
                      "</pic:pic></a:graphicData></a:graphic></wp:anchor></w:drawing></w:r><w:r><w:t>text</w:t></w:r></w:p></w:body></w:document>";
            main.FeedData(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        }

        var image = DocxImporter.Read(stream.ToArray()).Paragraphs.SelectMany(p => p.Runs).First(r => r.IsImage).Image!;
        Assert.Equal((ImageWrap.Left, expected), (image.Wrap, image.WrapStyle));
    }
}

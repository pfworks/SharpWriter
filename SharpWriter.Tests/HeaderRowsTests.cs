using System.Text;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Several header rows: the model, files from before they existed, and the importers.</summary>
public class HeaderRowsTests
{
    [Fact]
    public void TheOldFlagIsOneHeaderRow()
    {
        Assert.Equal(1, new TableFormat { HeaderRow = true }.HeaderRows);
        Assert.Equal(3, new TableFormat { HeaderRows = 3, HeaderRow = true }.HeaderRows);
        Assert.Equal(0, (new TableFormat { HeaderRows = 3 } with { HeaderRow = false }).HeaderRows);
        Assert.True(new TableFormat { HeaderRows = 2 }.HeaderRow);
    }

    [Fact]
    public void OnlyTheTopRowsAreHeaderRows()
    {
        var format = new TableFormat { HeaderRows = 2 };
        Assert.Equal(new[] { true, true, false }, new[] { 0, 1, 2 }.Select(format.IsHeaderRow));
        Assert.False(format.IsHeaderRow(-1));
    }

    private static TableFormat TableOf(TextDocument d) => d.Paragraphs.First(p => p.Format.InTable).Format.Table!;

    [Fact]
    public void AFileFromBeforeSeveralRowsStillHasItsHeader()
    {
        var document = TextDocument.FromText("before");
        document.Insert(document.Length, TableOperations.BuildTable(1, 3, 2));
        var region = document.Tables()[0];
        var (start, length) = document.SpanOf(region);
        document.Replace(start, length, TableOperations.WithFormat(region, document.Paragraphs, region.Format with { HeaderRows = 2 }));

        var json = DocumentFile.Serialize(document);
        Assert.Equal(2, TableOf(DocumentFile.Deserialize(json)).HeaderRows);

        // As 8.x wrote it: the flag alone.
        var old = json.Replace("\"HeaderRows\": 2,", "");
        Assert.DoesNotContain("HeaderRows", old);
        Assert.Equal(1, TableOf(DocumentFile.Deserialize(old)).HeaderRows);
    }

    [Fact]
    public void RtfHeaderRowsAreCountedFromTheTop()
    {
        const string row = @"\cellx2000\pard\intbl x\cell\row";
        var d = RtfImporter.Read(@"{\rtf1\ansi\trowd\trhdr" + row + @"\trowd\trhdr" + row + @"\trowd" + row + @"\trowd\trhdr" + row + @"\pard after\par}");
        Assert.Equal(2, TableOf(d).HeaderRows);
    }

    [Fact]
    public void DocxHeaderRowsAreCountedFromTheTop()
    {
        const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        static string Row(bool header) =>
            "<w:tr>" + (header ? "<w:trPr><w:tblHeader/></w:trPr>" : "") + "<w:tc><w:p><w:r><w:t>x</w:t></w:r></w:p></w:tc></w:tr>";

        using var stream = new MemoryStream();
        using (var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var xml = $"<w:document {ns}><w:body><w:tbl><w:tblGrid><w:gridCol w:w=\"2000\"/></w:tblGrid>" +
                      Row(true) + Row(true) + Row(true) + Row(false) + Row(true) +
                      "</w:tbl><w:p/></w:body></w:document>";
            main.FeedData(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        }

        Assert.Equal(3, TableOf(DocxImporter.Read(stream.ToArray())).HeaderRows);
    }
}

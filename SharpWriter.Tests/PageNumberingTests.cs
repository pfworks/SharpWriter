using System.Text;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Page numbers restarting per section: the count, the file, and the importers.</summary>
public class PageNumberingTests
{
    private static SectionRegion Region(int index, int? start) =>
        new(index, index, index, new SectionFormat { PageNumberStart = start },
            PageFurniture.Empty, PageFurniture.Empty, SectionStart.NextPage);

    private static string Numbers(int[] pageSections, params int?[] starts) =>
        string.Join(" ", PageNumbering.Number(pageSections, starts.Select((s, i) => Region(i, s)).ToList()));

    [Fact]
    public void WithoutRestartsPagesCountFromOne() =>
        Assert.Equal("1 2 3 4", Numbers(new[] { 0, 0, 1, 1 }, null, null));

    [Fact]
    public void ASectionThatRestartsSetsItsFirstPagesNumber() =>
        Assert.Equal("1 2 1 2 3", Numbers(new[] { 0, 0, 1, 1, 1 }, null, 1));

    [Fact]
    public void TheFirstSectionCanStartAnywhere() =>
        Assert.Equal("5 6 7 8", Numbers(new[] { 0, 0, 1, 1 }, 5, null));

    [Fact]
    public void ZeroIsAllowedAndLaterSectionsCarryOn() =>
        Assert.Equal("1 0 1 2", Numbers(new[] { 0, 1, 1, 2 }, null, 0, null));

    [Fact]
    public void ASectionWithNoPageOfItsOwnRestartsNothing() =>
        // Section 1 shares section 0's page (a continuous break) and ends there.
        Assert.Equal("1 2 3", Numbers(new[] { 0, 0, 2 }, null, 7, null));

    [Fact]
    public void TheStartTravelsInTheFileOnEveryKindOfSection()
    {
        var paragraphs = TextDocument.FromText("a\nb").Paragraphs.ToList();
        paragraphs[0] = paragraphs[0].WithFormat(paragraphs[0].Format with
        {
            SectionEnd = new SectionFormat { PageNumberStart = 3 },
        });
        var document = new TextDocument(paragraphs) { FinalSection = new SectionFormat { PageNumberStart = 0 } };

        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal(new int?[] { 3, 0 }, back.Sections().Select(s => s.Format.PageNumberStart).ToArray());

        var plain = DocumentFile.Deserialize(DocumentFile.Serialize(TextDocument.FromText("a")));
        Assert.Null(plain.FinalSection.PageNumberStart);
        Assert.DoesNotContain("PageNumberStart", DocumentFile.Serialize(TextDocument.FromText("a")));
    }

    [Fact]
    public void RtfRestartsAreRead()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi\sectd\pard one\sect\sectd\pgnrestart\pgnstarts4\pard two\sect\sectd\pgnstarts9\pard three\par}");
        Assert.Equal(new int?[] { null, 4, null }, d.Sections().Select(s => s.Format.PageNumberStart).ToArray());
    }

    [Fact]
    public void DocxRestartsAreRead()
    {
        const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        using var stream = new MemoryStream();
        using (var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var xml = $"<w:document {ns}><w:body>" +
                      "<w:p><w:pPr><w:sectPr><w:pgNumType w:start=\"12\"/></w:sectPr></w:pPr><w:r><w:t>one</w:t></w:r></w:p>" +
                      "<w:p><w:r><w:t>two</w:t></w:r></w:p><w:sectPr><w:pgNumType w:fmt=\"lowerRoman\"/></w:sectPr>" +
                      "</w:body></w:document>";
            main.FeedData(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        }

        var d = DocxImporter.Read(stream.ToArray());
        Assert.Equal(new int?[] { 12, null }, d.Sections().Select(s => s.Format.PageNumberStart).ToArray());
        Assert.Equal(new[] { PageNumberFormat.Decimal, PageNumberFormat.LowerRoman },
                     d.Sections().Select(s => s.Format.PageNumberFormat).ToArray());
    }

    [Theory]
    [InlineData(1, PageNumberFormat.Decimal, "1")]
    [InlineData(4, PageNumberFormat.LowerRoman, "iv")]
    [InlineData(1994, PageNumberFormat.UpperRoman, "MCMXCIV")]
    [InlineData(5000, PageNumberFormat.UpperRoman, "MMMMM")]
    [InlineData(1, PageNumberFormat.LowerLetter, "a")]
    [InlineData(26, PageNumberFormat.UpperLetter, "Z")]
    [InlineData(27, PageNumberFormat.LowerLetter, "aa")]
    [InlineData(54, PageNumberFormat.UpperLetter, "BBB")]
    [InlineData(0, PageNumberFormat.LowerRoman, "0")]
    public void NumbersAreWrittenAsTheSectionAsks(int number, PageNumberFormat format, string expected) =>
        Assert.Equal(expected, PageNumbering.Format(number, format));

    [Fact]
    public void TheFieldShowsTheWrittenNumber() =>
        Assert.Equal("Page ix of 12", PageFields.Expand("Page {page} of {pages}",
            new PageFieldContext(9, 12, "doc", DateTime.Now) { PageText = "ix" }));

    [Fact]
    public void TheFormatTravelsInTheFileAndFiguresAreNotWritten()
    {
        var paragraphs = TextDocument.FromText("a\nb").Paragraphs.ToList();
        paragraphs[0] = paragraphs[0].WithFormat(paragraphs[0].Format with
        {
            SectionEnd = new SectionFormat { PageNumberFormat = PageNumberFormat.LowerRoman },
        });
        var document = new TextDocument(paragraphs) { FinalSection = new SectionFormat { PageNumberFormat = PageNumberFormat.UpperLetter } };

        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal(new[] { PageNumberFormat.LowerRoman, PageNumberFormat.UpperLetter },
                     back.Sections().Select(s => s.Format.PageNumberFormat).ToArray());
        Assert.DoesNotContain("PageNumberFormat", DocumentFile.Serialize(TextDocument.FromText("a")));
    }

    [Fact]
    public void RtfFormatsAreRead()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi\sectd\pgnlcrm\pard one\sect\sectd\pard two\sect\sectd\pgnucltr\pard three\par}");
        Assert.Equal(new[] { PageNumberFormat.LowerRoman, PageNumberFormat.Decimal, PageNumberFormat.UpperLetter },
                     d.Sections().Select(s => s.Format.PageNumberFormat).ToArray());
    }
}

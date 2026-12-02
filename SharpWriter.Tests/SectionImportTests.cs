using System.Text;
using DocumentFormat.OpenXml.Packaging;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Sections and page setup as each importer reads them from what other programs write.</summary>
public class SectionImportTests
{
    private static string Shape(TextDocument d) =>
        string.Join(" ", d.Sections().Select(s =>
            $"[{s.FirstParagraph}-{s.LastParagraph}]{s.Start} {s.Setup.Paper.Name} {s.Setup.Orientation} " +
            $"h={s.Header.Center}{(s.Format.HeaderLinked ? "(linked)" : "")}"));

    // ---- RTF -----------------------------------------------------------------

    [Fact]
    public void RtfSectionsTakeTheirPagesAndHeadersFromSectd()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi\paperw12240\paperh15840\margl1440\margr1440" +
                                 @"\sectd{\header\pard\qc One\par}\pard first\sect" +
                                 @"\sectd\sbknone\pgwsxn16838\pghsxn11906\marglsxn1080{\header\pard\qc Two\par}\pard second\sect" +
                                 @"\sectd\pard third\par}");

        Assert.Equal("first|second|third", string.Join("|", d.Paragraphs.Select(p => p.Text)));
        Assert.Equal("[0-0]NextPage Letter Portrait h=One [1-1]Continuous A4 Landscape h=Two [2-2]NextPage Letter Portrait h=Two(linked)",
                     Shape(d));
        Assert.Equal(54, d.Sections()[1].Setup.MarginLeft);
        Assert.Equal(72, d.Sections()[2].Setup.MarginLeft);   // \sectd went back to the document's
    }

    [Fact]
    public void RtfColumnsAreASectionsOwn()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi\sectd\cols2\colsx360\pard two\sect\sectd\pard one\sect\sectd\cols3\pard three\par}");
        var sections = d.Sections();
        Assert.Equal((2, 18.0), (sections[0].Setup.Columns, sections[0].Setup.ColumnSpacing));
        Assert.Equal(1, sections[1].Setup.Columns);                                 // \sectd reset them
        Assert.Equal((3, 36.0), (sections[2].Setup.Columns, sections[2].Setup.ColumnSpacing));   // RTF's default gap
    }

    [Fact]
    public void AnRtfPageOfNoStandardSizeKeepsItsSize()
    {
        var setup = RtfImporter.Read(@"{\rtf1\ansi\paperw10080\paperh14400\pard x\par}").PageSetup;
        Assert.Equal((504.0, 720.0), (setup.PageWidth, setup.PageHeight));
        Assert.Equal("7 \u00D7 10 in", setup.Paper.Name);
    }

    [Fact]
    public void AnRtfFileThatSaysNothingOfItsPageGetsTheDefault()
    {
        var fallback = new PageSetup { Paper = PaperSize.A5, MarginLeft = 36 };
        Assert.Equal(fallback.Sanitized(), RtfImporter.Read(Encoding.ASCII.GetBytes(@"{\rtf1\ansi\pard x\par}"), fallback).PageSetup);
    }

    // ---- DOCX ----------------------------------------------------------------

    private const string Ns =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" " +
        "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";

    private static byte[] Docx(Func<MainDocumentPart, string> body)
    {
        using var stream = new MemoryStream();
        using (var package = WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var xml = $"<w:document {Ns}><w:body>{body(main)}</w:body></w:document>";
            main.FeedData(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        }
        return stream.ToArray();
    }

    private static string HeaderPartId(MainDocumentPart main, string text)
    {
        var part = main.AddNewPart<HeaderPart>();
        part.FeedData(new MemoryStream(Encoding.UTF8.GetBytes(
            $"<w:hdr {Ns}><w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr><w:r><w:t>{text}</w:t></w:r></w:p></w:hdr>")));
        return main.GetIdOfPart(part);
    }

    [Fact]
    public void DocxSectionsEndAtParagraphsCarryingSectionProperties()
    {
        var bytes = Docx(main =>
        {
            var one = HeaderPartId(main, "One");
            return
                "<w:p><w:r><w:t>first</w:t></w:r></w:p>" +
                "<w:p><w:pPr><w:sectPr>" +
                $"<w:headerReference w:type=\"default\" r:id=\"{one}\"/>" +
                "<w:pgSz w:w=\"12240\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\"/>" +
                "</w:sectPr></w:pPr><w:r><w:t>end of one</w:t></w:r></w:p>" +
                "<w:p><w:r><w:t>second</w:t></w:r></w:p>" +
                "<w:sectPr><w:type w:val=\"continuous\"/>" +
                "<w:pgSz w:w=\"16838\" w:h=\"11906\" w:orient=\"landscape\"/><w:pgMar w:top=\"-720\" w:right=\"1080\" w:bottom=\"720\" w:left=\"1080\"/>" +
                "</w:sectPr>";
        });

        var d = DocxImporter.Read(bytes);
        Assert.Equal("first|end of one|second", string.Join("|", d.Paragraphs.Select(p => p.Text)));
        Assert.Equal("[0-1]NextPage Letter Portrait h=One [2-2]Continuous A4 Landscape h=One(linked)", Shape(d));
        Assert.Equal((54.0, 36.0), (d.PageSetup.MarginLeft, d.PageSetup.MarginTop));   // a negative top is its size
    }

    [Fact]
    public void DocxColumnsAreRead()
    {
        var bytes = Docx(_ => "<w:p><w:r><w:t>x</w:t></w:r></w:p><w:sectPr><w:cols w:num=\"3\" w:space=\"540\"/></w:sectPr>");
        var setup = DocxImporter.Read(bytes).PageSetup;
        Assert.Equal((3, 27.0), (setup.Columns, setup.ColumnSpacing));
    }

    [Fact]
    public void ADocxSectionWithAnEmptyHeaderOfItsOwnIsNotLinked()
    {
        var bytes = Docx(main =>
        {
            var one = HeaderPartId(main, "One");
            var blank = HeaderPartId(main, "");
            return
                $"<w:p><w:pPr><w:sectPr><w:headerReference w:type=\"default\" r:id=\"{one}\"/></w:sectPr></w:pPr></w:p>" +
                "<w:p><w:r><w:t>second</w:t></w:r></w:p>" +
                $"<w:sectPr><w:headerReference w:type=\"default\" r:id=\"{blank}\"/></w:sectPr>";
        });

        var second = DocxImporter.Read(bytes).Sections()[1];
        Assert.False(second.Format.HeaderLinked);
        Assert.True(second.Header.IsEmpty);
    }
}

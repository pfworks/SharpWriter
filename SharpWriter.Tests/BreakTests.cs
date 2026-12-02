using System.Text;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Page and column breaks: how edits carry them, the file, and the importers.</summary>
public class BreakTests
{
    /// <summary>"one", "two", "three", with a page break before "two".</summary>
    private static TextDocument Broken()
    {
        var paragraphs = TextDocument.FromText("one\ntwo\nthree").Paragraphs.ToList();
        paragraphs[1] = paragraphs[1].WithFormat(paragraphs[1].Format with { BreakBefore = BreakKind.Page });
        return new TextDocument(paragraphs);
    }

    private static string Breaks(TextDocument d) =>
        string.Join("|", d.Paragraphs.Select(p => p.Text + (p.Format.BreakBefore == BreakKind.None ? "" : $"<{p.Format.BreakBefore}>")));

    [Fact]
    public void EnterAtTheStartOfABrokenParagraphLeavesTheBreakAboveBoth()
    {
        var d = Broken();
        d.Replace(4, 0, DocumentFragment.ParagraphBreak(d.Paragraphs[1].Format));
        Assert.Equal("one|<Page>|two|three", Breaks(d));
    }

    [Fact]
    public void EnterAtTheEndOfABrokenParagraphMakesOneWithoutABreak()
    {
        var d = Broken();
        d.Replace(7, 0, DocumentFragment.ParagraphBreak(d.Paragraphs[1].Format));
        Assert.Equal("one|two<Page>||three", Breaks(d));
    }

    [Fact]
    public void JoiningTheParagraphsAcrossTheBreakRemovesIt()
    {
        var d = Broken();
        d.Replace(3, 1, DocumentFragment.Empty);    // the mark between "one" and "two"
        Assert.Equal("onetwo|three", Breaks(d));
    }

    [Fact]
    public void DeletingFromTheStartOfABrokenParagraphKeepsTheBreak()
    {
        var d = Broken();
        d.Replace(4, 2, DocumentFragment.Empty);    // "tw"
        Assert.Equal("one|o<Page>|three", Breaks(d));
    }

    [Fact]
    public void UndoPutsADeletedBreakBack()
    {
        var d = Broken();
        var undo = new UndoStack();
        undo.Apply(d, 3, 1, DocumentFragment.Empty, 3);
        undo.Undo(d);
        Assert.Equal("one|two<Page>|three", Breaks(d));
    }

    [Fact]
    public void PastedTextNeverBringsABreak()
    {
        var d = Broken();
        d.Replace(13, 0, DocumentFragment.FromText("x\ny", null, d.Paragraphs[1].Format));
        Assert.Equal("one|two<Page>|threex|y", Breaks(d));
    }

    [Fact]
    public void ARemovedBreakComesBackWithUndo()
    {
        // As Backspace at the start of the paragraph does it: a format change.
        var d = Broken();
        var undo = new UndoStack();
        var before = d.Extract(4, 3).AsAuthoritative();
        d.MapParagraphFormat(4, 0, f => f with { BreakBefore = BreakKind.None });
        var after = d.Extract(4, 3).AsAuthoritative();
        d.Replace(4, 3, before);
        undo.Apply(d, 4, 3, after, 4);
        Assert.Equal("one|two|three", Breaks(d));

        undo.Undo(d);
        Assert.Equal("one|two<Page>|three", Breaks(d));
    }

    [Fact]
    public void BreaksAndTheColumnRuleTravelInTheFile()
    {
        var paragraphs = Broken().Paragraphs.ToList();
        paragraphs[2] = paragraphs[2].WithFormat(paragraphs[2].Format with { BreakBefore = BreakKind.Column });
        var document = new TextDocument(paragraphs) { PageSetup = PageSetup.Default with { Columns = 2, LineBetween = true } };

        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal("one|two<Page>|three<Column>", Breaks(back));
        Assert.True(back.PageSetup.LineBetween);
        Assert.DoesNotContain("BreakBefore", DocumentFile.Serialize(TextDocument.FromText("plain")));
        Assert.DoesNotContain("LineBetween", DocumentFile.Serialize(TextDocument.FromText("plain")));
    }

    [Fact]
    public void RtfBreaksSplitOrPrecedeParagraphs()
    {
        var d = RtfImporter.Read(
            @"{\rtf1\ansi\sectd\cols2\linebetcol\pard one\page two\par\pard\column three\par\pard\pagebb four\par" +
            @"\trowd\cellx2000\pard\intbl cell\page\cell\row\pard five\par}");
        Assert.Equal("one|two<Page>|three<Column>|four<Page>|cell|five", Breaks(d));
        Assert.True(d.PageSetup.LineBetween);
    }

    [Fact]
    public void DocxBreaksSplitOrPrecedeParagraphs()
    {
        const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        using var stream = new MemoryStream();
        using (var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var xml = $"<w:document {ns}><w:body>" +
                      "<w:p><w:r><w:t>one</w:t><w:br w:type=\"page\"/><w:t>two</w:t></w:r></w:p>" +
                      "<w:p><w:r><w:br w:type=\"column\"/><w:t>three</w:t></w:r></w:p>" +
                      "<w:p><w:pPr><w:pageBreakBefore/></w:pPr><w:r><w:t>four</w:t></w:r></w:p>" +
                      "<w:p><w:r><w:t>five</w:t><w:br/><w:t>six</w:t><w:br w:type=\"page\"/></w:r></w:p>" +
                      "<w:tbl><w:tr><w:tc><w:p><w:r><w:br w:type=\"page\"/><w:t>cell</w:t></w:r></w:p></w:tc></w:tr></w:tbl>" +
                      "<w:sectPr><w:cols w:num=\"2\" w:sep=\"1\"/></w:sectPr>" +
                      "</w:body></w:document>";
            main.FeedData(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        }

        var d = DocxImporter.Read(stream.ToArray());
        // (A table is always followed by a paragraph.)
        Assert.Equal("one|two<Page>|three<Column>|four<Page>|five" + TextDocument.LineBreak + "six|<Page>|cell|", Breaks(d));
        Assert.True(d.PageSetup.LineBetween);
    }

    [Fact]
    public void A_break_at_the_top_of_a_new_page_section_is_redundant()
    {
        // #Writer ignores it; Word would obey it and leave a blank page, so the writers leave it out.
        var next = new Paragraph("end of one", null, ParagraphFormat.Default with { SectionEnd = new SectionFormat { Break = SectionStart.NextPage } });
        var continuous = new Paragraph("end of two", null, ParagraphFormat.Default with { SectionEnd = new SectionFormat { Break = SectionStart.Continuous } });
        var broken = ParagraphFormat.Default with { BreakBefore = BreakKind.Page };
        var a = new Paragraph("starts a new page anyway", null, broken);
        var b = new Paragraph("follows a continuous break", null, broken);
        var c = new Paragraph("mid-section", null, broken);
        var found = Sections.RedundantBreaks(new[] { next, a, continuous, b, c });
        Assert.Contains(a, found);
        Assert.DoesNotContain(b, found);
        Assert.DoesNotContain(c, found);
    }
}

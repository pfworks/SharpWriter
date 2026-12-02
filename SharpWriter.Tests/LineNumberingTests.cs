using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 54: line numbers as Word's (FEATURES.md, Phase 54).</summary>
public class LineNumberingTests
{
    private static string Numbers(LineNumbering numbering, params (int Page, int Section)[] lines) =>
        string.Join(" ", LineNumbering.Number(lines.Select(l => (l.Page, l.Section, numbering)).ToList()).Select(n => n?.ToString() ?? "-"));

    [Fact]
    public void Each_page_starts_again_each_section_and_continuous_do_not()
    {
        var lines = new[] { (0, 0), (0, 0), (1, 0), (1, 0), (2, 1), (2, 1) };
        Assert.Equal("1 2 1 2 1 2", Numbers(new LineNumbering(), lines));
        Assert.Equal("1 2 3 4 1 2", Numbers(new LineNumbering { Restart = LineNumberRestart.EachSection }, lines));
        Assert.Equal("1 2 3 4 5 6", Numbers(new LineNumbering { Restart = LineNumberRestart.Continuous }, lines));
    }

    [Fact]
    public void Count_by_shows_every_nth_from_the_start_number()
    {
        var lines = Enumerable.Range(0, 9).Select(_ => (0, 0)).ToArray();
        Assert.Equal("- - 5 - - - - 10 -", Numbers(new LineNumbering { Start = 3, CountBy = 5 }, lines));
    }

    [Fact]
    public void Kept_to_what_Word_allows()
    {
        var odd = new LineNumbering { Start = 0, CountBy = 500, Distance = -4 }.Sanitized();
        Assert.Equal((1, 100, 0.0), (odd.Start, odd.CountBy, odd.Distance));
        Assert.Equal(18, new LineNumbering().EffectiveDistance);   // Auto: a quarter inch
    }

    [Fact]
    public void Word_s_lnNumType_and_suppressLineNumbers_are_read()
    {
        // As Word wrote them: start one less than the first number, the distance in twips.
        var d = DocxImporterTests.Docx(
            """<w:p><w:r><w:t>One</w:t></w:r></w:p><w:p><w:pPr><w:suppressLineNumbers/></w:pPr><w:r><w:t>Two</w:t></w:r></w:p>""",
            section: """<w:lnNumType w:countBy="5" w:start="2" w:distance="720" w:restart="newSection"/>""");
        var read = DocxImporter.Read(d);
        Assert.Equal(new LineNumbering { Start = 3, CountBy = 5, Distance = 36, Restart = LineNumberRestart.EachSection }, read.FinalSection.LineNumbers);
        Assert.Equal(new[] { false, true }, read.Paragraphs.Take(2).Select(p => p.Format.SuppressLineNumbers));
        var plain = DocxImporter.Read(DocxImporterTests.Docx("<w:p/>", section: """<w:lnNumType w:countBy="1" w:restart="continuous"/>"""));
        Assert.Equal(new LineNumbering { Restart = LineNumberRestart.Continuous }, plain.FinalSection.LineNumbers);
        Assert.Null(DocxImporter.Read(DocxImporterTests.Docx("<w:p/>")).FinalSection.LineNumbers);
    }

    [Fact]
    public void Word_s_rtf_line_numbers_are_read()
    {
        // As Word wrote them: \linemod5\linex720\linestarts3; each page when it says nothing more.
        var d = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Calibri;}}\sectd\linemod5\linex720\linestarts3\pard One\par\pard\noline Two\par}");
        Assert.Equal(new LineNumbering { Start = 3, CountBy = 5, Distance = 36 }, d.FinalSection.LineNumbers);
        Assert.Equal(new[] { false, true }, d.Paragraphs.Take(2).Select(p => p.Format.SuppressLineNumbers));
        Assert.Equal(LineNumberRestart.Continuous, RtfImporter.Read(@"{\rtf1\ansi\sectd\linemod1\linecont\pard One\par}").FinalSection.LineNumbers!.Restart);
        Assert.Null(RtfImporter.Read(@"{\rtf1\ansi\pard One\par}").FinalSection.LineNumbers);
    }

    [Fact]
    public void Kept_in_swdoc()
    {
        var document = new TextDocument(new[] { new Paragraph("One"), new Paragraph(new[] { new Run("Two") }, ParagraphFormat.Default with { SuppressLineNumbers = true }) });
        document.FinalSection = document.FinalSection with { LineNumbers = new LineNumbering { CountBy = 10, Restart = LineNumberRestart.EachSection } };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal(document.FinalSection.LineNumbers, back.FinalSection.LineNumbers);
        Assert.True(back.Paragraphs[1].Format.SuppressLineNumbers);
    }
}

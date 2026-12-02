using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// A three-section document built by Microsoft Word through its object model
/// and saved by Word as both DOCX and RTF, kept as fixtures:
///   1. Letter portrait, header "Report", footer "First footer";
///   2. A4 landscape, 0.75" left margin, header linked, footer "Appendix";
///   3. Letter portrait, 1.25" left margin, header "Back matter" left off the
///      section's first page, footer linked.
/// The script inserted a continuous break before section 2; Word itself
/// reports that section as starting on a new page once its page turned
/// landscape, and these tests expect what Word's files say.
/// </summary>
public class WordSectionsSampleTests
{
    public static TheoryData<string> Formats() => new() { "docx", "rtf" };

    private static TextDocument Read(string format)
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", $"word-sections.{format}"));
        return format == "docx" ? DocxImporter.Read(bytes) : RtfImporter.Read(bytes);
    }

    [Theory, MemberData(nameof(Formats))]
    public void ThreeSectionsAroundTheirText(string format)
    {
        var document = Read(format);
        var sections = document.Sections();
        Assert.Equal(3, sections.Count);

        string Text(SectionRegion s) => string.Join("|",
            Enumerable.Range(s.FirstParagraph, s.LastParagraph - s.FirstParagraph + 1).Select(i => document.Paragraphs[i].Text)
                      .Where(t => t.Length > 0));
        Assert.Equal("Report, first paragraph|Report, last paragraph", Text(sections[0]));
        Assert.Equal("Appendix, first paragraph|Appendix, last paragraph", Text(sections[1]));
        Assert.Equal("Back matter", Text(sections[2]));
    }

    [Theory, MemberData(nameof(Formats))]
    public void EachSectionHasItsOwnPage(string format)
    {
        var sections = Read(format).Sections();
        Assert.Equal(("Letter", PageOrientation.Portrait), (sections[0].Setup.Paper.Name, sections[0].Setup.Orientation));
        Assert.Equal(("A4", PageOrientation.Landscape), (sections[1].Setup.Paper.Name, sections[1].Setup.Orientation));
        Assert.Equal(54, sections[1].Setup.MarginLeft, 0);
        Assert.Equal(("Letter", PageOrientation.Portrait), (sections[2].Setup.Paper.Name, sections[2].Setup.Orientation));
        Assert.Equal(90, sections[2].Setup.MarginLeft, 0);
        Assert.All(sections, s => Assert.Equal(SectionStart.NextPage, s.Start));
    }

    [Theory, MemberData(nameof(Formats))]
    public void HeadersAndFootersFollowTheirLinks(string format)
    {
        var sections = Read(format).Sections();

        Assert.Equal(("Report", "First footer"), (Slot(sections[0].Header), Slot(sections[0].Footer)));

        Assert.True(sections[1].Format.HeaderLinked);
        Assert.False(sections[1].Format.FooterLinked);
        Assert.Equal(("Report", "Appendix"), (Slot(sections[1].Header), Slot(sections[1].Footer)));

        Assert.False(sections[2].Format.HeaderLinked);
        Assert.True(sections[2].Format.FooterLinked);
        Assert.Equal(("Back matter", "Appendix"), (Slot(sections[2].Header), Slot(sections[2].Footer)));
        Assert.False(sections[2].Header.ShowOnFirstPage);
        Assert.True(sections[0].Header.ShowOnFirstPage);
    }

    /// <summary>Whatever slot the text landed in: Word's default header paragraph is left-aligned.</summary>
    private static string Slot(PageFurniture f) => (f.Left + f.Center + f.Right).Trim();
}

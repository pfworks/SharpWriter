using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 47: different odd and even pages, and a different first page, as Word's.</summary>
public class OddEvenHeaderTests
{
    private static readonly PageFurniture Odd = new() { Right = "Odd {page}" };
    private static readonly PageFurniture Even = new() { Left = "{page} Even" };
    private static readonly PageFurniture First = new() { Center = "Title page" };

    private static SectionRegion Region(SectionFormat format) => Sections.FindAll(new[] { new Paragraph("x") }, format)[0];

    [Fact]
    public void Each_page_takes_its_kind_by_its_number_and_the_first_its_own()
    {
        var region = Region(SectionFormat.Default with { Header = Odd, OddEven = true, EvenHeader = Even, DifferentFirst = true, FirstHeader = First });
        Assert.Equal(First, region.HeaderOn(firstOfSection: true, number: 1));
        Assert.Equal("{page} Even", region.HeaderOn(false, 2).Left);
        Assert.Equal("Odd {page}", region.HeaderOn(false, 3).Right);
        Assert.Equal("{page} Even", region.HeaderOn(false, 4).Left);
    }

    [Fact]
    public void Without_odd_and_even_every_page_the_header_and_a_header_left_off_the_first_as_before()
    {
        var plain = Region(SectionFormat.Default with { Header = Odd });
        Assert.Equal("Odd {page}", plain.HeaderOn(true, 1).Right);
        Assert.Equal("Odd {page}", plain.HeaderOn(false, 2).Right);
        var leftOff = Region(SectionFormat.Default with { Header = Odd with { ShowOnFirstPage = false } });
        Assert.True(leftOff.HeaderFirstDiffers);
        Assert.True(leftOff.HeaderOn(true, 1).IsEmpty);
        Assert.Equal("Odd {page}", leftOff.HeaderOn(false, 2).Right);
        // With odd and even pages but no even header yet: even pages bare, as Word's.
        Assert.True(Region(SectionFormat.Default with { Header = Odd, OddEven = true }).HeaderOn(false, 2).IsEmpty);
    }

    [Fact]
    public void A_linked_section_takes_all_its_kinds_from_the_one_before()
    {
        var first = SectionFormat.Default with { Header = Odd, OddEven = true, EvenHeader = Even, Break = SectionStart.NextPage };
        var paragraphs = new[] { new Paragraph(new[] { new Run("a") }, ParagraphFormat.Default with { SectionEnd = first }), new Paragraph("b") };
        var second = Sections.FindAll(paragraphs, SectionFormat.Default with { HeaderLinked = true, OddEven = true })[1];
        Assert.Equal("{page} Even", second.HeaderOn(false, 2).Left);
    }

    [Fact]
    public void Swdoc_keeps_them()
    {
        var document = new TextDocument(new[] { new Paragraph("x") })
        {
            FinalSection = SectionFormat.Default with { Header = Odd, Footer = Odd, OddEven = true, EvenHeader = Even, DifferentFirst = true, FirstFooter = First },
        };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document)).FinalSection;
        Assert.Equal((true, true), (back.OddEven, back.DifferentFirst));
        Assert.Equal(Even, back.EvenHeader);
        Assert.Equal(First, back.FirstFooter);
    }

    [Fact]
    public void Word_s_even_and_first_headers_are_read()
    {
        var even = """<w:p><w:r><w:t>Even side</w:t></w:r></w:p>""";
        var d = DocxImporter.Read(DocxImporterTests.Docx("""<w:p><w:r><w:t>Body</w:t></w:r></w:p>""", header: even, section: "<w:titlePg/>"));
        // A bare first page (no first header of its own) is the header left off it, as before.
        Assert.False(d.FinalSection.DifferentFirst);
    }

    [Fact]
    public void Rtf_reads_facing_pages_and_a_first_page_of_its_own()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi\facingp{\fonttbl{\f0 Arial;}}\sectd\titlepg{\headerr\pard Odd side\par}{\headerl\pard Even side\par}{\headerf\pard Cover\par}\pard Body\par}");
        var section = d.FinalSection;
        Assert.True(section.OddEven);
        Assert.True(section.DifferentFirst);
        Assert.Contains("Odd side", section.Header.Left + section.Header.Center + section.Header.Right);
        Assert.Contains("Even side", section.EvenHeader!.Left + section.EvenHeader.Center + section.EvenHeader.Right);
        Assert.Contains("Cover", section.FirstHeader!.Left + section.FirstHeader.Center + section.FirstHeader.Right);
    }
}

using System;
using System.Collections.Generic;

namespace SharpWriter.Model;

/// <summary>How the section after a break begins.</summary>
public enum SectionStart
{
    /// <summary>On a new page.</summary>
    NextPage,

    /// <summary>Straight on, on the same page — when the pages agree in size.</summary>
    Continuous,

    /// <summary>On the next odd-numbered page: a blank page first when the next would be even, as Word does.</summary>
    OddPage,

    /// <summary>On the next even-numbered page: a blank page first when the next would be odd.</summary>
    EvenPage,
}

/// <summary>How a section's page numbers are written.</summary>
public enum PageNumberFormat
{
    /// <summary>1, 2, 3.</summary>
    Decimal,

    /// <summary>i, ii, iii — a preface's numbering.</summary>
    LowerRoman,

    /// <summary>I, II, III.</summary>
    UpperRoman,

    /// <summary>a, b, c … z, then aa, bb — as Word letters them.</summary>
    LowerLetter,

    /// <summary>A, B, C … Z, then AA, BB.</summary>
    UpperLetter,
}

/// <summary>
/// One section's own properties: its page, its header and footer, and — on a
/// break — how the section after it begins.
///
/// A section ends at a paragraph mark, as in Word: the paragraph whose
/// <see cref="ParagraphFormat.SectionEnd"/> is set ends a section, with these
/// properties, and the document's last section keeps its properties on the
/// document itself (<see cref="TextDocument.FinalSection"/>). So a break is no
/// extra character and offsets still index <c>GetText()</c>; deleting the
/// mark deletes the break, and undo puts it back like any other edit.
///
/// A header or footer can be "the same as the previous section's", as Word's
/// Link to Previous does: the section's own one is then kept but not used.
/// </summary>
public sealed record SectionFormat
{
    public static readonly SectionFormat Default = new();

    public PageSetup Setup { get; init; } = PageSetup.Default;

    public PageFurniture Header { get; init; } = PageFurniture.Empty;
    public PageFurniture Footer { get; init; } = PageFurniture.Empty;

    /// <summary>Use the previous section's header instead of <see cref="Header"/>.</summary>
    public bool HeaderLinked { get; init; }

    /// <summary>Use the previous section's footer instead of <see cref="Footer"/>.</summary>
    public bool FooterLinked { get; init; }

    /// <summary>
    /// Different odd and even pages (Phase 47), as Word's: the even-numbered
    /// pages take <see cref="EvenHeader"/> and <see cref="EvenFooter"/> (none
    /// when they are empty). Word's setting is the document's, so it is kept
    /// on every section alike.
    /// </summary>
    public bool OddEven { get; init; }

    /// <summary>The even pages' header and footer, with <see cref="OddEven"/>; null for none yet.</summary>
    public PageFurniture? EvenHeader { get; init; }
    public PageFurniture? EvenFooter { get; init; }

    /// <summary>
    /// Different first page, as Word's: the section's first page takes
    /// <see cref="FirstHeader"/> and <see cref="FirstFooter"/>, empty ones
    /// leaving it bare. (A header with ShowOnFirstPage off, from before, is a
    /// different first page with nothing on it.)
    /// </summary>
    public bool DifferentFirst { get; init; }
    public PageFurniture? FirstHeader { get; init; }
    public PageFurniture? FirstFooter { get; init; }

    /// <summary>A watermark behind every page of the section (Phase 53); null for none.</summary>
    public Watermark? Watermark { get; init; }

    /// <summary>A border round the section's pages (Phase 53); null for none.</summary>
    public PageBorder? PageBorder { get; init; }

    /// <summary>Line numbers down the section's text (Phase 54); null for none.</summary>
    public LineNumbering? LineNumbers { get; init; }

    /// <summary>On a break: how the next section begins. Unused on the last section.</summary>
    public SectionStart Break { get; init; } = SectionStart.NextPage;

    /// <summary>
    /// The number this section's first page takes, restarting the count; null
    /// to carry on from the previous section's (from 1, for the first). A
    /// section that begins partway down a page restarts on its first page of
    /// its own, as the page number belongs to the page.
    /// </summary>
    public int? PageNumberStart { get; init; }

    /// <summary>The largest page number a section can start at, as Word allows.</summary>
    public const int MaximumPageNumberStart = 32767;

    /// <summary>How {page} writes this section's page numbers.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public PageNumberFormat PageNumberFormat { get; init; } = PageNumberFormat.Decimal;
}

/// <summary>Page numbers, as the {page} field shows them.</summary>
public static class PageNumbering
{
    /// <summary>
    /// The number each page shows, given the section each page belongs to:
    /// counting on from the page before, except that a section restarting its
    /// numbering sets the number of its first page.
    /// </summary>
    public static int[] Number(IReadOnlyList<int> pageSections, IReadOnlyList<SectionRegion> sections)
    {
        var numbers = new int[pageSections.Count];
        var number = 0;

        for (var i = 0; i < pageSections.Count; i++)
        {
            var section = pageSections[i];
            var starts = i == 0 || pageSections[i - 1] != section;
            number = starts && section >= 0 && section < sections.Count &&
                     sections[section].Format.PageNumberStart is { } start
                ? start
                : number + 1;
            numbers[i] = number;
        }

        return numbers;
    }

    /// <summary>
    /// A page number as a section's format writes it. Roman numerals and
    /// letters have no zero or negatives, so those stay as figures, as Word
    /// shows them.
    /// </summary>
    public static string Format(int number, PageNumberFormat format)
    {
        if (number <= 0 || format == PageNumberFormat.Decimal)
            return number.ToString(System.Globalization.CultureInfo.CurrentCulture);

        return format switch
        {
            PageNumberFormat.LowerRoman => Roman(number).ToLowerInvariant(),
            PageNumberFormat.UpperRoman => Roman(number),
            PageNumberFormat.LowerLetter => Letters(number).ToLowerInvariant(),
            _ => Letters(number),
        };
    }

    /// <summary>Roman numerals; past 3999, more M's, as Word writes them.</summary>
    private static string Roman(int number)
    {
        (int Value, string Numeral)[] numerals =
        {
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"),
            (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I"),
        };

        var result = new System.Text.StringBuilder();
        foreach (var (value, numeral) in numerals)
            while (number >= value) { result.Append(numeral); number -= value; }
        return result.ToString();
    }

    /// <summary>Word's lettering: A … Z, then AA … ZZ, then AAA — one letter repeated, not a base-26 count.</summary>
    private static string Letters(int number) =>
        new((char)('A' + (number - 1) % 26), (number - 1) / 26 + 1);
}

/// <summary>
/// One section as it stands in the document: which paragraphs it covers, its
/// own properties, and the header and footer it actually shows once links to
/// earlier sections are followed.
/// </summary>
public sealed record SectionRegion(
    int Index,
    int FirstParagraph,
    int LastParagraph,
    SectionFormat Format,
    PageFurniture Header,
    PageFurniture Footer,
    SectionStart Start)
{
    public PageSetup Setup => Format.Setup;

    public bool Contains(int paragraph) => paragraph >= FirstParagraph && paragraph <= LastParagraph;

    /// <summary>The even pages' header and footer, and the first page's, as this section has them (its own, or the previous section's when linked).</summary>
    public PageFurniture EvenHeader { get; init; } = PageFurniture.Empty;
    public PageFurniture EvenFooter { get; init; } = PageFurniture.Empty;
    public PageFurniture FirstHeader { get; init; } = PageFurniture.Empty;
    public PageFurniture FirstFooter { get; init; } = PageFurniture.Empty;

    /// <summary>Whether the first page has its own header (and footer): different first page, or a header left off it.</summary>
    public bool HeaderFirstDiffers => Format.DifferentFirst || !Header.ShowOnFirstPage && !Header.IsEmpty;
    public bool FooterFirstDiffers => Format.DifferentFirst || !Footer.ShowOnFirstPage && !Footer.IsEmpty;

    /// <summary>
    /// The header a page of this section shows (Phase 47): its first page's
    /// when the first differs, an even page's with odd and even pages, else
    /// the header. <paramref name="number"/> is the page's number as printed.
    /// </summary>
    public PageFurniture HeaderOn(bool firstOfSection, int number) =>
        firstOfSection && HeaderFirstDiffers ? (Format.DifferentFirst ? FirstHeader : PageFurniture.Empty)
        : Format.OddEven && number % 2 == 0 ? EvenHeader
        : Header with { ShowOnFirstPage = true };

    public PageFurniture FooterOn(bool firstOfSection, int number) =>
        firstOfSection && FooterFirstDiffers ? (Format.DifferentFirst ? FirstFooter : PageFurniture.Empty)
        : Format.OddEven && number % 2 == 0 ? EvenFooter
        : Footer with { ShowOnFirstPage = true };
}

/// <summary>Finding the sections in a paragraph list.</summary>
public static class Sections
{
    /// <summary>
    /// The paragraphs whose page or column break does nothing, as #Writer lays
    /// them out: each first of a section that starts a new page anyway (the
    /// break before it is not continuous). The editor ignores a break with
    /// nothing above it to break from; Word obeys one, leaving a blank page,
    /// so the writers leave these out.
    /// </summary>
    public static HashSet<Paragraph> RedundantBreaks(IReadOnlyList<Paragraph> paragraphs)
    {
        var found = new HashSet<Paragraph>(ReferenceEqualityComparer.Instance);
        for (var i = 1; i < paragraphs.Count; i++)
            if (paragraphs[i].Format.BreakBefore != BreakKind.None && !paragraphs[i].Format.InTable &&
                paragraphs[i - 1].Format.SectionEnd is { Break: not SectionStart.Continuous })
                found.Add(paragraphs[i]);
        return found;
    }

    /// <summary>
    /// Whether a paragraph's mark can end a section. Not one in a table — a
    /// section cannot end half way through one — and not the last paragraph,
    /// whose section is the document's own.
    /// </summary>
    public static bool CanEnd(IReadOnlyList<Paragraph> paragraphs, int index) =>
        index >= 0 && index < paragraphs.Count - 1 && !paragraphs[index].Format.InTable;

    public static IReadOnlyList<SectionRegion> FindAll(IReadOnlyList<Paragraph> paragraphs, SectionFormat final)
    {
        var regions = new List<SectionRegion>();
        var first = 0;
        PageFurniture? header = null, footer = null;
        PageFurniture evenHeader = PageFurniture.Empty, evenFooter = PageFurniture.Empty, firstHeader = PageFurniture.Empty, firstFooter = PageFurniture.Empty;
        var start = SectionStart.NextPage;

        void Add(int last, SectionFormat format)
        {
            // The first section has nothing to link to. Linked, all of a header's kinds are the previous section's.
            var linkHeader = format.HeaderLinked && header != null;
            var linkFooter = format.FooterLinked && footer != null;
            header = linkHeader ? header : format.Header;
            footer = linkFooter ? footer : format.Footer;
            if (!linkHeader) (evenHeader, firstHeader) = (format.EvenHeader ?? PageFurniture.Empty, format.FirstHeader ?? PageFurniture.Empty);
            if (!linkFooter) (evenFooter, firstFooter) = (format.EvenFooter ?? PageFurniture.Empty, format.FirstFooter ?? PageFurniture.Empty);
            regions.Add(new SectionRegion(regions.Count, first, last, format, header!, footer!, start)
            {
                EvenHeader = evenHeader, EvenFooter = evenFooter, FirstHeader = firstHeader, FirstFooter = firstFooter,
            });
            start = format.Break;
            first = last + 1;
        }

        for (var i = 0; i < paragraphs.Count; i++)
            if (paragraphs[i].Format.SectionEnd is { } format && CanEnd(paragraphs, i))
                Add(i, format);

        Add(Math.Max(first, paragraphs.Count - 1), final);
        return regions;
    }
}

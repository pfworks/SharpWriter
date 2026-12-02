using SharpWriter;
using SharpWriter.Model;

namespace wrap;

/// <summary>
/// Phase 33: keep with next and keep lines together, as Word's paragraph
/// settings. Each case first finds where, without them, the page breaks badly —
/// a heading left at a page's foot, a paragraph split — then sees them mend it.
/// </summary>
public static partial class Checks
{
    static readonly StyleSheet KeepStyles = StyleSheet.CreateDefault();

    static Paragraph KeepHeading(string text, string style = "Heading 1") =>
        new(new[] { new Run(text, KeepStyles.Get(style).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, KeepStyles.Get(style)));

    /// <summary>Filler lines, then what comes after them.</summary>
    static TextDocument KeepDocument(int filler, IEnumerable<Paragraph> after, PageSetup? setup = null)
    {
        var paragraphs = Enumerable.Range(1, filler).Select(i => Text($"Filler line {i}.")).Concat(after).ToList();
        var document = new TextDocument(paragraphs) { Styles = KeepStyles };
        if (setup != null) document.FinalSection = document.FinalSection with { Setup = setup };
        return document;
    }

    /// <summary>Each paragraph's pages, first and last line, as laid out in page view.</summary>
    static Dictionary<int, (int First, int Last)> PagesOf(TextDocument document)
    {
        var (_, probe) = Laid(document, EditorViewMode.Page);
        return probe.Lines().GroupBy(l => l.Para).ToDictionary(g => g.Key, g => (g.First().Page, g.Last().Page));
    }

    /// <summary>The first number of filler lines for which <paramref name="bad"/> holds of the layout, with the keep settings off.</summary>
    static int FindBadBreak(Func<int, TextDocument> make, Func<Dictionary<int, (int First, int Last)>, int, bool> bad)
    {
        for (var n = 1; n < 200; n++)
        {
            var document = make(n);
            document.MapParagraphFormat(0, document.Length, f => f with { KeepWithNext = false, KeepTogether = false });
            if (bad(PagesOf(document), n)) return n;
        }
        return -1;
    }

    static void Keep()
    {
        Console.WriteLine("Keep with next and keep lines together (33)");
        var body = Text("The body under the heading, " + Long);

        // A heading at the foot of a page, its text on the next.
        var n = FindBadBreak(f => KeepDocument(f, new[] { KeepHeading("Part One"), body }), (p, f) => p[f].Last == 0 && p[f + 1].First == 1);
        Check("found a heading left at a page's foot without keep with next", n > 0, $"after {n} filler lines");
        if (n > 0)
        {
            var pages = PagesOf(KeepDocument(n, new[] { KeepHeading("Part One"), body }));
            Check("with it (the heading styles have it): the heading goes over with its text", pages[n].First == 1 && pages[n + 1].First == 1, $"heading on {pages[n].First + 1}, text on {pages[n + 1].First + 1}");
            Check("and the page before keeps what fits", pages[n - 1].Last == 0);
        }

        // Two headings in a row: both go over with the text.
        var m = FindBadBreak(f => KeepDocument(f, new[] { KeepHeading("Part One"), KeepHeading("Chapter One", "Heading 2"), body }),
                             (p, f) => p[f].Last == 0 && p[f + 2].First == 1);
        if (m > 0)
        {
            var pages = PagesOf(KeepDocument(m, new[] { KeepHeading("Part One"), KeepHeading("Chapter One", "Heading 2"), body }));
            Check("a heading and a subheading: both go over with the text", pages[m].First == 1 && pages[m + 1].First == 1 && pages[m + 2].First == 1,
                  $"{pages[m].First + 1}, {pages[m + 1].First + 1}, {pages[m + 2].First + 1}");
        }
        else Check("found two headings split from their text without keep", false);

        // Keep lines together: a paragraph split across a page.
        var together = Text("A paragraph kept whole, " + Long + " " + Long);
        var k = FindBadBreak(f => KeepDocument(f, new[] { together }), (p, f) => p[f].First == 0 && p[f].Last == 1);
        Check("found a paragraph split across a page without keep lines together", k > 0, $"after {k} filler lines");
        if (k > 0)
        {
            var document = KeepDocument(k, new[] { together });
            document.MapParagraphFormat(document.StartOfParagraph(k), 0, f => f with { KeepTogether = true });
            var pages = PagesOf(document);
            Check("with it: the whole paragraph on the next page", pages[k].First == 1 && pages[k].Last == 1, $"pages {pages[k].First + 1}-{pages[k].Last + 1}");

            var off = KeepDocument(k, new[] { together });
            Check("without it, split as before", PagesOf(off)[k] == (0, 1));
        }

        // A heading before a table keeps with the table's first row.
        Paragraph[] TableAfter()
        {
            var table = TableOperations.BuildTable(9, 2, 2, CharacterFormat.Default).Paragraphs.Where(p => p.Format.InTable)
                .Select((p, i) => new Paragraph(new[] { new Run($"Cell {i + 1}. A cell with words enough to make the row of some height.") }, p.Format));
            return new[] { KeepHeading("The table") }.Concat(table).Append(Text("After.")).ToArray();
        }
        var t = FindBadBreak(f => KeepDocument(f, TableAfter()), (p, f) => p[f].Last == 0 && p[f + 1].First == 1);
        if (t > 0)
        {
            var pages = PagesOf(KeepDocument(t, TableAfter()));
            Check("a heading before a table goes over with its first row", pages[t].First == 1 && pages[t + 1].First == 1);
        }
        else Check("found a heading split from its table without keep", false);

        // In columns: on to the next column, not the next page.
        var twoColumns = PageSetup.Default with { Columns = 2 };
        var c = -1;
        for (var f = 1; f < 300 && c < 0; f++)
        {
            var document = KeepDocument(f, new[] { KeepHeading("Part One"), body }, twoColumns);
            document.MapParagraphFormat(0, document.Length, x => x with { KeepWithNext = false, KeepTogether = false });
            var (page, same) = ColumnPlaces(document, f);
            if (page == 0 && !same) c = f;
        }
        var columnPlaces = c > 0 ? ColumnPlaces(KeepDocument(c, new[] { KeepHeading("Part One"), body }, twoColumns), c) : default;
        Check("in two columns a heading goes over to the next column with its text, on the same page",
              c > 0 && columnPlaces.HeadingPage == 0 && columnPlaces.SameColumn, $"after {c} filler lines");

        // More than a page to keep: placed as it comes, as Word does, and the layout ends.
        var huge = Text(string.Concat(Enumerable.Repeat(Long + " ", 30)));
        var hugeDocument = KeepDocument(5, new[] { KeepHeading("Too much"), huge });
        hugeDocument.MapParagraphFormat(hugeDocument.StartOfParagraph(6), 0, f => f with { KeepTogether = true });
        var (_, hugeProbe) = Laid(hugeDocument, EditorViewMode.Page);
        var hugeLines = hugeProbe.Lines();
        Check("more than a page kept together is placed as it comes, starting where it is",
              hugeLines.Where(l => l.Para == 6).Select(l => l.Page).Distinct().Count() > 1 && hugeLines.First(l => l.Para == 6).Page == 0,
              $"{hugeProbe.Pages().Count} pages");

        // Draft view has no pages: nothing moves.
        if (n > 0)
        {
            var (_, draft) = Laid(KeepDocument(n, new[] { KeepHeading("Part One"), body }), EditorViewMode.Draft);
            Check("draft view lays out as before", draft.Lines().Count > 0);
        }

    }

    /// <summary>Whether a heading and its text's first line share a column, and the heading's page.</summary>
    static (int HeadingPage, bool SameColumn) ColumnPlaces(TextDocument document, int heading)
    {
        var (_, probe) = Laid(document, EditorViewMode.Page);
        var lines = probe.Lines();
        var h = lines.First(l => l.Para == heading);
        var b = lines.First(l => l.Para == heading + 1);
        return (h.Page, h.Page == b.Page && Math.Abs(h.X - b.X) < 1);
    }
}

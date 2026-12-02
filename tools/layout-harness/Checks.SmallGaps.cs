using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

/// <summary>
/// Phase 27, the roadmap's small gaps: a page break before everything, odd-
/// and even-page section starts, a tall row partway down a page of columns, a
/// picture in a row cut across pages, and a table beside a floated picture.
/// </summary>
public static partial class Checks
{
    static Paragraph Text(string text) => new(new[] { new Run(text) }, new ParagraphFormat());

    static void SmallGaps()
    {
        Console.WriteLine("Small gaps (27)");
        BlankFirstPage();
        OddAndEvenPages();
        TallBandInColumns();
        PictureInSplitRow();
        TableBesideFloat();
    }

    static void BlankFirstPage()
    {
        var document = new TextDocument(new[] { Text("First words."), Text("Second.") });
        document.MapParagraphFormat(0, 0, f => f with { BreakBefore = BreakKind.Page });
        var (_, probe) = Laid(document, EditorViewMode.Page);
        var pages = probe.Pages();
        var lines = probe.Lines();
        Check("a page break before the first paragraph leaves a blank first page, as Word's break character does",
              pages.Count == 2 && lines.All(l => l.Page == 1), $"{pages.Count} pages, first line on page {lines.FirstOrDefault()?.Page}");

        var plain = new TextDocument(new[] { Text("First words."), Text("Second.") });
        plain.MapParagraphFormat(plain.StartOfParagraph(1), 0, f => f with { BreakBefore = BreakKind.Page });
        var (_, plainProbe) = Laid(plain, EditorViewMode.Page);
        Check("one later on breaks as before", plainProbe.Pages().Count == 2 && plainProbe.Lines().First().Page == 0);
    }

    /// <summary>A section of <paramref name="paragraphs"/> long ones, ended by a break of the given kind, then one short paragraph.</summary>
    static TextDocument TwoSections(int paragraphs, SectionStart start, int? restart = null)
    {
        var footer = new PageFurniture { Center = "Page {page}" };
        var list = Enumerable.Range(0, paragraphs).Select(i => Text($"Paragraph {i + 1}. {Long}")).ToList();
        list[^1] = list[^1].WithFormat(list[^1].Format with { SectionEnd = new SectionFormat { Break = start, Footer = footer } });
        list.Add(Text("The next section."));
        return new TextDocument(list)
        {
            FinalSection = new SectionFormat { Footer = footer, FooterLinked = false, PageNumberStart = restart },
        };
    }

    static void OddAndEvenPages()
    {
        // One page of text, then an odd-page start: page 2 left blank, the section on page 3.
        var (_, odd) = Laid(TwoSections(2, SectionStart.OddPage), EditorViewMode.Page);
        var pages = odd.Pages();
        var lines = odd.Lines();
        var footers = odd.FurnitureTexts(footer: true);
        var next = lines.Last();
        Check("an odd-page start after one page: page 2 blank, no footer on it, the section on page 3",
              pages.Count == 3 && lines.All(l => l.Page != 1) && next.Page == 2 && footers[1] == "" && footers[2].Contains("Page 3"),
              $"{pages.Count} pages; footers {string.Join(" / ", footers)}");
        Check("the blank page counts in the numbering, as the section before's", pages[1].Section == 0 && pages[2].Section == 1 && pages[2].FirstOfSection);

        var (_, even) = Laid(TwoSections(2, SectionStart.EvenPage), EditorViewMode.Page);
        Check("an even-page start after one page: straight on to page 2", even.Pages().Count == 2 && even.Lines().Last().Page == 1);

        // A section of two pages, then an even-page start: page 3 left blank, the section on page 4.
        var paragraphs = 3;
        while (Laid(TwoSections(paragraphs, SectionStart.Continuous), EditorViewMode.Page).Probe.Pages().Count < 2) paragraphs++;
        var (_, evenLater) = Laid(TwoSections(paragraphs, SectionStart.EvenPage), EditorViewMode.Page);
        var evenLines = evenLater.Lines();
        Check("an even-page start after two pages: page 3 blank, the section on page 4",
              evenLater.Pages().Count == 4 && evenLines.Last().Page == 3 && evenLines.All(l => l.Page != 2),
              $"{evenLater.Pages().Count} pages, the section on page {evenLines.Last().Page + 1}");

        var (_, restarted) = Laid(TwoSections(2, SectionStart.OddPage, restart: 1), EditorViewMode.Page);
        Check("an odd-page start whose section restarts at 1 needs no blank page", restarted.Pages().Count == 2,
              string.Join(" / ", restarted.FurnitureTexts(footer: true)));

        // Draft view marks it.
        var (_, draft) = Laid(TwoSections(2, SectionStart.OddPage), EditorViewMode.Draft);
        Check("draft view marks the section break", draft.SectionMarks().Count == 1);
    }

    static void TallBandInColumns()
    {
        // An opening across the page, then two columns, the table in them with a cell longer than a page.
        var document = new TextDocument(new[] { Text("An opening paragraph across the page. " + Long), Text("In columns.") });
        document.MapParagraphFormat(0, 0, f => f with { SectionEnd = new SectionFormat { Break = SectionStart.Continuous } });
        document.FinalSection = new SectionFormat { Setup = PageSetup.Default with { Columns = 2 } };
        document.Insert(document.Length, TableOperations.BuildTable(1, 1, 1));
        var cell = document.StartOfParagraph(document.Tables()[0].Cell(0, 0)[0]);
        document.Replace(cell, 0, DocumentFragment.FromText(string.Join(" ", Enumerable.Repeat(Body, 40))));

        var (_, probe) = Laid(document, EditorViewMode.Page);
        var pages = probe.Pages();
        var lines = probe.Lines();
        var boxes = probe.TableCells();
        var tall = lines.Where(l => l.Para == document.Tables()[0].FirstParagraph).ToList();
        Check("a row too tall for a page, starting below an opening in a page of columns: every piece within its page",
              lines.All(l => l.Page >= 0 && l.Y + l.Height <= pages[l.Page].Content.Bottom + 0.5) &&
              boxes.All(b => pages.Any(p => b.Top >= p.Content.Top - 0.5 && b.Bottom <= p.Content.Bottom + 0.5)),
              $"{tall.Count} lines over {tall.Select(l => l.Page).Distinct().Count()} pages");
        Check("and it uses the second column of the first page before going on",
              tall.Any(l => l.Page == 0 && l.X > pages[0].Content.X + pages[0].Content.Width / 2));
    }

    static void PictureInSplitRow()
    {
        // A picture part-way down a cell longer than a page, at each place it could meet the page's foot.
        var picture = Harness.MakeImage(60, 120, Avalonia.Media.Color.Parse("#008000")) with { Width = 90, Height = 180, Wrap = ImageWrap.Left };
        var crossed = 0;
        var bad = new List<string>();
        for (var lead = 0; lead < 30; lead += 2)
        {
            var document = TextDocument.FromText("Before the table.");
            document.Insert(document.Length, TableOperations.BuildTable(1, 1, 1));
            var at = document.StartOfParagraph(document.Tables()[0].Cell(0, 0)[0]);
            var cellFormat = document.Paragraphs[document.Locate(at).Index].Format;
            var content = Enumerable.Range(0, lead).Select(i => new Paragraph(new[] { new Run($"Line {i}: {Long}") }, cellFormat))
                .Append(new Paragraph(new[] { Run.ForImage(picture), new Run("Beside the picture. " + Long) }, cellFormat))
                .Concat(Enumerable.Range(0, 12).Select(i => new Paragraph(new[] { new Run($"After {i}: {Long}") }, cellFormat)))
                .ToList();
            document.Replace(at, 0, new DocumentFragment(content));

            var (_, probe) = Laid(document, EditorViewMode.Page);
            var pages = probe.Pages();
            var floats = probe.Floats();
            if (probe.Lines().Select(l => l.Page).Distinct().Count() < 2) continue;   // the row did not need cutting
            crossed++;
            foreach (var f in floats)
                if (!pages.Any(p => f.Top >= p.Content.Top - 0.5 && f.Bottom <= p.Content.Bottom + 0.5))
                    bad.Add($"lead {lead}: picture {f.Top:0}-{f.Bottom:0}");
        }
        Check("a picture in a row cut across pages is never drawn across the cut", crossed > 5 && bad.Count == 0,
              $"{crossed} layouts; {string.Join(", ", bad.Take(3))}");
    }

    static void TableBesideFloat()
    {
        foreach (var mode in new[] { EditorViewMode.Page, EditorViewMode.Draft })
        {
            var picture = Harness.MakeImage(60, 120, Avalonia.Media.Color.Parse("#008000")) with { Width = 140, Height = 260, Wrap = ImageWrap.Left };
            var document = new TextDocument(new[]
            {
                new Paragraph(new[] { Run.ForImage(picture), new Run("A short paragraph with a picture.") }, new ParagraphFormat()),
            });
            document.Insert(document.Length, TableOperations.BuildTable(1, 3, 2));
            var at = document.StartOfParagraph(document.Tables()[0].Cell(0, 0)[0]);
            document.Replace(at, 0, DocumentFragment.FromText("A cell with enough words in it to wrap when narrowed."));
            document.Replace(document.Length, 0, DocumentFragment.FromText("After the table."));

            var (_, probe) = Laid(document, mode);
            var floatBox = probe.Floats().Single();
            var boxes = probe.TableCells();
            var tableLeft = boxes.Min(b => b.Left);
            var tableTop = boxes.Min(b => b.Top);
            Check($"{mode}: a table meeting a picture goes beside it, narrowed to the room there",
                  tableLeft >= floatBox.Right - 0.5 && tableTop < floatBox.Bottom,
                  $"table at x {tableLeft:0}, y {tableTop:0}; picture to x {floatBox.Right:0}, y {floatBox.Bottom:0}");
            var tableLines = probe.Lines().Where(l => document.Paragraphs[l.Para].Format.InTable).ToList();
            Check($"{mode}: its cells' text is laid out to the narrower cells",
                  tableLines.All(l => boxes.Any(b => l.X >= b.Left - 0.5 && l.X + l.Width <= b.Right + 0.5 && l.Y >= b.Top - 0.5)),
                  $"{tableLines.Count} lines");

            // Too little room beside a wide picture: below it, as before. (Draft
            // view is laid to a window about as wide as the page's text.)
            var wide = picture with { Width = 420, Height = 120 };
            var crowded = new TextDocument(new[] { new Paragraph(new[] { Run.ForImage(wide), new Run("Text.") }, new ParagraphFormat()) });
            crowded.Insert(crowded.Length, TableOperations.BuildTable(1, 2, 2));
            var (_, crowdedProbe) = Laid(crowded, mode, width: mode == EditorViewMode.Draft ? 520 : 1300);
            var wideBox = crowdedProbe.Floats().Single();
            Check($"{mode}: with too little room beside the picture the table goes below it",
                  crowdedProbe.TableCells().Min(b => b.Top) >= wideBox.Bottom - 0.5);
        }
    }
}

using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    private static readonly PageSetup Letter = PageSetup.Default;
    private static readonly PageSetup A4Landscape = new() { Paper = PaperSize.A4, Orientation = PageOrientation.Landscape };

    private const string Long =
        "Sections give a document more than one kind of page, which is what a report with a landscape " +
        "appendix, or a book with chapters that each want their own running head, needs to be possible.";

    /// <summary>
    /// A document of two sections: three paragraphs on a Letter page headed
    /// "A", then <paramref name="second"/> paragraphs on the second section's
    /// page headed "A much longer header".
    /// </summary>
    static TextDocument TwoSections(SectionStart start, PageSetup secondSetup, int second = 3,
                                    bool linked = false, bool secondShowsOnFirst = true)
    {
        var paragraphs = new List<Paragraph>();
        for (var i = 0; i < 3; i++) paragraphs.Add(new Paragraph($"First section, paragraph {i + 1}. {Long}"));
        for (var i = 0; i < second; i++) paragraphs.Add(new Paragraph($"Second section, paragraph {i + 1}. {Long}"));

        var end = paragraphs[2];
        paragraphs[2] = end.WithFormat(end.Format with
        {
            SectionEnd = new SectionFormat { Setup = Letter, Header = new PageFurniture { Center = "A" }, Break = start },
        });

        return new TextDocument(paragraphs)
        {
            FinalSection = new SectionFormat
            {
                Setup = secondSetup,
                Header = new PageFurniture { Center = "A much longer header", ShowOnFirstPage = secondShowsOnFirst },
                HeaderLinked = linked,
            },
        };
    }

    static (DocumentEditor Editor, Probe Probe) Laid(TextDocument document, EditorViewMode mode, double width = 1300, double height = 900)
    {
        var editor = Harness.NewEditor(document, mode);
        editor.Zoom = 1;
        editor.Measure(new Size(width, height));
        editor.Arrange(new Rect(0, 0, width, height));
        return (editor, new Probe(editor));
    }

    static void Sections()
    {
        Console.WriteLine("Sections");
        const double dips = PageSetup.PointsToDips;

        // A section of its own page size, on a page of its own.
        var (_, probe) = Laid(TwoSections(SectionStart.NextPage, A4Landscape), EditorViewMode.Page);
        var pages = probe.Pages();
        Check("a next-page break starts the next section on a page of its own", pages.Count == 2 &&
              pages[0].Section == 0 && pages[1].Section == 1 && pages[1].FirstOfSection,
              string.Join(" ", pages.Select(p => $"s{p.Section}")));
        if (pages.Count == 2)
        {
            Check("each page is its own section's size",
                  Math.Abs(pages[0].Paper.Width - 612 * dips) < 1 && Math.Abs(pages[0].Paper.Height - 792 * dips) < 1 &&
                  Math.Abs(pages[1].Paper.Width - 841.89 * dips) < 1 && Math.Abs(pages[1].Paper.Height - 595.28 * dips) < 1,
                  $"{pages[0].Paper.Size} then {pages[1].Paper.Size}");
            Check("and pages of different sizes stack without overlapping", pages[1].Paper.Y > pages[0].Paper.Bottom);

            var lines = probe.Lines();
            var second = lines.Where(l => l.Para >= 3).ToList();
            Check("the second section's text is on its page, wrapped to its own wider column",
                  second.All(l => l.Y >= pages[1].Content.Y && l.Y < pages[1].Content.Bottom) &&
                  second.Max(l => l.Width) > lines.Where(l => l.Para < 3).Max(l => l.Width) + 100,
                  $"widest {lines.Where(l => l.Para < 3).Max(l => l.Width):F0} then {second.Max(l => l.Width):F0}");
            Check("each page shows its own section's header", pages[0].HeaderWidth > 0 && pages[1].HeaderWidth > pages[0].HeaderWidth * 3,
                  $"{pages[0].HeaderWidth:F0} then {pages[1].HeaderWidth:F0}");
        }

        // Continuous: on down the same page, while the pages agree.
        var (_, same) = Laid(TwoSections(SectionStart.Continuous, Letter), EditorViewMode.Page);
        Check("a continuous break carries on down the same page", same.Pages().Count == 1, $"{same.Pages().Count} pages");
        var (_, differ) = Laid(TwoSections(SectionStart.Continuous, A4Landscape), EditorViewMode.Page);
        Check("but not onto a page of another size", differ.Pages().Count == 2, $"{differ.Pages().Count} pages");

        // Headers: linked, and left off a section's first page.
        var (_, linked) = Laid(TwoSections(SectionStart.NextPage, Letter, linked: true), EditorViewMode.Page);
        var linkedPages = linked.Pages();
        Check("a linked header is the previous section's",
              linkedPages.Count == 2 && Math.Abs(linkedPages[1].HeaderWidth - linkedPages[0].HeaderWidth) < 0.5,
              string.Join(" ", linkedPages.Select(p => $"{p.HeaderWidth:F0}")));

        var (_, titled) = Laid(TwoSections(SectionStart.NextPage, Letter, second: 12, secondShowsOnFirst: false), EditorViewMode.Page);
        var titledPages = titled.Pages();
        Check("a header left off the first page is left off each section's first page only",
              titledPages.Count >= 3 && titledPages[0].HeaderWidth > 0 &&
              titledPages[1].FirstOfSection && titledPages[1].HeaderWidth == 0 && titledPages[2].HeaderWidth > 0,
              string.Join(" ", titledPages.Select(p => $"s{p.Section}{(p.FirstOfSection ? "*" : "")}:{p.HeaderWidth:F0}")));

        // Draft view: a labelled rule where the section ends.
        var (_, draft) = Laid(TwoSections(SectionStart.NextPage, A4Landscape), EditorViewMode.Draft, 700);
        var marks = draft.SectionMarks();
        var draftLines = draft.Lines();
        Check("draft view marks the break, between the sections' text",
              marks.Count == 1 &&
              draftLines.Where(l => l.Para == 2).Max(l => l.Y + l.Height) <= marks[0].Y + 0.5 &&
              draftLines.Where(l => l.Para == 3).Min(l => l.Y) >= marks[0].Bottom - 0.5,
              marks.Count == 1 ? $"mark {marks[0].Y:F0}-{marks[0].Bottom:F0}" : $"{marks.Count} marks");

        // Text mode: each section's line length.
        var (_, text) = Laid(TwoSections(SectionStart.NextPage, A4Landscape), EditorViewMode.Text);
        var textLines = text.Lines();
        var firstLength = textLines.Where(l => l.Para < 3).Max(l => l.AbsEnd - l.AbsStart);
        var secondLength = textLines.Where(l => l.Para >= 3).Max(l => l.AbsEnd - l.AbsStart);
        Check("on the text screen each section keeps its own line length",
              firstLength <= 65 && secondLength > 65 && secondLength <= 78, $"{firstLength} then {secondLength} columns");
        Check("and the second section starts on a new text page", text.Pages().Count == 2 && text.Pages()[1].Section == 1);

        // Inserting a break, and undoing it.
        var document = TextDocument.FromText("one\ntwo\nthree");
        var editor = Harness.NewEditor(document, EditorViewMode.Page);
        editor.Measure(new Size(1000, 900));
        editor.Arrange(new Rect(0, 0, 1000, 900));
        editor.SetSelection(document.StartOfParagraph(1), document.StartOfParagraph(1));
        editor.InsertSectionBreak(SectionStart.NextPage);
        var afterInsert = editor.Sections.Count;
        editor.Measure(new Size(1000, 900));
        var pagesAfter = new Probe(editor).PageBoxCount;
        editor.PerformUndo();
        Check("a section break inserted at the caret makes two sections and a second page; undo takes it back",
              afterInsert == 2 && pagesAfter == 2 && editor.Sections.Count == 1 && editor.Text == "one\ntwo\nthree",
              $"{afterInsert} sections, {pagesAfter} pages, then {editor.Sections.Count}");

        // Pictures, to look at.
        var shots = Path.Combine(AppContext.BaseDirectory, "shots");
        Directory.CreateDirectory(shots);
        foreach (var (name, mode, zoom, w, h) in new[]
                 {
                     ("sections-page", EditorViewMode.Page, 0.45, 640, 900),
                     ("sections-draft", EditorViewMode.Draft, 1.0, 640, 520),
                 })
        {
            var shown = Harness.NewEditor(TwoSections(SectionStart.NextPage, A4Landscape), mode);
            shown.Zoom = zoom;
            shown.Measure(new Size(w, h));
            shown.Arrange(new Rect(0, 0, w, h));
            using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            bitmap.Render(shown);
            bitmap.Save(Path.Combine(shots, name + ".png"));
        }

        // Printing: each sheet its own size.
        var printer = Harness.NewEditor(TwoSections(SectionStart.NextPage, A4Landscape), EditorViewMode.Page);
        var count = printer.PrepareForPrint(96);
        var (a, b) = (printer.PrintPageSizeOf(0), printer.PrintPageSizeOf(1));
        Check("printing sizes each sheet to its own section", count == 2 && b.Width > a.Width && b.Height < a.Height,
              $"{a} then {b}");
    }
}

using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// A lead paragraph, then a two-column table of <paramref name="rows"/>
    /// rows whose row 0 reads "Head A" / "Head B", marked as a header row when
    /// <paramref name="header"/>; row <paramref name="tallRow"/>, if any, holds
    /// more than a page of text. A paragraph follows.
    /// </summary>
    static TextDocument HeadedTable(int rows, bool header = true, int tallRow = -1, bool mergeHeader = false, int headerRows = 1)
    {
        var document = new TextDocument(new List<Paragraph> { new($"Lead. {Body}") });
        document.Insert(document.Length, TableOperations.BuildTable(1, rows, 2));

        var texts = new Dictionary<(int, int), string> { [(0, 0)] = "Head A", [(0, 1)] = "Head B" };
        for (var r = 1; r < rows; r++)
        {
            texts[(r, 0)] = r == tallRow ? string.Join(" ", Enumerable.Repeat(Body, 30)) : $"Row {r} left";
            texts[(r, 1)] = $"Row {r} right";
        }

        foreach (var ((row, column), text) in texts.OrderByDescending(t => t.Key))
        {
            var at = document.StartOfParagraph(document.Tables()[0].Cell(row, column)[0]);
            document.Replace(at, 0, DocumentFragment.FromText(text));
        }

        if (mergeHeader) Merge(document, 0, 0, 1, 0);

        var region = document.Tables()[0];
        var (start, length) = document.SpanOf(region);
        document.Replace(start, length, TableOperations.WithFormat(region, document.Paragraphs,
            region.Format with { HeaderRows = header ? headerRows : 0 }));

        document.Replace(document.Length, 0, DocumentFragment.FromText("After the table."));
        return document;
    }

    static void HeaderRows()
    {
        Console.WriteLine("Header rows repeated on each page");

        foreach (var mode in new[] { EditorViewMode.Page, EditorViewMode.Text })
        {
            var name = mode == EditorViewMode.Page ? "page view" : "text screen";
            var document = HeadedTable(80);
            var editor = Harness.NewEditor(document, mode);
            Lay(editor, 900, 1200);
            var probe = new Probe(editor);
            var pages = probe.PageContents();
            int PageOf(double y) => pages.FindIndex(p => y >= p.Top - 0.5 && y < p.Bottom);

            var region = document.Tables()[0];
            var headA = region.Cell(0, 0)[0];
            var lines = probe.Lines();
            var bodyPages = lines.Where(l => l.Para > region.FirstParagraph && l.Para <= region.LastParagraph)
                                 .Select(l => PageOf(l.Y)).Distinct().OrderBy(p => p).ToList();
            var firstPage = PageOf(lines.First(l => l.Para == headA).Y);
            var later = bodyPages.Where(p => p != firstPage).ToList();

            var repeatedCells = probe.RepeatedCells();
            var repeatedLines = probe.RepeatedLines();

            Check($"{name}: the table runs onto later pages", later.Count >= 1, $"{bodyPages.Count} pages");
            Check($"{name}: the header row is repeated, both cells, at the top of each later page",
                  repeatedCells.Count == later.Count * 2 &&
                  later.All(p => repeatedCells.Count(c => PageOf(c.Top) == p && Math.Abs(c.Top - pages[p].Top) < 0.5) == 2),
                  $"{repeatedCells.Count} cells for {later.Count} pages");
            Check($"{name}: and none on the page the table starts on",
                  repeatedCells.All(c => PageOf(c.Top) != firstPage));
            Check($"{name}: its text is the header's",
                  repeatedLines.Count == later.Count * 2 &&
                  repeatedLines.All(l => l.Para == headA || l.Para == headA + 1));
            Check($"{name}: the header's own text is placed once, so the caret has one place to go",
                  lines.Count(l => l.Para == headA) == 1);

            var rowsBelow = lines.Where(l => l.Para > headA + 1 && l.Para <= region.LastParagraph).ToList();
            Check($"{name}: each later page's rows start below the repeated header",
                  later.All(p =>
                  {
                      var bottom = repeatedCells.Where(c => PageOf(c.Top) == p).Max(c => c.Bottom);
                      return rowsBelow.Where(l => PageOf(l.Y) == p).All(l => l.Y >= bottom - 0.5);
                  }));
            Check($"{name}: no line falls off its page",
                  lines.Concat(repeatedLines).All(l => PageOf(l.Y) is var p && p >= 0 && l.Y + l.Height <= pages[p].Bottom + 0.5));

            // Clicking the repeated header lands in real text, not on a ghost.
            var ghost = repeatedCells[0];
            var hit = probe.OffsetFromPoint(new Point(ghost.X + 10, ghost.Y + ghost.Height / 2));
            editor.SetSelection(hit, hit);
            Check($"{name}: a click on a repeated header puts the caret somewhere real",
                  hit >= 0 && hit <= document.Length && PageOf(probe.CaretRect().Y) >= 0);

            editor.SetSelection(document.StartOfParagraph(headA), document.StartOfParagraph(headA));
            Check($"{name}: the caret in the header goes to the first page's",
                  PageOf(probe.CaretRect().Y) == firstPage);
        }

        // When there is nothing to repeat.
        foreach (var (name, document) in new[]
                 {
                     ("no header row", HeadedTable(80, header: false)),
                     ("a header tied to row 1 by a merged cell", HeadedTable(80, mergeHeader: true)),
                 })
        {
            var editor = Harness.NewEditor(document, EditorViewMode.Page);
            Lay(editor, 900, 1200);
            var probe = new Probe(editor);
            Check($"{name}: nothing is repeated",
                  probe.RepeatedCells().Count == 0 && probe.RepeatedLines().Count == 0 && probe.PageContents().Count >= 2);
        }

        // Two header rows: both repeat, together, on each later page.
        {
            var document = HeadedTable(80, headerRows: 2);
            var (_, probe) = Laid(document, EditorViewMode.Page, 900, 1200);
            var pages = probe.PageContents();
            int PageOf(double y) => pages.FindIndex(p => y >= p.Top - 0.5 && y < p.Bottom);
            var region = document.Tables()[0];
            var repeated = probe.RepeatedCells();
            var lines = probe.Lines();
            var firstPage = PageOf(lines.First(l => l.Para == region.Cell(0, 0)[0]).Y);
            var later = lines.Where(l => l.Para > region.Cell(1, 1)[0] && l.Para <= region.LastParagraph)
                             .Select(l => PageOf(l.Y)).Distinct().Where(p => p != firstPage).ToList();
            var secondRow = new[] { region.Cell(1, 0)[0], region.Cell(1, 1)[0] };

            Check("two header rows repeat together, four cells, at the top of each later page",
                  later.Count >= 1 && repeated.Count == later.Count * 4 &&
                  later.All(p => repeated.Count(c => PageOf(c.Top) == p) == 4 &&
                                 Math.Abs(repeated.Where(c => PageOf(c.Top) == p).Min(c => c.Top) - pages[p].Top) < 0.5),
                  $"{repeated.Count} cells for {later.Count} pages");
            Check("and the second header row's text is repeated too",
                  probe.RepeatedLines().Count(l => secondRow.Contains(l.Para)) == later.Count * 2);
        }

        // A header whose last row a merged cell ties to the body is not repeated.
        {
            var document = HeadedTable(80, headerRows: 2);
            Merge(document, 1, 0, 2, 0);
            var (_, probe) = Laid(document, EditorViewMode.Page, 900, 1200);
            Check("two header rows tied by a merge to the body are not repeated", probe.RepeatedCells().Count == 0);
        }

        // A row taller than a page: the header heads each piece after the first.
        {
            var document = HeadedTable(3, tallRow: 1);
            var editor = Harness.NewEditor(document, EditorViewMode.Page);
            Lay(editor, 900, 1200);
            var probe = new Probe(editor);
            var pages = probe.PageContents();
            int PageOf(double y) => pages.FindIndex(p => y >= p.Top - 0.5 && y < p.Bottom);

            var region = document.Tables()[0];
            var tall = region.Cell(1, 0)[0];
            var tallLines = probe.Lines().Where(l => l.Para == tall).ToList();
            var tallPages = tallLines.Select(l => PageOf(l.Y)).Distinct().ToList();
            var repeated = probe.RepeatedCells();

            Check("a tall row's later pieces each have the header above them",
                  tallPages.Count >= 2 &&
                  tallPages.Skip(1).All(p => repeated.Count(c => PageOf(c.Top) == p) == 2) &&
                  tallPages.Skip(1).All(p => tallLines.Where(l => PageOf(l.Y) == p)
                      .All(l => l.Y >= repeated.Where(c => PageOf(c.Top) == p).Max(c => c.Bottom) - 0.5)),
                  $"{tallPages.Count} pages, {repeated.Count} repeated cells");
            Check("and no line of the tall row falls off its page",
                  tallLines.All(l => PageOf(l.Y) is var p && p >= 0 && l.Y + l.Height <= pages[p].Bottom + 0.5));
            Check("every character of the tall row is still placed, in order",
                  tallLines.Zip(tallLines.Skip(1)).All(p => p.Second.AbsStart == p.First.AbsEnd) &&
                  tallLines[0].AbsStart == document.StartOfParagraph(tall) &&
                  tallLines[^1].AbsEnd == document.StartOfParagraph(tall) + document.Paragraphs[tall].Length);
        }

        // In two columns, each column the table continues into has the header.
        {
            var document = HeadedTable(80);
            document.PageSetup = PageSetup.Default with { Columns = 2 };
            var editor = Harness.NewEditor(document, EditorViewMode.Page);
            Lay(editor, 900, 1200);
            var probe = new Probe(editor);
            var repeated = probe.RepeatedCells();
            var columnStarts = repeated.Select(c => Math.Round(c.X)).Distinct().Count();
            Check("in two columns, the header heads the second column too",
                  repeated.Count >= 2 && columnStarts >= 2, $"{repeated.Count} cells");
        }

        // A picture of it.
        var shots = Path.Combine(AppContext.BaseDirectory, "shots");
        var shown = Harness.NewEditor(HeadedTable(80), EditorViewMode.Page);
        shown.Zoom = 0.45;
        Lay(shown, 640, 1100);
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(640, 1100), new Vector(96, 96));
        bitmap.Render(shown);
        bitmap.Save(Path.Combine(shots, "header-rows.png"));
    }
}

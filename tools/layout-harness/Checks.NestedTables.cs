using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// "Before", a 2×2 table whose first cell holds a 2×2 table (cells "i00".."i11")
    /// and then "Below the inner table"; the outer cells "o01".."o11"; "After".
    /// </summary>
    static TextDocument NestedDocument(string? tallText = null)
    {
        var d = TextDocument.FromText("Before the tables.");
        d.Insert(d.Length, TableOperations.BuildTable(TableOperations.NextTableId(d), 2, 2));
        var outer = d.Tables()[0];

        // Outer cells' text, last first so the earlier offsets hold.
        foreach (var (r, c) in new[] { (1, 1), (1, 0), (0, 1) })
        {
            var at = d.StartOfParagraph(d.Tables()[0].Cell(r, c)[0]);
            d.Replace(at, 0, DocumentFragment.FromText(r == 0 && c == 1 && tallText != null ? tallText : $"o{r}{c} outer cell"));
        }

        // The first cell: the inner table, then a line below it.
        var first = d.Tables()[0].Cell(0, 0)[0];
        d.Replace(d.StartOfParagraph(first), 0, DocumentFragment.FromText("Below the inner table"));
        d.Replace(d.StartOfParagraph(first), 0,
            TableOperations.NestIn(TableOperations.BuildTable(TableOperations.NextTableId(d), 2, 2), d.Paragraphs[first].Format));

        var inner = d.AllTables().Single(t => t.Depth == 1);
        foreach (var (r, c) in new[] { (1, 1), (1, 0), (0, 1), (0, 0) })
        {
            var at = d.StartOfParagraph(d.AllTables().Single(t => t.Depth == 1).Cell(r, c)[0]);
            d.Replace(at, 0, DocumentFragment.FromText($"i{r}{c} inner"));
        }

        d.Replace(d.Length, 0, DocumentFragment.FromText("After the tables."));
        return d;
    }

    static void NestedTables()
    {
        Console.WriteLine("Nested tables");

        foreach (var mode in new[] { EditorViewMode.Page, EditorViewMode.Draft, EditorViewMode.Text })
        {
            var name = mode.ToString().ToLowerInvariant();
            var document = NestedDocument();
            var (editor, probe) = Laid(document, mode, 900, 900);
            var boxes = probe.TableCells();
            var lines = probe.Lines();
            string Text(Probe.Placed l) => document.Paragraphs[l.Para].Text;

            Check($"{name}: four outer cells and four inner ones are drawn", boxes.Count == 8, $"{boxes.Count}");
            if (boxes.Count != 8) continue;

            // The outer cells are the four widest; the inner ones sit inside the first.
            var outerBoxes = boxes.OrderByDescending(b => b.Width).Take(4).ToList();
            var outerFirst = outerBoxes.OrderBy(b => b.Y).ThenBy(b => b.X).First();
            var innerBoxes = boxes.Except(outerBoxes).ToList();
            Check($"{name}: the inner table lies inside the outer table's first cell",
                  innerBoxes.All(b => b.X >= outerFirst.X - 0.5 && b.Right <= outerFirst.Right + 0.5 &&
                                      b.Y >= outerFirst.Y - 0.5 && b.Bottom <= outerFirst.Bottom + 0.5),
                  $"{outerFirst} holding {string.Join(" ", innerBoxes)}");

            var innerLines = lines.Where(l => Text(l).StartsWith("i")).ToList();
            Check($"{name}: each inner cell's text is inside its own inner cell",
                  innerLines.Count == 4 && innerLines.All(l => innerBoxes.Any(b =>
                      l.X >= b.X - 0.5 && l.X < b.Right && l.Y >= b.Y - 0.5 && l.Y + l.Height <= b.Bottom + 0.5)));

            var below = lines.First(l => Text(l).StartsWith("Below"));
            Check($"{name}: the outer cell's own text after the inner table comes below it, inside the cell",
                  below.Y >= innerBoxes.Max(b => b.Bottom) - 0.5 && below.Y + below.Height <= outerFirst.Bottom + 0.5);

            var beside = lines.First(l => Text(l).StartsWith("o01"));
            Check($"{name}: the cell beside it starts at the top of the row", Math.Abs(beside.Y - lines.First(l => Text(l).StartsWith("i00")).Y) < outerFirst.Height / 3);

            var after = lines.First(l => Text(l).StartsWith("After"));
            Check($"{name}: the text after the tables follows the whole outer table",
                  after.Y >= outerBoxes.Max(b => b.Bottom) - 0.5);

            // Tab moves through the inner table's cells, then on in the outer one.
            var inner = document.AllTables().Single(t => t.Depth == 1);
            editor.SetSelection(document.StartOfParagraph(inner.Cell(0, 0)[0]), document.StartOfParagraph(inner.Cell(0, 0)[0]));
            editor.MoveToAdjacentCell(1);
            Check($"{name}: Tab in the inner table goes to its next cell",
                  editor.Selection.Start == document.StartOfParagraph(document.AllTables().Single(t => t.Depth == 1).Cell(0, 1)[0]));
        }

        // Three deep, and the deepest still inside the cell holding it.
        {
            var document = NestedDocument();
            var host = document.AllTables().Single(t => t.Depth == 1).Cell(1, 1)[0];
            document.Replace(document.StartOfParagraph(host), 0,
                TableOperations.NestIn(TableOperations.BuildTable(TableOperations.NextTableId(document), 1, 2), document.Paragraphs[host].Format));
            var (_, probe) = Laid(document, EditorViewMode.Page, 900, 900);
            var boxes = probe.TableCells();
            var smallest = boxes.OrderBy(b => b.Width).Take(2).ToList();
            var holder = boxes.Except(smallest).Where(b => smallest.All(s => s.X >= b.X - 0.5 && s.Right <= b.Right + 0.5 && s.Y >= b.Y - 0.5 && s.Bottom <= b.Bottom + 0.5))
                              .OrderBy(b => b.Width).FirstOrDefault();
            Check("a table three deep is drawn inside the inner cell holding it",
                  document.AllTables().Max(t => t.Depth) == 2 && boxes.Count == 10 && holder != default && holder.Width < 400,
                  $"{boxes.Count} boxes");
        }

        // A nested table in a row taller than a page stays whole, on a page.
        {
            var document = NestedDocument(string.Join(" ", Enumerable.Repeat(Body, 40)));
            var (_, probe) = Laid(document, EditorViewMode.Page, 900, 1200);
            var pages = probe.PageContents();
            int PageOf(double y) => pages.FindIndex(p => y >= p.Top - 0.5 && y < p.Bottom);
            var lines = probe.Lines();
            Check("in a row taller than a page, every line, the nested table's included, is on a page",
                  pages.Count >= 2 && lines.All(l => PageOf(l.Y) is var p && p >= 0 && l.Y + l.Height <= pages[p].Bottom + 0.5) &&
                  lines.Count(l => document.Paragraphs[l.Para].Text.StartsWith("i")) == 4,
                  $"{pages.Count} pages");
        }

        // A picture of it.
        var (shown, _) = Laid(NestedDocument(), EditorViewMode.Page, 900, 700);
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(900, 700), new Vector(96, 96));
        bitmap.Render(shown);
        bitmap.Save(Path.Combine(AppContext.BaseDirectory, "shots", "nested-tables.png"));
    }
}

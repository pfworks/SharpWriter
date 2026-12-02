using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// A table whose first cell holds more text than a page: a lead paragraph,
    /// then <paramref name="rows"/> × 2 with cell (0, 0) the tall one — merged
    /// down every row when <paramref name="merged"/> — and a paragraph after.
    /// </summary>
    static TextDocument TallTable(int rows, bool merged, int repeats = 30, int leadParagraphs = 1)
    {
        var lead = Enumerable.Range(0, leadParagraphs)
            .Select(i => new Paragraph(new[] { new Run($"Lead {i}. {Body}") }, new ParagraphFormat()))
            .ToList();
        var document = new TextDocument(lead);
        document.Insert(document.Length, TableOperations.BuildTable(1, rows, 2));

        var texts = new Dictionary<(int, int), string> { [(0, 0)] = string.Join(" ", Enumerable.Repeat(Body, repeats)) };
        for (var r = 0; r < rows; r++) texts[(r, 1)] = $"Beside, row {r}";

        foreach (var ((row, column), text) in texts.OrderByDescending(t => t.Key))
        {
            var at = document.StartOfParagraph(document.Tables()[0].Cell(row, column)[0]);
            document.Replace(at, 0, DocumentFragment.FromText(text));
        }

        if (merged) Merge(document, 0, 0, rows - 1, 0);
        document.Replace(document.Length, 0, DocumentFragment.FromText("After the table."));
        return document;
    }

    static void TallBands()
    {
        Console.WriteLine("Rows taller than a page");

        foreach (var (name, document) in new[]
                 {
                     ("one row", TallTable(1, merged: false)),
                     ("rows tied by a merged cell", TallTable(3, merged: true)),
                 })
        {
            var editor = Harness.NewEditor(document, EditorViewMode.Page);
            Lay(editor, 900, 1200);
            var probe = new Probe(editor);
            var pages = probe.PageContents();
            var lines = probe.Lines();
            var tall = document.Tables()[0].Cell(0, 0)[0];
            var tallLines = lines.Where(l => l.Para == tall).OrderBy(l => l.AbsStart).ToList();

            int PageOf(double y) => pages.FindIndex(p => y >= p.Top - 0.5 && y < p.Bottom);
            var tallPages = tallLines.Select(l => PageOf(l.Y)).Distinct().Count();

            Check($"{name}: a cell taller than a page runs on across pages", tallPages >= 2,
                  $"{tallPages} pages, {tallLines.Count} lines");
            Check($"{name}: no line falls outside its page's text area",
                  lines.All(l => PageOf(l.Y) is var p && p >= 0 && l.Y + l.Height <= pages[p].Bottom + 0.5));
            Check($"{name}: every character of the cell is on some page, in order",
                  tallLines.Count > 0 &&
                  tallLines[0].AbsStart == document.StartOfParagraph(tall) &&
                  tallLines.Zip(tallLines.Skip(1)).All(p => p.Second.AbsStart == p.First.AbsEnd) &&
                  tallLines[^1].AbsEnd == document.StartOfParagraph(tall) + document.Paragraphs[tall].Length);

            var boxes = probe.TableCells();
            Check($"{name}: the cell is drawn as a box on each page it crosses, each inside its page",
                  boxes.Select(b => PageOf(b.Top)).Distinct().Count() >= tallPages &&
                  boxes.All(b => PageOf(b.Top) is var p && p >= 0 && b.Bottom <= pages[p].Bottom + 0.5));

            var after = lines.Where(l => l.Para == document.Paragraphs.Count - 1).ToList();
            var lastBox = boxes.OrderBy(b => b.Bottom).Last();
            Check($"{name}: the text after the table follows its last piece",
                  after.Count > 0 && PageOf(after[0].Y) == PageOf(lastBox.Top) && after[0].Y >= lastBox.Bottom - 0.5);

            // The caret finds the text on the later page.
            var late = tallLines[^1].AbsStart;
            editor.SetSelection(late, late);
            Check($"{name}: the caret goes to the part on the later page",
                  PageOf(probe.CaretRect().Y) == PageOf(tallLines[^1].Y) && PageOf(tallLines[^1].Y) > 0);

            if (name == "rows tied by a merged cell")
            {
                var beside = lines.Where(l => document.Paragraphs[l.Para].Text.StartsWith("Beside")).ToList();
                Check("the short cells beside a merged tall one stay at the top of the band",
                      beside.Count == 3 && beside.All(l => PageOf(l.Y) == PageOf(tallLines[0].Y)));
            }
        }

        // A band that fits on a page is still kept whole.
        var fitting = Harness.NewEditor(TallTable(1, merged: false, repeats: 3, leadParagraphs: 6), EditorViewMode.Page);
        Lay(fitting, 900, 1200);
        var fitProbe = new Probe(fitting);
        var fitPages = fitProbe.PageContents();
        var fitBoxes = fitProbe.TableCells();
        Check("a row that fits on a page is still kept whole",
              fitBoxes.All(b => fitPages.Any(p => b.Top >= p.Top - 0.5 && b.Bottom <= p.Bottom + 0.5)) &&
              fitBoxes.Count == 2);

        // On the text screen too.
        var text = Harness.NewEditor(TallTable(1, merged: false, repeats: 20), EditorViewMode.Text);
        Lay(text, 900, 1200);
        var textProbe = new Probe(text);
        var textPages = textProbe.PageContents();
        var textTall = textProbe.Lines().Where(l => l.Para == 1).ToList();
        Check("on the text screen a tall cell runs on across text pages, within them",
              textTall.Select(l => textPages.FindIndex(p => l.Y >= p.Top - 0.5 && l.Y < p.Bottom)).Distinct().Count() >= 2 &&
              textTall.All(l => textPages.Any(p => l.Y >= p.Top - 0.5 && l.Y + l.Height <= p.Bottom + 0.5)));

        // A picture of it.
        var shots = Path.Combine(AppContext.BaseDirectory, "shots");
        var shown = Harness.NewEditor(TallTable(3, merged: true), EditorViewMode.Page);
        shown.Zoom = 0.45;
        Lay(shown, 640, 1100);
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(640, 1100), new Vector(96, 96));
        bitmap.Render(shown);
        bitmap.Save(Path.Combine(shots, "tall-band.png"));
    }
}

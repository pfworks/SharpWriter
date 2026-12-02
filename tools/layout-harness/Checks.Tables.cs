using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

/// <summary>
/// Merged table cells, laid out: boxes that tile the table, text that wraps to
/// the merged width, rows that grow to hold a tall cell, navigation that skips
/// covered positions, and bands of rows that a page break may not cut.
/// </summary>
public static partial class Checks
{
    /// <summary>
    /// A 4 × 3 table with a cell merged across the whole top row, and a cell
    /// merged down column 0 through rows 1-3 holding enough text to be taller
    /// than those three rows would otherwise be:
    ///
    ///   +-------- Wide --------+
    ///   | Tall | r1c1 | r1c2   |
    ///   |  ..  | r2c1 | r2c2   |
    ///   |  ..  | r3c1 | r3c2   |
    /// </summary>
    static TextDocument MergedTableDocument(int leadParagraphs = 1)
    {
        var lead = Enumerable.Range(0, leadParagraphs)
            .Select(i => new Paragraph(new[] { new Run($"Lead {i}. {Body}") }, new ParagraphFormat()))
            .ToList();
        var document = new TextDocument(lead);

        document.Insert(document.Length, TableOperations.BuildTable(1, 4, 3));

        var texts = new Dictionary<(int, int), string>
        {
            [(0, 0)] = "Wide",
            [(1, 0)] = Body,
            [(1, 1)] = "r1c1", [(1, 2)] = "r1c2",
            [(2, 1)] = "r2c1", [(2, 2)] = "r2c2",
            [(3, 1)] = "r3c1", [(3, 2)] = "r3c2",
        };

        // Last cell first, so earlier offsets do not move under us.
        foreach (var ((row, column), text) in texts.OrderByDescending(t => t.Key))
        {
            var at = document.StartOfParagraph(document.Tables()[0].Cell(row, column)[0]);
            document.Replace(at, 0, DocumentFragment.FromText(text));
        }

        Merge(document, 0, 0, 0, 2);
        Merge(document, 1, 0, 3, 0);
        return document;
    }

    static void Merge(TextDocument document, int top, int left, int bottom, int right)
    {
        var region = document.Tables()[0];
        var (start, length) = document.SpanOf(region);
        document.Replace(start, length,
            TableOperations.MergeCells(region, document.Paragraphs, top, left, bottom, right)!);
    }

    static int CellStart(DocumentEditor editor, int row, int column) =>
        editor.Document.StartOfParagraph(editor.Document.Tables()[0].Cell(row, column)[0]);

    static void Lay(DocumentEditor editor, double w, double h)
    {
        editor.Measure(new Size(w, h));
        editor.Arrange(new Rect(0, 0, w, h));
    }

    static void MergedTables()
    {
        MergedGeometry();
        MergedPixels();
        MergedNavigation();
        MergedEditing();
        MergedPaging();
    }

    static void MergedGeometry()
    {
        Console.WriteLine("Merged cells: geometry");

        var editor = Harness.NewEditor(MergedTableDocument(), EditorViewMode.Draft);
        Lay(editor, 500, 800);

        var probe = new Probe(editor);
        var boxes = probe.TableCells();
        var region = editor.Document.Tables()[0];

        Check("one box per cell, none for covered positions", boxes.Count == 8, $"{boxes.Count}");
        if (boxes.Count != 8) return;

        // The boxes tile the table exactly: no gaps, no overlaps.
        var bounds = boxes.Aggregate((a, b) => a.Union(b));
        var area = boxes.Sum(b => b.Width * b.Height);
        Check("the boxes tile the table", Math.Abs(area - bounds.Width * bounds.Height) < 1,
              $"{area:F0} vs {bounds.Width * bounds.Height:F0}");

        var overlaps = 0;
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
            {
                var both = boxes[i].Intersect(boxes[j]);
                if (both.Width > 0.5 && both.Height > 0.5) overlaps++;
            }
        Check("no two boxes overlap", overlaps == 0, $"{overlaps}");

        var wide = boxes.OrderBy(b => b.Y).First();
        var rest = boxes.Where(b => b != wide).ToList();
        var tall = rest.OrderBy(b => b.X).First();
        var right = rest.Where(b => b != tall).OrderBy(b => b.Y).ThenBy(b => b.X).ToList();

        Check("the wide cell spans the table", Math.Abs(wide.Width - bounds.Width) < 0.5,
              $"{wide.Width:F1} vs {bounds.Width:F1}");
        Check("the tall cell spans three rows",
              Math.Abs(tall.Top - right[0].Top) < 0.5 && Math.Abs(tall.Bottom - right[^1].Bottom) < 0.5,
              $"tall y[{tall.Top:F0}..{tall.Bottom:F0}] rows y[{right[0].Top:F0}..{right[^1].Bottom:F0}]");

        // The tall cell needs more than three one-line rows; the extra goes to
        // the last row it spans, leaving the rows above it at their natural height.
        Check("the last spanned row grew to hold the tall cell",
              right[4].Height > right[0].Height * 2 && Math.Abs(right[0].Height - right[2].Height) < 0.5,
              $"row heights {right[0].Height:F0}, {right[2].Height:F0}, {right[4].Height:F0}");

        var lines = probe.Lines();
        var tallPara = region.Cell(1, 0)[0];
        var tallLines = lines.Where(l => l.Para == tallPara).ToList();
        Check("the tall cell's text fits inside it",
              tallLines.Count > 3 && tallLines.Max(l => l.Y + l.Height) <= tall.Bottom + 0.5,
              $"{tallLines.Count} lines, last ends {tallLines.Max(l => l.Y + l.Height):F0}, cell {tall.Bottom:F0}");
        Check("and wraps to its own column",
              tallLines.All(l => l.X >= tall.X && l.X + l.ColumnWidth <= tall.Right + 0.5));

        var widePara = region.Cell(0, 0)[0];
        var wideLine = lines.First(l => l.Para == widePara);
        Check("the wide cell's text wraps to the merged width",
              wideLine.ColumnWidth > tall.Width * 2,
              $"{wideLine.ColumnWidth:F0} against one column of {tall.Width:F0}");
    }

    static void MergedPixels()
    {
        Console.WriteLine("Merged cells: what gets painted");

        const int w = 500, h = 400;
        var editor = Harness.NewEditor(MergedTableDocument(), EditorViewMode.Draft);
        var pixels = Harness.Render(editor, w, h);

        var boxes = new Probe(editor).TableCells();
        var wide = boxes.OrderBy(b => b.Y).First();
        var tall = boxes.Where(b => b != wide).OrderBy(b => b.X).First();
        var cell11 = boxes.Where(b => b != wide && b != tall).OrderBy(b => b.Y).ThenBy(b => b.X).First();

        // Border grey, and nothing else: text is near-black, anti-aliasing
        // aside, and this asks for a tight match on a mid grey.
        static bool Border(byte[] p, int x, int y)
        {
            var i = (y * w + x) * 4;
            int b = p[i], g = p[i + 1], r = p[i + 2];
            return Math.Abs(r - 0x80) < 24 && Math.Abs(g - 0x80) < 24 && Math.Abs(b - 0x80) < 24;
        }

        int Column(double x, double top, double bottom)
        {
            var hits = 0;
            for (var y = (int)top + 3; y < (int)bottom - 3; y++)
                for (var dx = -1; dx <= 1; dx++)
                    if (Border(pixels, (int)Math.Round(x) + dx, y)) { hits++; break; }
            return hits;
        }

        int Row(double y, double left, double right)
        {
            var hits = 0;
            for (var x = (int)left + 3; x < (int)right - 3; x++)
                for (var dy = -1; dy <= 1; dy++)
                    if (Border(pixels, x, (int)Math.Round(y) + dy)) { hits++; break; }
            return hits;
        }

        // A grid line runs down at the tall cell's right edge: present beside
        // the rows, absent across the wide cell above.
        var control = Column(tall.Right, cell11.Top, cell11.Bottom);
        var acrossWide = Column(tall.Right, wide.Top, wide.Bottom);
        Check("a real grid line is painted (control)", control > (cell11.Height - 6) * 0.8, $"{control}px");
        Check("no grid line is painted inside the wide cell", acrossWide == 0, $"{acrossWide}px");

        // The row lines stop at the tall cell's edge rather than crossing it.
        var rowLine = Row(cell11.Bottom, cell11.Left, cell11.Right);
        var acrossTall = Row(cell11.Bottom, tall.Left, tall.Right);
        Check("a real row line is painted (control)", rowLine > (cell11.Width - 6) * 0.8, $"{rowLine}px");
        Check("no row line is painted across the tall cell",
              acrossTall < (tall.Width - 6) * 0.3, $"{acrossTall}px of {tall.Width - 6:F0}");
    }

    static void MergedNavigation()
    {
        Console.WriteLine("Merged cells: navigation");

        var editor = Harness.NewEditor(MergedTableDocument(), EditorViewMode.Draft);
        Lay(editor, 500, 800);
        var probe = new Probe(editor);

        // Tab visits each cell once, skipping what a merge covers.
        editor.SelectRange(CellStart(editor, 0, 0), 0);
        var visited = new List<string>();
        for (var i = 0; i < 7; i++)
        {
            editor.MoveToAdjacentCell(1);
            visited.Add(editor.CurrentCell is { } c ? $"{c.Row},{c.Column}" : "?");
        }
        var order = string.Join(" ", visited);
        Check("Tab skips covered positions", order == "1,0 1,1 1,2 2,1 2,2 3,1 3,2", order);

        string Step(int row, int column, int direction)
        {
            editor.SelectRange(CellStart(editor, row, column), 0);
            Lay(editor, 500, 800);
            var target = probe.OffsetInAdjacentRow(direction);
            if (target == null) return "leaves";
            editor.SelectRange(target.Value, 0);
            return editor.CurrentCell is { } c ? $"{c.Row},{c.Column}" : "?";
        }

        Check("Down from the wide cell enters the tall one", Step(0, 0, 1) == "1,0", Step(0, 0, 1));
        Check("Up from the tall cell enters the wide one", Step(1, 0, -1) == "0,0", Step(1, 0, -1));
        Check("Up from beside the tall cell enters the wide one", Step(1, 2, -1) == "0,0", Step(1, 2, -1));
        Check("Down within a column is unchanged", Step(1, 1, 1) == "2,1", Step(1, 1, 1));
        Check("Down off the last row leaves the table", Step(3, 2, 1) == "leaves", Step(3, 2, 1));
    }

    static void MergedEditing()
    {
        Console.WriteLine("Merged cells: editing through the editor");

        var editor = Harness.NewEditor(MergedTableDocument(), EditorViewMode.Draft);
        Lay(editor, 500, 800);
        var probe = new Probe(editor);

        editor.SelectRange(CellStart(editor, 1, 1), 0);
        Check("a collapsed caret has nothing to merge", !editor.CanMergeSelection);

        // Select from r2c1 into r3c2: a 2 × 2 block.
        var from = CellStart(editor, 2, 1);
        var to = CellStart(editor, 3, 2) + 2;
        editor.SelectRange(from, to - from);
        Check("a selection across cells can merge", editor.CanMergeSelection);

        var textBefore = editor.Text;
        editor.MergeSelectedCells();
        Lay(editor, 500, 800);

        Check("merging leaves one box fewer per absorbed cell", probe.TableCells().Count == 5,
              $"{probe.TableCells().Count}");
        Check("the caret lands in the merged cell",
              editor.CurrentCell is { Row: 2, Column: 1, RowSpan: 2, ColumnSpan: 2 },
              editor.CurrentCell?.ToString() ?? "none");
        Check("no text was lost",
              new string(textBefore.Where(char.IsLetterOrDigit).ToArray()) ==
              new string(editor.Text.Where(char.IsLetterOrDigit).ToArray()));

        editor.PerformUndo();
        Lay(editor, 500, 800);
        Check("undo restores the cells", probe.TableCells().Count == 8, $"{probe.TableCells().Count}");

        // Splitting a plain cell in two divides a grid column, so the widths
        // become concrete — and must still add up to the page's text column.
        editor.SelectRange(CellStart(editor, 1, 1), 0);
        Check("the dialog's rule agrees", editor.CanSplitCurrentCell(1, 2));
        editor.SplitCurrentCell(1, 2);
        Lay(editor, 500, 800);

        var format = editor.Document.Tables()[0].Format;
        Check("a split adds a grid column", format.ColumnCount == 4, $"{format.ColumnCount}");
        Check("the widths still fill the page's text column",
              Math.Abs(format.ColumnWidths.Sum() - editor.PageSetup.ContentWidth) < 0.5,
              $"{format.ColumnWidths.Sum():F1} vs {editor.PageSetup.ContentWidth:F1}");
        Check("the split leaves nine boxes", probe.TableCells().Count == 9, $"{probe.TableCells().Count}");

        editor.PerformUndo();
        Lay(editor, 500, 800);

        // Deleting the row of a tall cell takes every row it spans.
        editor.SelectRange(CellStart(editor, 1, 0), 0);
        editor.DeleteTableRow();
        Check("deleting a tall cell's row takes all three",
              editor.Document.Tables()[0].RowCount == 1, $"{editor.Document.Tables()[0].RowCount}");
    }

    static void MergedPaging()
    {
        Console.WriteLine("Merged cells: page breaks");

        // Push the table down a little at a time, so at some point the band of
        // rows the tall cell ties together meets the bottom of the page.
        var straddled = 0;
        var splitTables = 0;

        const int tries = 40;
        for (var lead = 0; lead < tries; lead++)
        {
            var editor = Harness.NewEditor(MergedTableDocument(lead), EditorViewMode.Page);
            Lay(editor, 900, 1200);

            var probe = new Probe(editor);
            var pages = probe.PageContents();
            var boxes = probe.TableCells();

            int PageOf(Rect box) => pages.FindIndex(p => box.Top >= p.Top - 0.5 && box.Top < p.Bottom);

            foreach (var box in boxes)
            {
                var page = PageOf(box);
                if (page < 0 || box.Bottom > pages[page].Bottom + 0.5) straddled++;
            }

            if (boxes.Select(PageOf).Distinct().Count() > 1) splitTables++;
        }

        Check("the table did meet a page break", splitTables > 0, $"{splitTables} of {tries} layouts");
        Check("no cell is cut by a page break", straddled == 0, $"{straddled}");
    }

    /// <summary>Pictures of a merged table, in draft and on the page.</summary>
    public static void TableScreenshots(string directory)
    {
        foreach (var (name, mode, w, h) in new[]
                 {
                     ("merged-draft", EditorViewMode.Draft, 500, 400),
                     ("merged-page", EditorViewMode.Page, 900, 700),
                 })
        {
            var editor = Harness.NewEditor(MergedTableDocument(), mode);
            Lay(editor, w, h);

            using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(
                new PixelSize(w, h), new Vector(96, 96));
            bmp.Render(editor);
            bmp.Save(Path.Combine(directory, name + ".png"));
        }
    }
}

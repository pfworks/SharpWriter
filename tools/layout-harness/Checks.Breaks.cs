using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// <paramref name="count"/> short paragraphs "Paragraph n", with the given
    /// breaks before some of them, in a section of <paramref name="columns"/>.
    /// </summary>
    static TextDocument WithBreaks(int count, Dictionary<int, BreakKind> breaks, int columns = 1, bool lineBetween = false,
                                   string? text = null)
    {
        var paragraphs = new List<Paragraph>();
        for (var i = 0; i < count; i++)
        {
            var p = new Paragraph($"Paragraph {i}. {text ?? ""}");
            paragraphs.Add(breaks.TryGetValue(i, out var kind) ? p.WithFormat(p.Format with { BreakBefore = kind }) : p);
        }
        return new TextDocument(paragraphs) { PageSetup = PageSetup.Default with { Columns = columns, LineBetween = lineBetween } };
    }

    static void Breaks()
    {
        Console.WriteLine("Page and column breaks");

        // Which page, and which column of a section in this many, a paragraph starts in.
        (int Page, int Column) Where(Probe probe, int paragraph, int columns = 1)
        {
            var pages = probe.Pages();
            var line = probe.Lines().First(l => l.Para == paragraph);
            var page = pages.FindIndex(p => line.Y >= p.Content.Y - 0.5 && line.Y < p.Content.Bottom);
            var setup = PageSetup.Default with { Columns = columns };
            var step = (setup.ColumnWidth + setup.ColumnSpacing) * PageSetup.PointsToDips;
            return (page, (int)Math.Floor((line.X - pages[page].Content.X + 0.5) / step));
        }

        // A page break.
        var (_, probe) = Laid(WithBreaks(4, new() { [2] = BreakKind.Page }), EditorViewMode.Page);
        Check("a page break starts its paragraph on the next page",
              probe.Pages().Count == 2 && Where(probe, 1).Page == 0 && Where(probe, 2).Page == 1 && Where(probe, 3).Page == 1,
              $"{probe.Pages().Count} pages");
        var two = probe.Lines().First(l => l.Para == 2);
        Check("at the top of its text area", Math.Abs(two.Y - probe.Pages()[1].Content.Y) < 0.5);

        // Before the first paragraph, a blank first page, as Word's break character makes (27).
        (_, probe) = Laid(WithBreaks(2, new() { [0] = BreakKind.Page }), EditorViewMode.Page);
        Check("a page break before the first paragraph leaves a blank first page", probe.Pages().Count == 2 && probe.Lines().All(l => l.Page == 1));

        // A column break.
        (_, probe) = Laid(WithBreaks(4, new() { [2] = BreakKind.Column }, columns: 2), EditorViewMode.Page);
        Check("a column break starts its paragraph in the next column, on the same page",
              probe.Pages().Count == 1 && Where(probe, 1, 2) == (0, 0) && Where(probe, 2, 2) == (0, 1),
              $"{Where(probe, 1, 2)} then {Where(probe, 2, 2)}");
        (_, probe) = Laid(WithBreaks(4, new() { [1] = BreakKind.Column, [2] = BreakKind.Column }, columns: 2), EditorViewMode.Page);
        Check("from the last column, a column break goes to the next page",
              probe.Pages().Count == 2 && Where(probe, 2, 2) == (1, 0), $"{Where(probe, 2, 2)}");
        (_, probe) = Laid(WithBreaks(4, new() { [2] = BreakKind.Column }), EditorViewMode.Page);
        Check("in one column, a column break is a page break", probe.Pages().Count == 2 && Where(probe, 2).Page == 1);
        (_, probe) = Laid(WithBreaks(4, new() { [2] = BreakKind.Page }, columns: 2), EditorViewMode.Page);
        Check("in columns, a page break skips the rest of the page's columns",
              probe.Pages().Count == 2 && Where(probe, 2, 2) == (1, 0), $"{Where(probe, 2, 2)}");

        // Through the editor: inserted, removed by Backspace and by Delete, and undone.
        var (editor, edited) = Laid(WithBreaks(3, new()), EditorViewMode.Page);
        var middle = editor.Document.StartOfParagraph(1) + 5;
        editor.SetSelection(middle, middle);
        editor.InsertBreak(BreakKind.Page);
        Laid(editor);
        Check("a page break inserted mid-paragraph splits it, the rest on the next page",
              editor.Document.Paragraphs.Count == 4 && editor.Document.Paragraphs[2].Format.BreakBefore == BreakKind.Page &&
              edited.Pages().Count == 2 && Where(edited, 2).Page == 1 && editor.Document.GetText().Replace("\n", "|") ==
              "Paragraph 0. |Parag|raph 1. |Paragraph 2. ",
              editor.Document.GetText().Replace("\n", "|"));

        var afterBreak = editor.Document.StartOfParagraph(2);
        editor.SetSelection(afterBreak, afterBreak);
        editor.DeleteSelectionOr(-1);
        Laid(editor);
        Check("Backspace after a break removes the break, not the paragraph mark",
              editor.Document.Paragraphs.Count == 4 && editor.Document.Paragraphs.All(p => p.Format.BreakBefore == BreakKind.None) &&
              edited.Pages().Count == 1 && edited.CaretRect().Y < edited.Pages()[0].Content.Bottom);
        editor.PerformUndo();
        Laid(editor);
        Check("and undo puts the break back", editor.Document.Paragraphs[2].Format.BreakBefore == BreakKind.Page && edited.Pages().Count == 2);

        var beforeBreak = editor.Document.StartOfParagraph(2) - 1;
        editor.SetSelection(beforeBreak, beforeBreak);
        editor.DeleteSelectionOr(1);
        Laid(editor);
        Check("Delete before a break removes it too, leaving the paragraphs apart",
              editor.Document.Paragraphs.Count == 4 && editor.Document.Paragraphs[2].Format.BreakBefore == BreakKind.None);
        editor.PerformUndo();
        editor.PerformUndo();
        Laid(editor);
        Check("and undoing the insertion joins the paragraph again",
              editor.Document.Paragraphs.Count == 3 && editor.Document.Paragraphs.All(p => p.Format.BreakBefore == BreakKind.None),
              editor.Document.GetText().Replace("\n", "|"));

        // In a table there is nowhere for a break to go.
        var tabled = TextDocument.FromText("Before");
        tabled.Insert(tabled.Length, TableOperations.BuildTable(1, 2, 2));
        var (tableEditor, _) = Laid(tabled, EditorViewMode.Page);
        var inCell = tabled.StartOfParagraph(tabled.Tables()[0].Cell(0, 0)[0]);
        tableEditor.SetSelection(inCell, inCell);
        var length = tabled.Length;
        tableEditor.InsertBreak(BreakKind.Page);
        Check("no break can be put in a table", !tableEditor.CanInsertBreak && tabled.Length == length);

        // Draft view marks a break where it is; the text screen breaks the page.
        (_, probe) = Laid(WithBreaks(3, new() { [1] = BreakKind.Page, [2] = BreakKind.Column }), EditorViewMode.Draft);
        var marks = probe.SectionMarks();
        var lines = probe.Lines();
        Check("draft view draws a labelled rule for each break, between the paragraphs",
              marks.Count == 2 &&
              marks[0].Y >= lines.First(l => l.Para == 0).Y && marks[0].Bottom <= lines.First(l => l.Para == 1).Y + 0.5 &&
              marks[1].Bottom <= lines.First(l => l.Para == 2).Y + 0.5, $"{marks.Count} marks");
        (_, probe) = Laid(WithBreaks(3, new() { [1] = BreakKind.Page }), EditorViewMode.Text);
        Check("the text screen starts a new text page at a page break", probe.Pages().Count == 2);

        // A line between columns.
        const double dips = PageSetup.PointsToDips;
        var setup = PageSetup.Default with { Columns = 2 };
        (_, probe) = Laid(WithBreaks(80, new(), columns: 2, lineBetween: true, text: Long), EditorViewMode.Page);
        var rules = probe.ColumnRules();
        var pagesWithSecond = probe.Pages().Select((p, i) => i)
            .Count(i => probe.Lines().Any(l => l.X > probe.Pages()[i].Content.X + setup.ColumnWidth * dips + 1 &&
                                               l.Y >= probe.Pages()[i].Content.Y && l.Y < probe.Pages()[i].Content.Bottom));
        var gapMiddle = probe.Pages()[0].Content.X + (setup.ColumnWidth + setup.ColumnSpacing / 2) * dips;
        Check("a line runs down the gap on each page whose second column has text",
              rules.Count == pagesWithSecond && rules.Count >= 2 && rules.All(r => r.From.X == r.To.X),
              $"{rules.Count} lines, {pagesWithSecond} pages");
        Check("down the middle of the gap, from the text's top to its foot",
              Math.Abs(rules[0].From.X - gapMiddle) < 0.5 &&
              Math.Abs(rules[0].From.Y - probe.Pages()[0].Content.Y) < 0.5 && rules[0].To.Y <= probe.Pages()[0].Content.Bottom + 0.5 &&
              rules[0].To.Y > probe.Pages()[0].Content.Bottom - 40, $"x {rules[0].From.X:F1} vs {gapMiddle:F1}, y {rules[0].From.Y:F0}-{rules[0].To.Y:F0}");

        (_, probe) = Laid(WithBreaks(3, new(), columns: 2, lineBetween: true), EditorViewMode.Page);
        Check("no line beside an empty column", probe.ColumnRules().Count == 0);
        (_, probe) = Laid(WithBreaks(80, new(), columns: 2, text: Long), EditorViewMode.Page);
        Check("and none unless the section asks for it", probe.ColumnRules().Count == 0);
        (_, probe) = Laid(WithBreaks(80, new(), columns: 2, lineBetween: true, text: Long), EditorViewMode.Text);
        Check("the text screen draws it too", probe.ColumnRules().Count >= 2);

        // Painted, and printed: dark pixels down the middle of the gap.
        var (shown, shownProbe) = Laid(WithBreaks(80, new(), columns: 2, lineBetween: true, text: Long), EditorViewMode.Page);
        var rule = shownProbe.ColumnRules()[0];
        var page0 = shownProbe.Pages()[0].Paper;
        foreach (var (name, print) in new[] { ("drawn", false), ("printed", true) })
        {
            var w = (int)Math.Ceiling(print ? page0.Width : 1300);
            var h = (int)Math.Ceiling(print ? page0.Height : 900);
            using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            if (print)
            {
                using var context = bitmap.CreateDrawingContext();
                shown.RenderPageForPrint(context, 0);
            }
            else
            {
                bitmap.Render(shown);
            }

            var pixels = Harness.Pixels(bitmap, w, h);
            var x = (int)Math.Round(rule.From.X - (print ? page0.X : 0));
            var y0 = (int)(rule.From.Y - (print ? page0.Y : 0)) + 5;
            var dark = 0;
            for (var y = y0; y < Math.Min(h, y0 + 300); y++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var i = (y * w + x + dx) * 4;
                    // A hairline on a whole-pixel x is shared, grey, between two pixels.
                    if (pixels[i] < 180 && pixels[i + 1] < 180 && pixels[i + 2] < 180) { dark++; break; }
                }
            Check($"the line is {name}, dark down the gap", dark > 280, $"{dark} of 300 rows");
            if (!print) bitmap.Save(Path.Combine(AppContext.BaseDirectory, "shots", "column-line.png"));
        }
    }
}

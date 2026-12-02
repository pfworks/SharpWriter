using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 45: index marks taking no room until formatting marks show them;
    /// the index built from them, in Word's order and look, in balanced
    /// columns, over pages, its page numbers following the marks.
    /// </summary>
    static void IndexChecks()
    {
        Console.WriteLine("Index marks and the index");
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 12 });
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        Run M(string entry, string? see = null) => Run.ForIndexMark(new IndexMarkContent(entry, see), body);
        Run T(string text) => new(text, body);

        // Word's own example (FEATURES.md, Phase 45): a page break before Carrots.
        TextDocument Sample(IndexContent index) => new(new[]
        {
            new Paragraph(new[] { T("Apples"), M("Apples"), T(" grow"), M("Apples:Green"), T(" on trees.") }),
            new Paragraph(new[] { T("Pears"), M("Pears", "See Fruit"), M("Apples"), T(" are like apples.") }),
            new Paragraph(new[] { T("Carrots"), M("Carrots"), T(" grow underground.") }, ParagraphFormat.Default with { BreakBefore = BreakKind.Page }),
            new Paragraph(new[] { T("Zucchini"), M("zucchini"), T(" and 3D"), M("3D printing"), T(" printing.") }),
            new Paragraph(new[] { Run.ForIndex(index, body) }),
        }) { Styles = sheet };

        var (editor, probe) = Laid(Sample(new IndexContent()), EditorViewMode.Page, 900, 1300);
        var rows = editor.IndexRowsLaid();
        string Texts(IEnumerable<(int Page, Rect Bounds, IReadOnlyList<string> Lines, int Level)> r) => string.Join(" | ", r.Select(x => string.Join(" ", x.Lines)));
        Check("the index lists Word's six entries, in Word's order and words", Texts(rows) == "3D printing, 2 | Apples, 1 | Green, 1 | Carrots, 2 | Pears. See Fruit | zucchini, 2", Texts(rows));
        Check("the subentry one level in", rows.Select(r => r.Level).SequenceEqual(new[] { 1, 1, 2, 1, 1, 1 }));
        var lefts = rows.Select(r => Math.Round(r.Bounds.X)).Distinct().ToList();
        Check("in two columns, three rows each: balanced", lefts.Count == 2 && rows.Count(r => Math.Round(r.Bounds.X) == lefts[0]) == 3, string.Join(",", lefts));
        Check("both on the index's page, below its line", rows.All(r => r.Page == 1), string.Join(",", rows.Select(r => r.Page)));

        // A mark takes no room; formatting marks show it as Word's field.
        var mark = "Apples".Length;
        editor.SetSelection(mark, mark);
        var at = probe.CaretRect().X;
        editor.SetSelection(mark + 1, mark + 1);
        Check("a mark takes no room", Math.Abs(probe.CaretRect().X - at) < 0.5, $"{probe.CaretRect().X - at:F1} DIPs");
        editor.ShowMarks = true;
        editor.SetSelection(0, 0);   // a new place, so the caret is worked out again
        editor.SetSelection(mark + 1, mark + 1);
        var shown = probe.CaretRect().X - at;
        Check("with formatting marks it shows, as {XE \"Apples\"}", shown > 40, $"{shown:F1} DIPs");
        using (var marked = new RenderTargetBitmap(new PixelSize(900, 400), new Vector(96, 96)))
        {
            marked.Render(editor);
            marked.Save(Path.Combine(AppContext.BaseDirectory, "shots", "index-marks.png"));
        }
        editor.ShowMarks = false;

        // Text pushed down a page: the marks' pages follow, the second Apples now a page on.
        editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1));
        editor.ReplaceSelection(new DocumentFragment(Enumerable.Range(0, 60).Select(_ => new Paragraph(new[] { T("Filler.") })).Append(new Paragraph(Array.Empty<Run>())).ToList()));
        rows = editor.IndexRowsLaid();
        Check("a mark moved to another page: the index says so", Texts(rows).Contains("Apples, 1, 2") && Texts(rows).Contains("Carrots, 3"), Texts(rows));
        editor.PerformUndo();
        Check("undo puts it back", Texts(editor.IndexRowsLaid()).Contains("Apples, 1 |"), Texts(editor.IndexRowsLaid()));

        using (var bmp = new RenderTargetBitmap(new PixelSize(900, 1300), new Vector(96, 96)))
        {
            editor.SetSelection(0, 0);
            bmp.Render(editor);
            bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "index.png"));
        }

        // Right-aligned numbers and letter headings, as the Index dialog offers.
        var (fancy, _) = Laid(Sample(new IndexContent { Columns = 1, LetterHeadings = true, RightAlign = true }), EditorViewMode.Page, 900, 1300);
        var fancyRows = fancy.IndexRowsLaid();
        Check("letter headings: 3, A, C, P, Z", string.Join(",", fancyRows.Where(r => r.Level == 0).Select(r => r.Lines[0])) == "3,A,C,P,Z",
              string.Join(",", fancyRows.Where(r => r.Level == 0).Select(r => r.Lines[0])));
        Check("right-aligned: the number after a tab, one column", fancyRows.Any(r => r.Lines[0] == "Apples\t1") && fancyRows.Select(r => Math.Round(r.Bounds.X)).Distinct().Count() == 1);
        using (var bmp = new RenderTargetBitmap(new PixelSize(900, 1300), new Vector(96, 96)))
        {
            bmp.Render(fancy);
            bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "index-letters.png"));
        }

        // Draft view has no pages: the entries, without numbers.
        var (draft, _) = Laid(Sample(new IndexContent()), EditorViewMode.Draft, 900, 1300);
        Check("draft view: the entries without page numbers", Texts(draft.IndexRowsLaid()) == "3D printing | Apples | Green | Carrots | Pears. See Fruit | zucchini", Texts(draft.IndexRowsLaid()));

        // A long index: each page's columns filled down, the last page's balanced.
        var many = Enumerable.Range(1, 160).Select(i => new Paragraph(new[] { T($"Term {i:000}"), M($"Term {i:000}") })).ToList();
        many.Add(new Paragraph(new[] { Run.ForIndex(new IndexContent(), body) }, ParagraphFormat.Default with { BreakBefore = BreakKind.Page }));
        var (big, _) = Laid(new TextDocument(many) { Styles = sheet }, EditorViewMode.Page, 900, 1300);
        var bigRows = big.IndexRowsLaid();
        var pages = bigRows.Select(r => r.Page).Distinct().OrderBy(p => p).ToList();
        Check("160 entries go on over pages", bigRows.Count == 160 && pages.Count >= 2, $"{bigRows.Count} rows on pages {string.Join(",", pages)}");
        bool Ordered(int page)
        {
            var on = bigRows.Where(r => r.Page == page).ToList();
            var cols = on.GroupBy(r => Math.Round(r.Bounds.X)).OrderBy(g => g.Key).ToList();
            // Down the first column, then the second: each row below the last in its column.
            return cols.Count == 2 && cols.All(c => c.Zip(c.Skip(1)).All(p => p.Second.Bounds.Y >= p.First.Bounds.Bottom - 0.5));
        }
        Check("each page down one column, then the other", pages.All(Ordered));
        var full = bigRows.Where(r => r.Page == pages[0]).GroupBy(r => Math.Round(r.Bounds.X)).Select(g => g.Count()).ToList();
        Check("a full page: both columns the same length", full.Count == 2 && Math.Abs(full[0] - full[1]) <= 1, string.Join(",", full));
        var lastPage = bigRows.Where(r => r.Page == pages[^1]).GroupBy(r => Math.Round(r.Bounds.X)).Select(g => g.Count()).ToList();
        Check("the last page balanced", lastPage.Count is 1 or 2 && (lastPage.Count == 1 || Math.Abs(lastPage[0] - lastPage[1]) <= 1), string.Join(",", lastPage));
        Check("in order across pages: Term 001 first, Term 160 last", bigRows[0].Lines[0].StartsWith("Term 001") && bigRows[^1].Lines[0].StartsWith("Term 160"));

        // Nothing marked yet: a note says how.
        var (empty, _) = Laid(new TextDocument(new[] { new Paragraph(new[] { Run.ForIndex(new IndexContent(), body) }) }) { Styles = sheet }, EditorViewMode.Page, 900, 1300);
        Check("with nothing marked, a note saying how", empty.IndexRowsLaid() is { Count: 1 } note && string.Join(" ", note[0].Lines).Contains("Mark Index Entry"));

        // The text screen sets it too, in cells.
        var (text, _) = Laid(Sample(new IndexContent()), EditorViewMode.Text, 900, 1300);
        Check("the text screen sets it, two columns", text.IndexRowsLaid().Select(r => Math.Round(r.Bounds.X)).Distinct().Count() == 2);

        // In print, the same, with its pages.
        var printer = Harness.NewEditor(Sample(new IndexContent()), EditorViewMode.Page);
        var count = printer.PrepareForPrint(96);
        Check("in print: two pages, the six entries with their numbers", count == 2 && Texts(printer.IndexRowsLaid()).StartsWith("3D printing, 2 | Apples, 1"), $"{count} pages");
    }
}

using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 61: Convert Text to Table and back as one undo step each; AutoFit
    /// to contents (narrow text, its columns narrow; long text, the text's
    /// width shared out; refitted as the text changes); to the window; fixed.
    /// </summary>
    static void TableFitChecks()
    {
        Console.WriteLine("Convert and AutoFit");
        var body = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };
        var doc = new TextDocument(new[]
        {
            new Paragraph("Before.", body),
            new Paragraph("Name\tCrop\tYield", body),
            new Paragraph("Ada\tBeans\t12", body),
            new Paragraph("Bob\tKale", body),
            new Paragraph("After.", body),
        });
        var (editor, probe) = Laid(doc, EditorViewMode.Page);
        var text = editor.Document.GetText();
        editor.SetSelection(editor.Document.StartOfParagraph(1) + 1, editor.Document.StartOfParagraph(3) + 1);
        Check("the three lines are the ones to convert", editor.ParagraphsToConvert()?.Count == 3);
        editor.ConvertTextToTable(TableSeparator.Tabs, '-', 3, TableFit.Fixed);
        var table = editor.Document.Tables().FirstOrDefault();
        Check("Text to Table: 3 rows of 3, the short row padded", table is { RowCount: 3, ColumnCount: 3 } &&
              editor.Document.Paragraphs.Count == 2 + 9 && editor.Document.Paragraphs[0].Text == "Before." && editor.Document.Paragraphs[^1].Text == "After.",
              $"{table?.RowCount}x{table?.ColumnCount}, {editor.Document.Paragraphs.Count} paragraphs");
        Check("the caret in its first cell", editor.CurrentCell is { Row: 0, Column: 0 });
        var even = editor.LaidOutWidths();
        Check("fixed: the columns even across the text", even.Count == 3 && even.All(w => Math.Abs(w - 156) < 0.5), string.Join(",", even.Select(w => w.ToString("F1"))));
        editor.PerformUndo();
        Check("one undo makes it text again", editor.Document.GetText() == text);
        editor.PerformRedo();

        // AutoFit to contents: short words make narrow columns, far under the text's width.
        editor.AutoFitTable(TableFit.Contents);
        var fitted = editor.LaidOutWidths();
        Check("AutoFit to contents: each column as wide as its text", fitted.Count == 3 && fitted.Sum() < 300 && fitted[1] > fitted[2] && fitted.All(w => w > 15),
              string.Join(",", fitted.Select(w => w.ToString("F1"))));
        Check("and the widths kept for the files", editor.CurrentTable!.Format.ColumnWidths.SequenceEqual(fitted) && editor.CurrentTable.Format.Fit == TableFit.Contents);
        var cells = probe.TableCells();
        Check("the cells drawn that wide", cells.Count == 9 && Math.Abs(cells.Max(c => c.Right) - cells.Min(c => c.X) - fitted.Sum() * PageSetup.PointsToDips) < 1.5,
              $"{(cells.Max(c => c.Right) - cells.Min(c => c.X)) / PageSetup.PointsToDips:F1} pt");

        // Typing a long word into a cell widens its column as Word refits.
        var cropCell = editor.Document.StartOfParagraph(2);   // row 0, column 1: "Crop"
        editor.SetSelection(cropCell + 4, cropCell + 4);
        editor.InsertText("-and-a-very-long-name");
        var refitted = editor.LaidOutWidths();
        Check("refitted as the text changes: its column wider", refitted[1] > fitted[1] + 60, $"{fitted[1]:F1} then {refitted[1]:F1}");

        // So much text that it cannot all fit: the text's width, shared out, no column under its longest word.
        editor.SetSelection(cropCell, cropCell);
        editor.InsertText(string.Join(" ", Enumerable.Repeat("a fairly long sentence", 12)) + " ");
        var full = editor.LaidOutWidths();
        Check("too much to fit: the text's full width, shared out", Math.Abs(full.Sum() - 468) < 1 && full[1] > full[0] && full[1] > full[2] && full.All(w => w > 15),
              string.Join(",", full.Select(w => w.ToString("F1"))));

        // AutoFit to window: the text's width, in proportion; Fixed: as it is now.
        editor.AutoFitTable(TableFit.Window);
        var window = editor.LaidOutWidths();
        Check("AutoFit to window: the text's full width", Math.Abs(window.Sum() - 468) < 1 && editor.CurrentTable!.Format.Fit == TableFit.Window);
        editor.ApplyPageSetup(editor.Document.PageSetup with { MarginLeft = 36, MarginRight = 36 }, wholeDocument: true);
        var wider = editor.LaidOutWidths();
        Check("and still it when the margins narrow", Math.Abs(wider.Sum() - 540) < 1 && Math.Abs(wider[0] / wider.Sum() - window[0] / window.Sum()) < 0.001,
              wider.Sum().ToString("F1"));
        editor.AutoFitTable(TableFit.Fixed);
        Check("Fixed column width: the widths it has, kept", editor.LaidOutWidths().SequenceEqual(wider) && editor.CurrentTable!.Format.Fit == TableFit.Fixed);

        // Table to Text: the rows back as tabbed lines, one undo.
        editor.ConvertTableToText(TableSeparator.Tabs, '-');
        var lines = editor.Document.Paragraphs.Select(p => p.Text).ToList();
        Check("Table to Text: each row a line, its cells tabbed", !editor.Document.Tables().Any() && lines[2] == "Ada\tBeans\t12" && lines[3] == "Bob\tKale\t" && lines[^1] == "After.",
              string.Join(" | ", lines.Select(l => l.Length > 20 ? l[..20] : l)));
        editor.PerformUndo();
        Check("one undo, the table again", editor.Document.Tables().Count() == 1);

        // The share-out itself.
        var shared = DocumentEditor.Fit(new double[] { 100, 400 }, new double[] { 20, 60 }, 300);
        Check("the share-out: least each, the rest as each wants more", Math.Abs(shared.Sum() - 300) < 0.01 && Math.Abs(shared[0] - (20 + 220 * 80 / 420.0)) < 0.01);
    }
}

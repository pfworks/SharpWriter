using Avalonia;
using Avalonia.Media;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Every line's place, every float's and every table cell's, as text: two
    /// layouts that agree on this are the same on screen.
    /// </summary>
    static string Geometry(Probe probe) =>
        string.Join("\n", probe.Lines().Select(l =>
            $"L {l.Para} [{l.AbsStart},{l.AbsEnd}) {l.X:F2},{l.Y:F2} w{l.Width:F2} c{l.ColumnWidth:F2} h{l.Height:F2}{(l.Justified ? " J" : "")}")) +
        "\n" + string.Join("\n", probe.Floats().Select(f => $"F {f}")) +
        "\n" + string.Join("\n", probe.TableCells().Select(c => $"T {c}")) +
        "\n" + string.Join("\n", probe.PageContents().Select(p => $"P {p}")) +
        "\n" + string.Join(" ", probe.LineColours());

    /// <summary>A document with something of everything the line cache must not get wrong.</summary>
    static TextDocument CacheDocument(ImageContent image)
    {
        var document = Harness.TortureDocument(image);
        var justify = ParagraphFormat.Default with { Alignment = ParagraphAlignment.Justify };
        var spaced = ParagraphFormat.Default with { LineSpacing = 1.5 };
        var paragraphs = document.Paragraphs.ToList();
        paragraphs.Add(new Paragraph(new[] { new Run("Justified. " + Long + " " + Long) }, justify));
        paragraphs.Add(new Paragraph(new[] { new Run("One and a half spaced. " + Long) }, spaced));
        paragraphs.Add(new Paragraph("Line one" + TextDocument.LineBreak + "line two, after a line break. " + Long));
        var result = new TextDocument(paragraphs);
        result.Insert(result.Length, TableOperations.BuildTable(1, 2, 2));
        var cell = result.StartOfParagraph(result.Tables()[0].Cell(0, 0)[0]);
        result.Replace(cell, 0, DocumentFragment.FromText("A cell. " + Long));
        result.Replace(result.Length, 0, DocumentFragment.FromText("After the table. " + Long));
        return result;
    }

    static void LineCache(ImageContent image)
    {
        Console.WriteLine("Kept lines: an edited layout matches a fresh one");

        foreach (var mode in new[] { EditorViewMode.Page, EditorViewMode.Draft, EditorViewMode.Text })
        {
            var name = mode.ToString().ToLowerInvariant();
            var (editor, probe) = Laid(CacheDocument(image), mode, 1100, 900);

            // The same document, copied, laid out from nothing in a new editor
            // set up the same way — no kept line can reach it.
            string Fresh()
            {
                var copy = DocumentFile.Deserialize(DocumentFile.Serialize(editor.Document));
                var fresh = Harness.NewEditor(copy, mode);
                fresh.Zoom = editor.Zoom;
                fresh.Foreground = editor.Foreground;
                fresh.Measure(new Size(1100, 900));
                fresh.Arrange(new Rect(0, 0, 1100, 900));
                return Geometry(new Probe(fresh));
            }

            void Relay()
            {
                editor.InvalidateMeasure();
                editor.Measure(new Size(1100, 900));
                editor.Arrange(new Rect(0, 0, 1100, 900));
            }

            var steps = new (string What, Action Do)[]
            {
                ("typing in the middle of the justified paragraph", () =>
                {
                    var at = editor.Document.StartOfParagraph(editor.Document.Paragraphs.Count - 7) + 20;
                    editor.SetSelection(at, at);
                    editor.InsertText("inserted words ");
                }),
                ("typing beside the floated picture", () =>
                {
                    var at = editor.Document.StartOfParagraph(2) + 3;
                    editor.SetSelection(at, at);
                    editor.InsertText("more text to rewrap beside the picture ");
                }),
                ("deleting a paragraph mark", () =>
                {
                    var at = editor.Document.StartOfParagraph(3);
                    editor.SetSelection(at, at);
                    editor.DeleteSelectionOr(-1);
                }),
                ("typing in a table cell", () =>
                {
                    var at = editor.Document.StartOfParagraph(editor.Document.Tables()[0].Cell(0, 0)[0]) + 2;
                    editor.SetSelection(at, at);
                    editor.InsertText("cell text ");
                }),
                ("centring a paragraph", () =>
                {
                    editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1));
                    editor.ApplyParagraphFormat(f => f with { Alignment = ParagraphAlignment.Center });
                }),
                ("undoing that", () => editor.PerformUndo()),
                ("zooming in", () => editor.Zoom = 1.25),
                ("a new foreground colour", () => editor.Foreground = Brushes.DarkBlue),
                ("two columns", () => editor.SetSectionFormat(0, editor.Sections[0].Format with { Setup = PageSetup.Default with { Columns = 2 } })),
                ("a line break typed", () =>
                {
                    var at = editor.Document.StartOfParagraph(1) + 4;
                    editor.SetSelection(at, at);
                    editor.InsertText(TextDocument.LineBreak.ToString());
                }),
            };

            var failures = new List<string>();
            foreach (var (what, run) in steps)
            {
                run();
                Relay();
                var kept = Geometry(probe);
                var fresh = Fresh();
                if (kept != fresh)
                {
                    var keptLines = kept.Split('\n');
                    var freshLines = fresh.Split('\n');
                    var first = Enumerable.Range(0, Math.Min(keptLines.Length, freshLines.Length)).FirstOrDefault(i => keptLines[i] != freshLines[i]);
                    failures.Add($"{what}: kept '{keptLines.ElementAtOrDefault(first)}' fresh '{freshLines.ElementAtOrDefault(first)}'");
                }
            }

            Check($"{name}: after each of {steps.Length} edits and changes, the kept-line layout is the fresh one exactly",
                  failures.Count == 0, failures.FirstOrDefault() ?? "");
        }
    }
}

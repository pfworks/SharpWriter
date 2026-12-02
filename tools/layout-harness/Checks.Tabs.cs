using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 40: tab stops and first-line indents, by where the caret is put
    /// beside each character, against the margin the ruler is drawn from.
    /// </summary>
    static void Tabs()
    {
        Console.WriteLine("Tab stops and first-line indents");
        var plain = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 12 };

        // The caret's x at an offset of the first paragraph, in points from the margin.
        (DocumentEditor Editor, Func<int, double> At) Lay(ParagraphFormat format, string text, EditorViewMode mode = EditorViewMode.Draft, double width = 900)
        {
            var document = new TextDocument(new[] { new Paragraph(text, plain, format) });
            var (editor, probe) = Laid(document, mode, width, 400);
            double At(int offset)
            {
                editor.SetSelection(offset, offset);
                var frame = editor.RulerFrame()!.Value;
                return (probe.CaretRect().X - frame.Left) / frame.Scale;
            }
            return (editor, At);
        }
        bool Near(double a, double b, double within = 0.75) => Math.Abs(a - b) <= within;
        var stops = (params TabStop[] s) => new TabStops(s);

        {
            var (_, at) = Lay(ParagraphFormat.Default, "a\tb");
            Check("a tab with no stops of the paragraph's own goes to the next half inch", Near(at(2), 36), $"{at(2):F1}pt");
        }
        {
            var (_, at) = Lay(ParagraphFormat.Default with { Tabs = stops(new TabStop(144)) }, "a\tb");
            Check("to a left stop: the text starts there, and the default stops before it are gone", Near(at(2), 144), $"{at(2):F1}pt");
        }
        {
            var (_, at) = Lay(ParagraphFormat.Default with { Tabs = stops(new TabStop(288, TabAlignment.Right)) }, "a\tright");
            Check("to a right stop: the text ends there", Near(at(7), 288), $"{at(7):F1}pt");
        }
        {
            var (_, at) = Lay(ParagraphFormat.Default with { Tabs = stops(new TabStop(216, TabAlignment.Center)) }, "a\tmiddle");
            Check("to a centred stop: the text is centred on it", Near((at(2) + at(8)) / 2, 216), $"{at(2):F1}..{at(8):F1}pt");
        }
        {
            var (_, at) = Lay(ParagraphFormat.Default with { Tabs = stops(new TabStop(216, TabAlignment.Decimal)) }, "a\t1234.56\tx");
            Check("to a decimal stop: the point is on it", Near(at(6), 216), $"point at {at(6):F1}pt");
        }
        {
            var (_, at) = Lay(ParagraphFormat.Default with { Tabs = stops(new TabStop(50)) }, "a\tb\tc");
            Check("past the last stop, the default stops again", Near(at(2), 50) && Near(at(4), 72), $"{at(2):F1}, {at(4):F1}pt");
        }
        {
            var (_, at) = Lay(ParagraphFormat.Default with { Tabs = stops(new TabStop(100, TabAlignment.Right)) }, "a very long run of words\tz");
            Check("text already past a right stop pushes on, never back", at(25) >= at(24) && Near(at(25), 108, 40), $"z at {at(25):F1}pt");
        }

        // ---- indents ----
        {
            var text = string.Join(" ", Enumerable.Repeat("words", 60));
            var (editor, at) = Lay(ParagraphFormat.Default with { IndentLeft = 36, FirstLineIndent = 18 }, text);
            var second = editor.Document.GetText().IndexOf(' ', 200) + 1;   // some way into the second line
            var probeLine = new Probe(editor).VisualLineBounds(second).Start;
            Check("a first-line indent starts the first line further in", Near(at(0), 54), $"{at(0):F1}pt");
            Check("and the rest at the left indent", Near(at(probeLine), 36), $"{at(probeLine):F1}pt");
        }
        {
            var (_, at) = Lay(ParagraphFormat.Default with { IndentLeft = 36, FirstLineIndent = -36 }, "1.\tA hanging indent");
            Check("a hanging indent: the first line out at the margin, its tab to the indent, as in Word", Near(at(0), 0) && Near(at(3), 36), $"{at(0):F1}, {at(3):F1}pt");
        }
        {
            var (_, at) = Lay(ParagraphFormat.Default with { IndentLeft = 18, FirstLineIndent = -54 }, "x");
            Check("a hanging indent never goes past the margin", Near(at(0), 0), $"{at(0):F1}pt");
        }
        {
            var (_, at) = Lay(ParagraphFormat.Default with { List = ListKind.Bullet, FirstLineIndent = 30 }, "item");
            var (_, plainAt) = Lay(ParagraphFormat.Default with { List = ListKind.Bullet }, "item");
            Check("a list item keeps its text where its marker leaves it", Near(at(0), plainAt(0)), $"{at(0):F1} vs {plainAt(0):F1}pt");
        }

        // ---- a tab on a wrapped line is measured from that line's start ----
        {
            var text = string.Join(" ", Enumerable.Repeat("word", 40)) + "\tX";
            var (editor, at) = Lay(ParagraphFormat.Default, text, width: 500);
            var x = at(text.Length - 1);
            var line = new Probe(editor).VisualLineBounds(text.Length - 1).Start;
            var lineStart = at(line);
            Check("a tab on a wrapped line goes to a stop, measured from the margin",
                  line > 0 && Near(x % 36, 0, 0.8) || Near(x % 36, 36, 0.8), $"X at {x:F1}pt, its line from {lineStart:F1}pt");
        }

        // ---- on the page, in a table cell, in print, and on the text screen ----
        {
            var (_, at) = Lay(ParagraphFormat.Default with { Tabs = stops(new TabStop(144, TabAlignment.Right, TabLeader.Dots)) }, "Chapter\t12", EditorViewMode.Page);
            Check("in page view, the same", Near(at(10), 144), $"{at(10):F1}pt");
        }
        {
            var printer = Harness.NewEditor(new TextDocument(new[] { new Paragraph("Chapter\t12", plain,
                ParagraphFormat.Default with { Tabs = stops(new TabStop(288, TabAlignment.Right, TabLeader.Dots)) }) }), EditorViewMode.Page);
            printer.PrepareForPrint(96);
            var size = printer.PrintPageSizeOf(0);
            using var sheet = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
            using (var ctx = sheet.CreateDrawingContext()) printer.RenderPageForPrint(ctx, 0);
            var pixels = Harness.Pixels(sheet, (int)size.Width, (int)size.Height);
            // The dots: dark ink in the stretch between the word and the number, low on the line.
            var margin = 96;   // an inch
            var dots = 0;
            for (var y = margin; y < margin + 30; y++)
            for (var x = margin + 100; x < margin + 330; x++)
            {
                var i = (y * (int)size.Width + x) * 4;
                if (pixels[i + 3] > 40 && pixels[i] < 120 && pixels[i + 1] < 120 && pixels[i + 2] < 120) dots++;
            }
            Check("a dot leader is drawn, in print", dots > 30, $"{dots} dark pixels between");
            sheet.Save(Path.Combine(AppContext.BaseDirectory, "shots", "tab-leader-print.png"));
        }
        {
            var document = new TextDocument(new[] { new Paragraph("ab\tc", plain, ParagraphFormat.Default with { Tabs = stops(new TabStop(40)) }) });
            var (editor, probe) = Laid(document, EditorViewMode.Text, 900, 600);
            editor.SetSelection(3, 3);
            var x3 = probe.CaretRect().X;
            editor.SetSelection(0, 0);
            var x0 = probe.CaretRect().X;
            var cell = (x3 - x0) / 4;   // 40pt is four cells at ten to the inch, rounded
            editor.SetSelection(1, 1);
            var one = probe.CaretRect().X - x0;
            Check("on the text screen a tab ends on a cell", Near((x3 - x0) / one, Math.Round((x3 - x0) / one), 0.01), $"{(x3 - x0) / one:F2} cells");
        }

        // ---- undo ----
        {
            var document = TextDocument.FromText("a\tb");
            var (editor, probe) = Laid(document, EditorViewMode.Draft, 900, 400);
            editor.ApplyParagraphFormat(f => f with { Tabs = new TabStops(new[] { new TabStop(200) }) });
            Check("setting stops is one undo step", editor.Document.Paragraphs[0].Format.Tabs?.Count == 1);
            editor.PerformUndo();
            Check("and undo takes them away", editor.Document.Paragraphs[0].Format.Tabs == null);
        }
    }
}

using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    static void Equations()
    {
        Console.WriteLine("Equations");
        var quadratic = new EquationContent { Latex = @"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}" };
        var format = CharacterFormat.Default;

        TextDocument Sentence(EquationContent equation) => new(new[]
        {
            new Paragraph(new[] { new Run("Solve "), Run.ForEquation(equation, format), new Run(" now.") }),
            new Paragraph("A plain line."),
        });

        // ---- in the line, as one character ----
        {
            var (editor, probe) = Laid(Sentence(quadratic), EditorViewMode.Draft, 900, 600);
            var (plainEditor, plainProbe) = Laid(TextDocument.FromText("Solve  now.\nA plain line."), EditorViewMode.Draft, 900, 600);
            var lines = probe.Lines();
            var plainLines = plainProbe.Lines();
            var scale = PageSetup.PointsToDips;
            var box = EquationRenderer.Measure(quadratic, format.FontSize * scale);

            Check("an equation sits in its line, as wide as it typesets",
                  lines.Count == 2 && box.Error == null &&
                  Math.Abs(lines[0].Width - plainLines[0].Width - box.Width) < 1,
                  $"line {lines[0].Width:F1}, plain {plainLines[0].Width:F1}, equation {box.Width:F1}");
            Check("and a fraction makes its line taller than a plain one",
                  lines[0].Height > plainLines[0].Height + 4 && Math.Abs(lines[1].Height - plainLines[1].Height) < 0.5,
                  $"{lines[0].Height:F1} vs {plainLines[0].Height:F1}");

            editor.SetSelection(6, 6);
            var before = probe.CaretRect().X;
            editor.SetSelection(7, 7);
            var after = probe.CaretRect().X;
            Check("the caret steps over it in one move, its whole width", Math.Abs(after - before - box.Width) < 1,
                  $"{after - before:F1} vs {box.Width:F1}");

            Check("it is the editor's current equation with the caret just after it", editor.CurrentEquation == quadratic);
            editor.SetSelection(2, 2);
            Check("and not elsewhere", editor.CurrentEquation == null);
        }

        // ---- what is drawn: dark pixels where the maths is, on screen and in print ----
        {
            var (editor, probe) = Laid(Sentence(quadratic), EditorViewMode.Page, 900, 500);
            editor.SetSelection(6, 6);
            var left = probe.CaretRect();
            editor.SetSelection(7, 7);
            var right = probe.CaretRect();
            var area = new Rect(left.X, left.Y, right.X - left.X, left.Height);

            using var screen = new RenderTargetBitmap(new PixelSize(900, 500), new Vector(96, 96));
            screen.Render(editor);
            screen.Save(Path.Combine(AppContext.BaseDirectory, "shots", "equation-inline.png"));
            var inked = DarkPixels(screen, area);
            Check("the typeset equation is drawn where it sits", inked > 150, $"{inked} dark pixels in {area}");

            var printer = Harness.NewEditor(Sentence(quadratic), EditorViewMode.Page);
            var pages = printer.PrepareForPrint(96);
            var size = printer.PrintPageSizeOf(0);
            using var sheet = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
            using (var ctx = sheet.CreateDrawingContext())
                printer.RenderPageForPrint(ctx, 0);
            var printed = DarkPixels(sheet, new Rect(0, 0, size.Width, size.Height / 4));
            Check("and in print", pages == 1 && printed > 300, $"{printed} dark pixels at the top of the sheet");
        }

        // ---- display: its own centred paragraph, splitting the one it lands in; one undo ----
        {
            var document = TextDocument.FromText("Before the maths after.");
            var (editor, _) = Laid(document, EditorViewMode.Draft, 900, 600);
            editor.SetSelection(11, 11);   // after "Before the "
            var display = new EquationContent { Latex = @"\sum_{n=1}^{\infty} \frac{1}{n^2} = \frac{\pi^2}{6}", Display = true };
            editor.InsertEquation(display);
            var ps = editor.Document.Paragraphs;
            Check("a display equation takes a centred paragraph of its own, between the text either side",
                  ps.Count == 3 && ps[0].Text == "Before the " && ps[1].Runs.Single().Equation == display &&
                  ps[1].Format.Alignment == ParagraphAlignment.Center && ps[2].Text == "maths after." &&
                  ps[0].Format.Alignment == ParagraphAlignment.Left,
                  string.Join(" | ", ps.Select(p => $"{p.Format.Alignment}:{p.Text.Replace(Run.ObjectReplacement, '@')}")));
            Check("with the caret just after it", editor.CaretIndex == editor.Document.StartOfParagraph(1) + 1);
            editor.PerformUndo();
            Check("one undo puts the paragraph back as it was",
                  editor.Document.Paragraphs.Count == 1 && editor.Document.GetText() == "Before the maths after.");

            // At the end of a paragraph, no empty paragraph is made after it.
            var (end, _) = Laid(TextDocument.FromText("Text"), EditorViewMode.Draft, 900, 600);
            end.SetSelection(4, 4);
            end.InsertEquation(display);
            Check("at a paragraph's end it makes no empty paragraph after itself",
                  end.Document.Paragraphs.Count == 2 && end.Document.Paragraphs[1].Runs.Single().IsEquation);
        }

        // ---- editing in place, as one undo step ----
        {
            var (editor, _) = Laid(Sentence(quadratic), EditorViewMode.Draft, 900, 600);
            editor.SetSelection(6, 7);
            var edited = quadratic with { Latex = @"E = mc^2" };
            Check("an equation is replaced in place", editor.ReplaceCurrentEquation(edited) &&
                  editor.Document.EquationAt(6) == edited && editor.Document.GetText().Length == "Solve ".Length + 1 + " now.".Length + 1 + "A plain line.".Length);
            editor.PerformUndo();
            Check("and one undo brings the old one back", editor.Document.EquationAt(6) == quadratic);
        }

        // ---- LaTeX that will not typeset still has its place, as its source ----
        {
            var broken = new EquationContent { Latex = @"\frac{1}{" };
            var (_, probe) = Laid(Sentence(broken), EditorViewMode.Draft, 900, 600);
            var (_, plainProbe) = Laid(TextDocument.FromText("Solve  now."), EditorViewMode.Draft, 900, 600);
            Check("LaTeX that will not typeset is shown as its source, taking room in the line",
                  EquationRenderer.Measure(broken, 14).Error != null && probe.Lines()[0].Width > plainProbe.Lines()[0].Width + 20);
        }

        // ---- the text screen: the source between dollars, in whole cells ----
        {
            var (_, probe) = Laid(Sentence(new EquationContent { Latex = "x^2" }), EditorViewMode.Text, 1300, 900);
            var (_, plainProbe) = Laid(TextDocument.FromText("Solve  now."), EditorViewMode.Text, 1300, 900);
            var (labelled, _) = Laid(TextDocument.FromText("Solve $x^2$ now."), EditorViewMode.Text, 1300, 900);
            var labelledWidth = new Probe(labelled).Lines()[0].Width;
            Check("on the text screen an equation shows as its LaTeX between dollars, one cell a character",
                  Math.Abs(probe.Lines()[0].Width - labelledWidth) < 0.5 && probe.Lines()[0].Width > plainProbe.Lines()[0].Width,
                  $"{probe.Lines()[0].Width:F1} vs {labelledWidth:F1}");
        }

        // ---- pictures to look at ----
        {
            var samples = new[]
            {
                @"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}",
                @"\int_0^\infty e^{-x^2}\,dx = \frac{\sqrt{\pi}}{2}",
                @"\begin{pmatrix} a & b \\ c & d \end{pmatrix}^{-1} = \frac{1}{ad-bc}\begin{pmatrix} d & -b \\ -c & a \end{pmatrix}",
                @"f(x) = \begin{cases} x^2 & x \geq 0 \\ -x & x < 0 \end{cases}",
            };
            var paragraphs = new List<Paragraph>
            {
                new(new[] { new Run("Inline, as in "), Run.ForEquation(new EquationContent { Latex = @"e^{i\pi} + 1 = 0" }),
                            new Run(", sits on the baseline with the words around it, and "),
                            Run.ForEquation(new EquationContent { Latex = @"\sum_{k=1}^{n} k = \frac{n(n+1)}{2}" }),
                            new Run(" stays compact.") }),
            };
            foreach (var latex in samples)
                paragraphs.Add(new Paragraph(new[] { Run.ForEquation(new EquationContent { Latex = latex, Display = true }) },
                                             ParagraphFormat.Default with { Alignment = ParagraphAlignment.Center }));
            paragraphs.Add(new Paragraph(new[] { new Run("Bigger and red: "),
                Run.ForEquation(new EquationContent { Latex = @"\nabla \cdot \vec{E} = \frac{\rho}{\varepsilon_0}" },
                                CharacterFormat.Default with { FontSize = 24, Foreground = "#C00000" }) }));

            var (shown, _) = Laid(new TextDocument(paragraphs), EditorViewMode.Page, 900, 760);
            using var bitmap = new RenderTargetBitmap(new PixelSize(900, 760), new Vector(96, 96));
            bitmap.Render(shown);
            bitmap.Save(Path.Combine(AppContext.BaseDirectory, "shots", "equations.png"));
        }
    }

    /// <summary>Pixels in an area dark enough to be ink.</summary>
    static int DarkPixels(RenderTargetBitmap bitmap, Rect area)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        stream.Position = 0;
        using var decoded = SkiaSharp.SKBitmap.Decode(stream);
        var count = 0;
        for (var y = Math.Max(0, (int)area.Y); y < Math.Min(decoded.Height, (int)area.Bottom); y++)
        for (var x = Math.Max(0, (int)area.X); x < Math.Min(decoded.Width, (int)area.Right); x++)
        {
            var c = decoded.GetPixel(x, y);
            if (c.Alpha > 128 && c.Red + c.Green + c.Blue < 200) count++;
        }
        return count;
    }
}

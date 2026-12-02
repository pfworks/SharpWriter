using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 41: line spacing by Word's rules, by the lines' heights; and a
    /// box's sides and styles, by the ink where each side would be.
    /// </summary>
    static void Spacing()
    {
        Console.WriteLine("Line spacing rules and borders");
        var plain = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 12 };
        var text = string.Join(" ", Enumerable.Repeat("spacing", 60));

        List<double> Heights(ParagraphFormat format)
        {
            var (_, probe) = Laid(new TextDocument(new[] { new Paragraph(text, plain, format) }), EditorViewMode.Draft, 700, 600);
            return probe.Lines().Select(l => l.Height).ToList();
        }
        var scale = PageSetup.PointsToDips;
        var single = Heights(ParagraphFormat.Default);
        var natural = single[0];

        var exactly = Heights(ParagraphFormat.Default with { LineRule = LineSpacingRule.Exactly, LinePoints = 24 });
        Check("exactly: every line that height", exactly.Count > 2 && exactly.All(h => Math.Abs(h - 24 * scale) < 0.5), $"{exactly[0]:F1} for {24 * scale:F1}");
        var tight = Heights(ParagraphFormat.Default with { LineRule = LineSpacingRule.Exactly, LinePoints = 9 });
        Check("exactly, less than the text's own: that height still, as in Word", Math.Abs(tight[0] - 9 * scale) < 0.5, $"{tight[0]:F1}");
        var atLeastMore = Heights(ParagraphFormat.Default with { LineRule = LineSpacingRule.AtLeast, LinePoints = 30 });
        Check("at least, more than the text's own: that height", Math.Abs(atLeastMore[0] - 30 * scale) < 0.5, $"{atLeastMore[0]:F1}");
        var atLeastLess = Heights(ParagraphFormat.Default with { LineRule = LineSpacingRule.AtLeast, LinePoints = 6 });
        Check("at least, less than the text's own: the text's own", Math.Abs(atLeastLess[0] - natural) < 0.5, $"{atLeastLess[0]:F1} vs {natural:F1}");
        var doubled = Heights(ParagraphFormat.Default with { LineSpacing = 2 });
        Check("a multiple is still a multiple", Math.Abs(doubled[0] - natural * 2) < 0.5, $"{doubled[0]:F1} vs {natural * 2:F1}");

        // ---- borders: each side, by the ink in a strip where it would be ----
        (int Top, int Left, int Bottom, int Right, int All) Sides(ParagraphBox box)
        {
            var document = new TextDocument(new[]
            {
                new Paragraph("before", plain),
                new Paragraph("A boxed paragraph with some words in it.", plain, ParagraphFormat.Default with { Box = box, IndentLeft = 36, IndentRight = 36 }),
                new Paragraph("after", plain),
            });
            var (editor, _) = Laid(document, EditorViewMode.Draft, 700, 300);
            var band = editor.BoxesForTesting()[0].Bounds;
            var pixels = Harness.Render(editor, 700, 300);
            int Count(Rect r)
            {
                var n = 0;
                for (var y = Math.Max(0, (int)r.Y); y < Math.Min(300, (int)Math.Ceiling(r.Bottom)); y++)
                for (var x = Math.Max(0, (int)r.X); x < Math.Min(700, (int)Math.Ceiling(r.Right)); x++)
                {
                    var i = (y * 700 + x) * 4;
                    if (pixels[i + 3] > 40 && pixels[i + 2] < 140 && pixels[i + 1] < 140 && pixels[i] < 140) n++;
                }
                return n;
            }
            // Strips along each side, short of the corners, so a side is counted alone.
            var w = 4.0;
            return (Count(new Rect(band.X + 8, band.Y - 1, band.Width - 16, w)),
                    Count(new Rect(band.X - 1, band.Y + 8, w, band.Height - 16)),
                    Count(new Rect(band.X + 8, band.Bottom - w + 1, band.Width - 16, w)),
                    Count(new Rect(band.Right - w + 1, band.Y + 8, w, band.Height - 16)),
                    Count(band.Inflate(2)));
        }

        var top = Sides(new ParagraphBox { Edges = BoxEdges.Top, BorderWidth = 1 });
        Check("a box with its top alone ruled: ink on the top only", top.Top > 50 && top.Left == 0 && top.Bottom == 0 && top.Right == 0, $"{top}");
        var right = Sides(new ParagraphBox { Edges = BoxEdges.Right | BoxEdges.Bottom, BorderWidth = 1 });
        Check("the right and the bottom: those two", right.Right > 10 && right.Bottom > 50 && right.Top == 0 && right.Left == 0, $"{right}");
        var one = Sides(new ParagraphBox { Edges = BoxEdges.All, BorderWidth = 1 });
        var dbl = Sides(new ParagraphBox { Edges = BoxEdges.All, BorderWidth = 1, Style = BorderStyle.Double });
        Check("double: two rules, about twice the ink", dbl.All > one.All * 1.6, $"{dbl.All} vs {one.All}");
        var dotted = Sides(new ParagraphBox { Edges = BoxEdges.All, BorderWidth = 1, Style = BorderStyle.Dotted });
        var dashed = Sides(new ParagraphBox { Edges = BoxEdges.All, BorderWidth = 1, Style = BorderStyle.Dashed });
        Check("dotted and dashed: broken rules, less ink than a single one", dotted.All < one.All * 0.8 && dashed.All < one.All * 0.95 && dotted.All > 0,
              $"dotted {dotted.All}, dashed {dashed.All}, single {one.All}");

        {
            var box = new ParagraphBox { Edges = BoxEdges.Top | BoxEdges.Bottom, BorderWidth = 1.5, Style = BorderStyle.Double, Border = "#C00000", Fill = "#F2F2F2" };
            var document = new TextDocument(new[]
            {
                new Paragraph("Line spacing exactly 18 points, in a box ruled double above and below.", plain,
                    ParagraphFormat.Default with { Box = box, LineRule = LineSpacingRule.Exactly, LinePoints = 18 }),
                new Paragraph("The next paragraph shares the box, at least 20 points a line.", plain,
                    ParagraphFormat.Default with { Box = box, LineRule = LineSpacingRule.AtLeast, LinePoints = 20 }),
            });
            var (editor, _) = Laid(document, EditorViewMode.Draft, 600, 160);
            using var bmp = new RenderTargetBitmap(new PixelSize(600, 160), new Vector(96, 96));
            bmp.Render(editor);
            bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "spacing-borders.png"));
        }
    }
}

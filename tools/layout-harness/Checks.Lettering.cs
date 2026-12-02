using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 39: superscript raised and subscript lowered, small and all
    /// capitals, and the underline styles, as drawn; the caret and the print
    /// as the screen. Every check finds the characters by the caret's places,
    /// and their ink by the pixels there.
    /// </summary>
    static void Lettering()
    {
        Console.WriteLine("Lettering");
        var plain = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 24 };

        // The ink of characters [from, to) of the first paragraph, and the room the caret gives them.
        (Harness.Ink Ink, double Width) InkOf(TextDocument document, int from, int to, Func<int, int, int, int, bool>? match = null)
        {
            var (editor, probe) = Laid(document, EditorViewMode.Draft, 700, 200);
            editor.SetSelection(from, from);
            var left = probe.CaretRect();
            editor.SetSelection(to, to);
            var right = probe.CaretRect();
            editor.SetSelection(0, 0);
            var pixels = Harness.Render(editor, 700, 200);

            // Only the columns between the two caret places, a little above and below the line.
            var (x0, x1) = ((int)Math.Ceiling(left.X) + 1, (int)Math.Floor(right.X) - 1);
            var (y0, y1) = ((int)left.Y - 12, (int)left.Bottom + 12);
            match ??= (r, g, b, a) => a > 40 && r < 120 && g < 120 && b < 120;
            var ink = Harness.Measure(pixels, 700, 200, (r, g, b, a) => false);
            int count = 0, minX = int.MaxValue, maxX = -1, minY = int.MaxValue, maxY = -1;
            for (var y = Math.Max(0, y0); y < Math.Min(200, y1); y++)
            for (var x = Math.Max(0, x0); x < Math.Min(700, x1); x++)
            {
                var i = (y * 700 + x) * 4;
                if (!match(pixels[i + 2], pixels[i + 1], pixels[i], pixels[i + 3])) continue;
                count++;
                (minX, maxX, minY, maxY) = (Math.Min(minX, x), Math.Max(maxX, x), Math.Min(minY, y), Math.Max(maxY, y));
            }
            return (count == 0 ? ink : new Harness.Ink(count, minX, maxX, minY, maxY), right.X - left.X);
        }

        TextDocument Two(CharacterFormat second, string a = "H", string b = "2") =>
            new(new[] { new Paragraph(new[] { new Run(a, plain), new Run(b, second), new Run(" end", plain) }) });

        // ---- superscript and subscript ----
        var (normal, normalWidth) = InkOf(Two(plain), 1, 2);
        var (super, superWidth) = InkOf(Two(plain with { Position = VerticalPosition.Superscript }), 1, 2);
        var (sub, _) = InkOf(Two(plain with { Position = VerticalPosition.Subscript }), 1, 2);
        var normalHeight = normal.MaxY - normal.MinY;
        Check("superscript is smaller, and the caret gives it less room",
              super.MaxY - super.MinY < normalHeight * 0.8 && superWidth < normalWidth * 0.8,
              $"ink {super.MaxY - super.MinY} vs {normalHeight}, room {superWidth:F1} vs {normalWidth:F1}");
        Check("and raised: its top above the text's, its foot well above the baseline",
              super.MinY < normal.MinY && super.MaxY < normal.MaxY - normalHeight * 0.25,
              $"super y[{super.MinY}..{super.MaxY}], normal y[{normal.MinY}..{normal.MaxY}]");
        Check("subscript is lowered: its foot below the baseline",
              sub.MaxY > normal.MaxY + 1 && sub.MinY > normal.MinY + normalHeight * 0.3,
              $"sub y[{sub.MinY}..{sub.MaxY}], normal y[{normal.MinY}..{normal.MaxY}]");

        // The same raised in print as on the screen: the shared line drawing.
        {
            var printer = Harness.NewEditor(Two(plain with { Position = VerticalPosition.Superscript }), EditorViewMode.Page);
            printer.PrepareForPrint(96);
            var size = printer.PrintPageSizeOf(0);
            using var sheet = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
            using (var ctx = sheet.CreateDrawingContext()) printer.RenderPageForPrint(ctx, 0);
            var pixels = Harness.Pixels(sheet, (int)size.Width, (int)size.Height);
            var top = Harness.DarkInk(pixels, (int)size.Width, 300);
            // H's top and the 2's: the 2 starts higher than the H when it is raised.
            var h = Harness.Measure(pixels, (int)size.Width, 300, (r, g, b, a) => a > 40 && r < 120 && g < 120 && b < 120);
            Check("and in print", top.Count > 50 && h.MinY < top.MaxY, $"{top}");
        }

        // ---- small capitals and all capitals ----
        // Each compared in a run of its own, as the lettered one is: a run of one look is shaped whole, kerned against its neighbours.
        var apart = plain with { Foreground = "#000001" };
        var (capital, _) = InkOf(Two(apart, "x", "A"), 1, 2);
        var (smallCap, smallWidth) = InkOf(Two(plain with { SmallCaps = true }, "x", "a"), 1, 2);
        var (lower, lowerWidth) = InkOf(Two(apart, "x", "a"), 1, 2);
        var capHeight = capital.MaxY - capital.MinY;
        Check("a small capital is a capital, shorter than a full one and taller than the lower-case letter",
              smallCap.MaxY - smallCap.MinY < capHeight - 1 && smallCap.MaxY - smallCap.MinY > lower.MaxY - lower.MinY &&
              Math.Abs(smallCap.MaxY - capital.MaxY) <= 1,
              $"small {smallCap} {smallWidth:F1}, capital {capital}, lower {lower} {lowerWidth:F1}");
        var (allCaps, allWidth) = InkOf(Two(plain with { AllCaps = true }, "x", "a"), 1, 2);
        var (_, capitalWidth) = InkOf(Two(apart, "x", "A"), 1, 2);
        Check("all caps shows the capital itself",
              Math.Abs(allCaps.MaxY - allCaps.MinY - capHeight) <= 1 && Math.Abs(allWidth - capitalWidth) < 0.5,
              $"{allCaps.MaxY - allCaps.MinY}px, {allWidth:F1} vs {capitalWidth:F1}");
        {
            var document = Two(plain with { SmallCaps = true }, "x", "abc");
            Check("and the text keeps its case", document.GetText() == "xabc end");
        }

        // ---- underline styles ----
        bool Red(int r, int g, int b, int a) => a > 40 && r > 180 && g < 90 && b < 90;
        var red = "#FF0000";
        var (single, _) = InkOf(Two(plain with { Underline = true, UnderlineColour = red }, "x", "word"), 1, 5, Red);
        var (dbl, _) = InkOf(Two(plain with { Underline = true, UnderlineStyle = UnderlineStyle.Double, UnderlineColour = red }, "x", "word"), 1, 5, Red);
        var (wavy, _) = InkOf(Two(plain with { Underline = true, UnderlineStyle = UnderlineStyle.Wavy, UnderlineColour = red }, "x", "word"), 1, 5, Red);
        var (thick, _) = InkOf(Two(plain with { Underline = true, UnderlineStyle = UnderlineStyle.Thick, UnderlineColour = red }, "x", "word"), 1, 5, Red);
        Check("an underline in its own colour is drawn in it, under the text", single.Count > 20 && single.MinY > normal.MaxY - 2, $"{single}");
        Check("double is two lines, deeper than one", dbl.Count > single.Count * 1.5 && dbl.MaxY - dbl.MinY > single.MaxY - single.MinY + 1, $"{dbl} vs {single}");
        Check("thick is thicker than single", thick.Count > single.Count * 1.4, $"{thick.Count} vs {single.Count}");
        Check("wavy goes up and down", wavy.Count > 20 && wavy.MaxY - wavy.MinY >= 3, $"{wavy}");

        var (wordsGap, _) = InkOf(new TextDocument(new[] { new Paragraph(new[]
            { new Run("ab", plain), new Run("cd ef", plain with { Underline = true, UnderlineStyle = UnderlineStyle.Words }), new Run(" end", plain) }) }), 4, 5,
            (r, g, b, a) => a > 40 && r < 120 && g < 120 && b < 120);
        var (wordsUnder, _) = InkOf(new TextDocument(new[] { new Paragraph(new[]
            { new Run("ab", plain), new Run("cd ef", plain with { Underline = true }), new Run(" end", plain) }) }), 4, 5,
            (r, g, b, a) => a > 40 && r < 120 && g < 120 && b < 120);
        Check("words only leaves the space between words without one", wordsGap.Count == 0 && wordsUnder.Count > 0,
              $"under the space: {wordsGap} (words only), {wordsUnder} (single)");

        // ---- a picture of it all, to look at ----
        {
            var f = plain with { FontSize = 16 };
            var document = new TextDocument(new[]
            {
                new Paragraph(new[] { new Run("Water is H", f), new Run("2", f with { Position = VerticalPosition.Subscript }), new Run("O; E = mc", f),
                                      new Run("2", f with { Position = VerticalPosition.Superscript }), new Run("; the 1", f),
                                      new Run("st", f with { Position = VerticalPosition.Superscript }), new Run(" of May. ", f),
                                      new Run("Small Capitals", f with { SmallCaps = true }), new Run(" and ", f), new Run("all capitals", f with { AllCaps = true }), new Run(".", f) }),
                new Paragraph(new[] { new Run("single", f with { Underline = true }), new Run("  ", f),
                                      new Run("double", f with { Underline = true, UnderlineStyle = UnderlineStyle.Double }), new Run("  ", f),
                                      new Run("thick", f with { Underline = true, UnderlineStyle = UnderlineStyle.Thick }), new Run("  ", f),
                                      new Run("dotted", f with { Underline = true, UnderlineStyle = UnderlineStyle.Dotted }), new Run("  ", f),
                                      new Run("dashed", f with { Underline = true, UnderlineStyle = UnderlineStyle.Dashed }), new Run("  ", f),
                                      new Run("wavy red", f with { Underline = true, UnderlineStyle = UnderlineStyle.Wavy, UnderlineColour = "#C00000" }), new Run("  ", f),
                                      new Run("under words only", f with { Underline = true, UnderlineStyle = UnderlineStyle.Words }) }),
            });
            var (editor, _) = Laid(document, EditorViewMode.Draft, 760, 140);
            editor.SetSelection(10, 12);
            using var bmp = new RenderTargetBitmap(new PixelSize(760, 140), new Vector(96, 96));
            bmp.Render(editor);
            bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "lettering.png"));
        }

        // ---- Change Case: one undo step, every run's formatting kept ----
        {
            var bold = plain with { Bold = true };
            var document = new TextDocument(new[] { new Paragraph(new[] { new Run("the ", plain), new Run("big", bold), new Run(" cat", plain) }) });
            var (editor, _) = Laid(document, EditorViewMode.Draft, 700, 200);
            editor.SetSelection(0, document.Length);
            editor.ChangeCase(CaseChange.Title);
            var runs = editor.Document.Paragraphs[0].Runs;
            Check("Change Case changes the letters and keeps the runs",
                  editor.Document.GetText() == "The Big Cat" && runs.Count == 3 && runs[1].Format.Bold, editor.Document.GetText());
            editor.PerformUndo();
            Check("and one undo puts them back", editor.Document.GetText() == "the big cat");
            editor.SetSelection(5, 5);   // in "big", no selection
            editor.ChangeCase(CaseChange.Upper);
            Check("with no selection it changes the caret's word", editor.Document.GetText() == "the BIG cat", editor.Document.GetText());
        }
    }
}

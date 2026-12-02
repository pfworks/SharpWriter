using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 43: formatting marks, by the ink they add; hidden text, by the
    /// room it takes with the marks off and on; neither in print.
    /// </summary>
    static void Marks()
    {
        Console.WriteLine("Formatting marks and hidden text");
        var plain = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 14 };
        TextDocument Sample() => new(new[]
        {
            new Paragraph(new[] { new Run("Seen ", plain), new Run("hidden words ", plain with { Hidden = true }), new Run("and\tafter.", plain) }),
            new Paragraph("", plain),
            new Paragraph("Last" + TextDocument.LineBreak + "line", plain),
        });

        var (editor, probe) = Laid(Sample(), EditorViewMode.Draft, 700, 200);
        double X(int offset) { editor.SetSelection(offset, offset); return probe.CaretRect().X; }
        Check("hidden text takes no room with the marks off", Math.Abs(X(5) - X(18)) < 0.5, $"{X(5):F1} and {X(18):F1}");
        editor.SetSelection(0, 0);
        var off = Harness.Render(editor, 700, 200);

        editor.ShowMarks = true;
        Check("with them on it takes its room", X(18) - X(5) > 40, $"{X(18) - X(5):F1} DIPs");
        editor.SetSelection(0, 0);
        var on = Harness.Render(editor, 700, 200);
        var inkOff = Harness.DarkInk(off, 700, 200).Count;
        int Faint(byte[] px) => Harness.Measure(px, 700, 200, (r, g, b, a) => a > 40 && r < 200 && g < 200 && b < 200).Count;
        Check("and the marks add ink: the hidden words, the dots, the arrow, the pilcrows",
              Faint(on) > Faint(off) + 150, $"{Faint(off)} to {Faint(on)}");

        // The empty paragraph's ¶: ink at the start of its line, where there is none without the marks.
        var line = probe.Lines()[1];
        var area = new Rect(line.X, line.Y, 20, line.Height);
        int InkIn(byte[] px)
        {
            var n = 0;
            for (var y = (int)area.Y; y < (int)area.Bottom; y++)
            for (var x = (int)area.X; x < (int)area.Right; x++)
            {
                var i = (y * 700 + x) * 4;
                if (px[i + 3] > 40 && px[i] < 200 && px[i + 1] < 200 && px[i + 2] < 200) n++;
            }
            return n;
        }
        Check("an empty paragraph shows its ¶", InkIn(on) > 4 && InkIn(off) == 0, $"{InkIn(off)} then {InkIn(on)}");
        using (var bmp = new RenderTargetBitmap(new PixelSize(700, 200), new Vector(96, 96)))
        {
            bmp.Render(editor);
            bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "formatting-marks.png"));
        }

        editor.ShowMarks = false;
        Check("off again, the hidden text goes", Math.Abs(X(5) - X(18)) < 0.5);

        // Print: an editor of its own, with no marks, and the hidden text taking no room.
        var printer = Harness.NewEditor(Sample(), EditorViewMode.Page);
        printer.PrepareForPrint(96);
        var printProbe = new Probe(printer);
        printer.SetSelection(5, 5);
        var a = printProbe.CaretRect().X;
        printer.SetSelection(18, 18);
        var b = printProbe.CaretRect().X;
        Check("in print the hidden text takes no room", Math.Abs(a - b) < 0.5, $"{a:F1}, {b:F1}");

        // The text screen shows the marks too, a cell each.
        {
            var (screen, _) = Laid(Sample(), EditorViewMode.Text, 900, 600);
            var before = Harness.DarkInk(Harness.Render(screen, 900, 600), 900, 600).Count;
            screen.ShowMarks = true;
            var after = Harness.Measure(Harness.Render(screen, 900, 600), 900, 600, (r, g, bl, al) => al > 40 && (r > 60 || g > 60 || bl > 60)).Count;
            Check("the text screen draws them too", after > 0, $"{before} dark, {after} lit");
        }
    }
}

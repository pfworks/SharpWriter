using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>Phase 48: a drop cap three lines tall, the lines beside it in; in the margin; and none after Enter.</summary>
    static void DropCapChecks()
    {
        Console.WriteLine("Drop caps (48)");
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 });
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        const string text = "Once upon a time there was a garden at the edge of the town, where the beans grew taller than the shed " +
                            "and the marrows were as fat as pigs; and every summer the gardener, who was old and slow, sat in the shade " +
                            "of the apple tree and watched it all grow without him, as gardens do.";
        Paragraph P(DropCap? drop) => new(new[] { new Run(text, body) }, ParagraphFormat.Default with { DropCap = drop });

        var (plain, plainProbe) = Laid(new TextDocument(new[] { P(null) }) { Styles = sheet }, EditorViewMode.Page, 900, 700);
        var (dropped, probe) = Laid(new TextDocument(new[] { P(new DropCap()) }) { Styles = sheet }, EditorViewMode.Page, 900, 700);
        var caps = dropped.DropCapsLaid();
        Check("a drop cap: the first letter, drawn large", caps.Count == 1 && caps[0].Letter == "O" && caps[0].Bounds.Height > 40, caps.Count > 0 ? $"{caps[0].Bounds.Height:F1} DIPs tall" : "none");

        // Its first three lines start further in; the fourth at the margin again.
        double LineX(DocumentEditor editor, Probe p, int line) => editor.LinesLaid().Where(l => l.Paragraph == 0).ElementAt(line).X;
        var margin = LineX(plain, plainProbe, 0);
        var xs = Enumerable.Range(0, 4).Select(l => LineX(dropped, probe, l)).ToList();
        Check("its three lines start beside it, the fourth back at the margin",
              xs.Take(3).All(x => x > margin + caps[0].Bounds.Width - 1) && Math.Abs(xs[3] - margin) < 1, string.Join(", ", xs.Select(x => $"{x - margin:F1}")));
        Check("the letter sits left of them, on the margin", Math.Abs(caps[0].Bounds.X - margin) < 2, $"{caps[0].Bounds.X - margin:F1}");
        dropped.SetSelection(0, 0);
        var before = probe.CaretRect().X;
        dropped.SetSelection(1, 1);
        Check("the letter takes no room in the line: the caret before and after it in one place", Math.Abs(probe.CaretRect().X - before) < 0.5,
              $"{probe.CaretRect().X - before:F1} DIPs");

        using (var bmp = new RenderTargetBitmap(new PixelSize(900, 700), new Vector(96, 96)))
        {
            dropped.SetSelection(0, 0);
            bmp.Render(dropped);
            bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "drop-cap.png"));
        }

        // In the margin: the lines do not move; the letter stands left of them.
        var (inMargin, marginProbe) = Laid(new TextDocument(new[] { P(new DropCap(DropCapKind.InMargin)) }) { Styles = sheet }, EditorViewMode.Page, 900, 700);
        var marginCap = inMargin.DropCapsLaid()[0];
        Check("in the margin: the lines stay put, the letter left of them",
              Math.Abs(LineX(inMargin, marginProbe, 0) - margin) < 1 && marginCap.Bounds.Right <= margin + 1, $"{marginCap.Bounds.Right - margin:F1}");

        // Two lines, not three: smaller, and only two lines in.
        var (two, twoProbe) = Laid(new TextDocument(new[] { P(new DropCap(Lines: 2)) }) { Styles = sheet }, EditorViewMode.Page, 900, 700);
        Check("two lines dropped: a smaller letter, two lines in", two.DropCapsLaid()[0].Bounds.Height < caps[0].Bounds.Height &&
              LineX(two, twoProbe, 1) > margin + 5 && Math.Abs(LineX(two, twoProbe, 2) - margin) < 1);

        // Enter at the end: the new paragraph has none; undo takes the cap off.
        dropped.SetSelection(dropped.Document.Length, dropped.Document.Length);
        dropped.InsertParagraphBreak();
        Check("Enter at its end: the next paragraph has no drop cap", dropped.Document.Paragraphs[1].Format.DropCap == null && dropped.DropCapsLaid().Count == 1);
        dropped.PerformUndo();
        dropped.SetSelection(0, 0);
        dropped.SetDropCap(null);
        Check("taken off: no letter, the lines at the margin", dropped.DropCapsLaid().Count == 0 && Math.Abs(LineX(dropped, probe, 1) - margin) < 1);
        dropped.PerformUndo();
        Check("one undo puts it back", dropped.DropCapsLaid().Count == 1);

        // In print, the same.
        var printer = Harness.NewEditor(new TextDocument(new[] { P(new DropCap()) }) { Styles = sheet }, EditorViewMode.Page);
        printer.PrepareForPrint(96);
        Check("in print: the letter drawn", printer.DropCapsLaid().Count == 1);
    }
}

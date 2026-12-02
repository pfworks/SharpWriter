using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    static void LineBreaks()
    {
        Console.WriteLine("Line breaks within a paragraph");
        var br = TextDocument.LineBreak.ToString();

        foreach (var mode in new[] { EditorViewMode.Draft, EditorViewMode.Page, EditorViewMode.Text })
        {
            var name = mode.ToString().ToLowerInvariant();
            var document = TextDocument.FromText("First half" + br + "second half.\nNext paragraph.");
            var (editor, probe) = Laid(document, mode, 900, 600);
            var lines = probe.Lines().Where(l => l.Para == 0).ToList();

            Check($"{name}: a line break ends the line but not the paragraph",
                  document.Paragraphs.Count == 2 && lines.Count == 2 && lines[1].Y > lines[0].Y &&
                  Math.Abs(lines[1].X - lines[0].X) < 0.5 && lines[1].AbsStart == 11,
                  string.Join(" | ", lines.Select(l => $"[{l.AbsStart},{l.AbsEnd})")));

            // The caret never sits after the break: End and a click past the
            // line's end both stop before it.
            var end = probe.VisualLineBounds(3).End;
            var far = probe.OffsetFromPoint(new Point(lines[0].X + 800, lines[0].Y + lines[0].Height / 2));
            Check($"{name}: End, and a click past the end of the line, stop before the break",
                  end == 10 && far == 10, $"End {end}, click {far}");
            editor.SetSelection(11, 11);
            Check($"{name}: just after the break, the caret is at the start of the next line",
                  Math.Abs(probe.CaretRect().Y - lines[1].Y) < 0.5 && Math.Abs(probe.CaretRect().X - lines[1].X) < 2);
            editor.SetSelection(10, 10);
            Check($"{name}: just before it, at the end of the first",
                  Math.Abs(probe.CaretRect().Y - lines[0].Y) < 0.5);
        }

        // A list item keeps one marker, and its second line lines up with its text.
        {
            var item = new Paragraph("Item first line" + br + "item second line")
                .WithFormat(ParagraphFormat.Default with { List = ListKind.Bullet });
            var (_, probe) = Laid(new TextDocument(new[] { item }), EditorViewMode.Draft, 900, 600);
            var lines = probe.Lines();
            Check("a list item broken by a line break is still one item, its second line under its text",
                  lines.Count == 2 && Math.Abs(lines[0].X - lines[1].X) < 0.5);
        }

        // Justified: the line before a break is not stretched; a wrapped line is.
        {
            var text = string.Join(" ", Enumerable.Repeat("justify these words", 12)) + br + "short" + br + "tail words here";
            var justified = new Paragraph(text).WithFormat(ParagraphFormat.Default with { Alignment = ParagraphAlignment.Justify });
            var (_, probe) = Laid(new TextDocument(new[] { justified }), EditorViewMode.Draft, 700, 600);
            var lines = probe.Lines();
            var beforeBreak = lines.First(l => l.AbsEnd > 0 && justified.CharAt(l.AbsEnd - 1) == TextDocument.LineBreak);
            var wrapped = lines.First(l => l.Justified);
            Check("justified text is not stretched on a line ending in a line break, as at a paragraph's end",
                  !beforeBreak.Justified && wrapped.Justified && lines.Count(l => l.Justified) >= 1,
                  $"{lines.Count} lines, {lines.Count(l => l.Justified)} justified");
        }

        // Word count: a line break separates words.
        Check("the word count sees two words either side of a line break",
              DocumentStats.Compute("one" + br + "two").Words == 2);

        // A picture of it.
        var (shown, _) = Laid(TextDocument.FromText("Dear Sir," + br + "Madam," + br + br + "Thank you.\nNext paragraph."), EditorViewMode.Page, 900, 500);
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(900, 500), new Vector(96, 96));
        bitmap.Render(shown);
        bitmap.Save(Path.Combine(AppContext.BaseDirectory, "shots", "line-breaks.png"));
    }
}

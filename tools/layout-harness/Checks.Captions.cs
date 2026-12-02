using System.Reflection;
using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 44: a caption's number drawn and counting itself, renumbering as
    /// captions come and go; a table of figures listing them with their pages.
    /// </summary>
    static void CaptionChecks()
    {
        Console.WriteLine("Captions and tables of figures");
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 12 });
        var style = sheet.Get(Captions.CaptionStyle);
        var body = sheet.Get(StyleSheet.NormalStyle);
        TextDocument Sample() => new(new[]
        {
            new Paragraph(new[] { Run.ForToc(new TocContent { Title = "Figures", Caption = "Figure", Levels = 1 }, body.Character) }),
            new Paragraph("Some text before the first figure.", body.Character),
            Captions.Make("Figure", PageNumberFormat.Decimal, "The garden in May", style),
            new Paragraph(new[] { new Run("", body.Character) }, ParagraphFormat.Default with { BreakBefore = BreakKind.Page }),
            Captions.Make("Figure", PageNumberFormat.Decimal, "The shed", style),
            Captions.Make("Table", PageNumberFormat.UpperRoman, "Yields", style),
            Captions.Make("Figure", PageNumberFormat.Decimal, "The pond", style),
        }) { Styles = sheet };

        var (editor, probe) = Laid(Sample(), EditorViewMode.Page, 900, 1300);
        var numbers = (IReadOnlyDictionary<Paragraph, IReadOnlyDictionary<int, string>>)typeof(DocumentEditor)
            .GetField("_sequenceNumbers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor)!;
        string NumberOf(int paragraph) => numbers.TryGetValue(editor.Document.Paragraphs[paragraph], out var own) ? own.Values.First() : "none";
        Check("each label counts itself: Figure 1, 2, 3 and Table I", NumberOf(2) == "1" && NumberOf(4) == "2" && NumberOf(6) == "3" && NumberOf(5) == "I",
              $"{NumberOf(2)} {NumberOf(4)} {NumberOf(5)} {NumberOf(6)}");

        // The number is drawn as wide as its figures: the caret steps over it in one move.
        var start = editor.Document.StartOfParagraph(2) + "Figure ".Length;
        editor.SetSelection(start, start);
        var before = probe.CaretRect().X;
        editor.SetSelection(start + 1, start + 1);
        var after = probe.CaretRect().X;
        Check("the number takes its room, one character to the caret", after - before > 4, $"{after - before:F1} DIPs");

        var links = editor.ContentsLinks();
        Check("the table of figures lists the three figures, not the table, each to its caption",
              links.Select(l => l.Heading).SequenceEqual(new[] { 2, 4, 6 }), string.Join(",", links.Select(l => l.Heading)));
        var pages = editor.HeadingPageNumbers;
        Check("with their pages: the first on page 1, the rest on page 2", pages.GetValueOrDefault(2) == "1" && pages.GetValueOrDefault(4) == "2" && pages.GetValueOrDefault(6) == "2",
              string.Join(",", new[] { 2, 4, 6 }.Select(i => pages.GetValueOrDefault(i) ?? "-")));

        // Delete the first caption: the others renumber, and the list shrinks.
        var first = editor.Document.StartOfParagraph(2);
        editor.SetSelection(first, editor.Document.StartOfParagraph(3));
        editor.ReplaceSelection(DocumentFragment.Empty);
        numbers = (IReadOnlyDictionary<Paragraph, IReadOnlyDictionary<int, string>>)typeof(DocumentEditor)
            .GetField("_sequenceNumbers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor)!;
        var shed = editor.Document.Paragraphs.ToList().FindIndex(p => p.Text.Contains("shed"));
        var pond = editor.Document.Paragraphs.ToList().FindIndex(p => p.Text.Contains("pond"));
        Check("deleting one renumbers the rest", NumberOf(shed) == "1" && NumberOf(pond) == "2", $"shed {NumberOf(shed)}, pond {NumberOf(pond)}");
        Check("and the list follows", editor.ContentsLinks().Count == 2);
        editor.PerformUndo();
        numbers = (IReadOnlyDictionary<Paragraph, IReadOnlyDictionary<int, string>>)typeof(DocumentEditor)
            .GetField("_sequenceNumbers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor)!;
        Check("undo puts it back as 1, the others 2 and 3", NumberOf(2) == "1" && NumberOf(4) == "2" && NumberOf(6) == "3");

        using (var bmp = new RenderTargetBitmap(new PixelSize(900, 700), new Vector(96, 96)))
        {
            bmp.Render(editor);
            bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "captions.png"));
        }

        // In print, the same.
        var printer = Harness.NewEditor(Sample(), EditorViewMode.Page);
        var count = printer.PrepareForPrint(96);
        Check("in print: two pages, the list of three", count == 2 && printer.ContentsLinks().Count == 3, $"{count} pages");
    }
}

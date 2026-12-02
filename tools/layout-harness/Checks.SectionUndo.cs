using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    static void SectionUndo()
    {
        Console.WriteLine("Undo for page setup and section properties");

        string Numbers(Probe probe) =>
            string.Join(" ", probe.FurnitureTexts(footer: true).Select(t => t.Split('|')[1].Split(' ')[0]));
        string Sizes(Probe probe) =>
            string.Join(" ", probe.Pages().Select(p => $"{p.Paper.Width:0}x{p.Paper.Height:0}"));

        var (editor, probe) = Laid(Numbered(null), EditorViewMode.Page);
        var numbers = Numbers(probe);
        var sizes = Sizes(probe);

        // A restart, as the Header and Footer dialog sets it, then undone and redone.
        editor.SetSectionFormat(1, editor.Sections[1].Format with { PageNumberStart = 100 });
        Laid(editor);
        var restarted = Numbers(probe);
        editor.PerformUndo();
        Laid(editor);
        Check("undo takes back a section's page-number restart", restarted != numbers && Numbers(probe) == numbers,
              $"{restarted} -> {Numbers(probe)}");
        editor.PerformRedo();
        Laid(editor);
        Check("and redo puts it back", Numbers(probe) == restarted, Numbers(probe));
        editor.PerformUndo();

        // A header change on one section.
        editor.SetSectionFormat(2, editor.Sections[2].Format with { Header = new PageFurniture { Center = "Third" }, HeaderLinked = false });
        Laid(editor);
        var headed = probe.FurnitureTexts(footer: false);
        editor.PerformUndo();
        Laid(editor);
        Check("undo takes back a header change",
              headed.Any(h => h.Contains("Third")) && probe.FurnitureTexts(footer: false).All(h => !h.Contains("Third")));

        // Page setup for the whole document: every sheet changes, and comes back.
        editor.ApplyPageSetup(PageSetup.Default with { Orientation = PageOrientation.Landscape }, wholeDocument: true);
        Laid(editor);
        var landscape = Sizes(probe);
        editor.PerformUndo();
        Laid(editor);
        Check("undo takes back page setup for the whole document, every page at once",
              landscape != sizes && probe.Pages().All(p => p.Paper.Width < p.Paper.Height) && Sizes(probe) == sizes,
              $"{landscape} -> {Sizes(probe)}");

        // Interleaved with typing, each undone in turn.
        var length = editor.Document.Length;
        editor.SetSelection(0, 0);
        editor.InsertText("Typed. ");
        editor.SetSectionFormat(0, editor.Sections[0].Format with { Setup = PageSetup.Default with { Orientation = PageOrientation.Landscape } });
        editor.PerformUndo();
        Laid(editor);
        Check("undo after typing then a page change takes back the page first, leaving the typing",
              editor.Document.Length == length + 7 && probe.Pages().All(p => p.Paper.Width < p.Paper.Height));
        editor.PerformUndo();
        Check("and then the typing", editor.Document.Length == length);
    }
}

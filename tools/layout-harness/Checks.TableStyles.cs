using System.Reflection;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 61.2: a table in Word's Grid Table 4 - Accent 1: each cell drawn
    /// in the style's fill and rules, the header's text shown bold and white
    /// without its runs changing, direct formatting standing, the look options
    /// followed, one undo, and an unstyled table as before.
    /// </summary>
    static void TableStyleChecks()
    {
        Console.WriteLine("Table styles");
        var body = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };
        var lines = new[] { "Name\tCrop\tYield", "Ada\tBeans\t12", "Bob\tKale\t7", "Cy\tLeeks\t9" }.Select(t => new Paragraph(t, body)).ToList();
        var table = TableConversion.ToTable(lines, TableSeparator.Tabs, '-', 3, TableFit.Fixed, 1, true, true);
        var doc = new TextDocument(table) { Styles = StyleSheet.CreateDefault(body) };
        var (editor, _) = Laid(doc, EditorViewMode.Page);
        editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1));
        Check("an unstyled table: no style look, as before", editor.CellLooksForTesting().All(l => l == null));

        editor.UpdateTableFormat(f => f with { StyleName = "Grid Table 4 - Accent 1" });
        var looks = editor.CellLooksForTesting();
        Check("styled: every cell has its look", looks.Count == 12 && looks.All(l => l != null), looks.Count.ToString());
        Check("the header row filled in the accent, banded rows after it", looks[0]?.Fill == "#156082" && looks[3]?.Fill == "#C1E4F5" && looks[6]?.Fill == null && looks[9]?.Fill == "#C1E4F5",
              string.Join(",", looks.Where((_, k) => k % 3 == 1).Select(l => l?.Fill ?? "-")));

        // The header's text is shown bold and white: the paragraph laid out, not the document's.
        var laid = (IReadOnlyList<Paragraph>)typeof(DocumentEditor).GetField("_laid", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor)!;
        var name = laid[1].Runs[0].Format;
        Check("the header's text shown bold and white", name.Bold && name.Foreground == "#FFFFFF", $"{name.Bold} {name.Foreground}");
        Check("but its runs unchanged", !editor.Document.Paragraphs[1].Runs[0].Format.Bold);
        Check("a body cell's first column bold too, its others plain", laid[4].Runs[0].Format.Bold && !laid[5].Runs[0].Format.Bold);

        // Direct formatting stands: a red word in the header stays red.
        var crop = editor.Document.StartOfParagraph(2);
        editor.SetSelection(crop, crop + 4);
        editor.ApplyCharacterFormat(f => f with { Foreground = "#FF0000" });
        laid = (IReadOnlyList<Paragraph>)typeof(DocumentEditor).GetField("_laid", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor)!;
        editor.CellLooksForTesting();
        laid = (IReadOnlyList<Paragraph>)typeof(DocumentEditor).GetField("_laid", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor)!;
        Check("direct formatting stands over the style", laid[2].Runs[0].Format.Foreground == "#FF0000" && laid[2].Runs[0].Format.Bold, laid[2].Runs[0].Format.Foreground);

        // The look: no header row, no bands.
        editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1));
        editor.UpdateTableFormat(f => f with { Look = new TableLook { HeaderRow = false, BandedRows = false } });
        looks = editor.CellLooksForTesting();
        Check("Header Row off and Banded Rows off: no fills", looks.All(l => l?.Fill == null));
        editor.PerformUndo();
        Check("one undo, the look back", editor.CellLooksForTesting()[0]?.Fill == "#156082");
        editor.UpdateTableFormat(f => f with { StyleName = null });
        Check("cleared: the table's own borders again", editor.CellLooksForTesting().All(l => l == null));
    }
}

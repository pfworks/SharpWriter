using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Room above and below a cell's text (35): Word's tables have none unless
/// they say, #Writer's own keep their padding all round. Both must survive
/// #Writer's DOCX and RTF, now that the files say so. (How tall the rows are
/// laid out is the layout harness's to check.)
/// </summary>
static class CellPadding
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static TextDocument Table(TableFormat? template = null)
    {
        var d = TextDocument.FromText("Before the table.");
        d.Insert(d.Length, TableOperations.BuildTable(41, 2, 2, CharacterFormat.Default, template));
        return d;
    }

    static (double Sides, double Vertical) Padding(TextDocument d) =>
        (d.Tables().Single().Format.CellPadding, d.Tables().Single().Format.VerticalPadding);

    static (double, double) ThroughDocx(TextDocument d, string directory, string name)
    {
        var path = Path.Combine(directory, name + ".docx");
        ExportHelper.ExportToDocx(d, path, name);
        return Padding(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(path)));
    }

    static (double, double) ThroughRtf(TextDocument d, string directory, string name)
    {
        var path = Path.Combine(directory, name + ".rtf");
        ExportHelper.ExportToRtf(d, path, name);
        return Padding(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(path)));
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Room above and below a cell's text (35)");

        // #Writer's own table: padding all round, kept through its own files.
        var own = Table();
        var ownPadding = Padding(own);
        Check("a new table is padded all round", ownPadding.Sides > 0 && ownPadding.Vertical == ownPadding.Sides, $"{ownPadding}");
        Check("docx: read back padded all round", ThroughDocx(own, directory, "cell-padding") == ownPadding, $"{ThroughDocx(own, directory, "cell-padding")}");
        Check("rtf: read back padded all round", ThroughRtf(own, directory, "cell-padding") == ownPadding, $"{ThroughRtf(own, directory, "cell-padding")}");

        // A table as Word has it: 5.4 pt at the sides, none above or below.
        var word = Table(new TableFormat { CellPadding = 5.4, CellPaddingVertical = 0 });
        Check("a Word-like table: 5.4 pt at the sides, none above or below", Padding(word) == (5.4, 0.0), $"{Padding(word)}");
        Check("docx: read back with none above or below", ThroughDocx(word, directory, "word-padding") == (5.4, 0.0), $"{ThroughDocx(word, directory, "word-padding")}");
        Check("rtf: read back with none above or below", ThroughRtf(word, directory, "word-padding") == (5.4, 0.0), $"{ThroughRtf(word, directory, "word-padding")}");

        // An empty paragraph's mark: its lettering sets the paragraph's height, in Word and here.
        var marked = Table(new TableFormat { CellPadding = 5.4, CellPaddingVertical = 0 });
        marked.Insert(marked.Length, new DocumentFragment(new[]
        {
            new Paragraph(""),
            new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default with { MarkFormat = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 20 } }),
            new Paragraph("After the empty paragraph."),
        }));
        var markPath = Path.Combine(directory, "word-padding.docx");
        ExportHelper.ExportToDocx(marked, markPath, "word-padding");
        var markBack = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(markPath)).Paragraphs
            .FirstOrDefault(p => p.Length == 0 && p.Format.MarkFormat?.FontSize == 20 && !p.Format.InTable);
        Check("docx: an empty paragraph keeps its mark's lettering", markBack?.Format.MarkFormat?.FontFamily == "Arial",
              markBack == null ? "not found" : $"{markBack.Format.MarkFormat}");

        return _failures;
    }
}

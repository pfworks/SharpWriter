using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Lists inside table cells (35): a bulleted list in one cell, a numbered one
/// in the next (starting again at 1), through DOCX, RTF, LaTeX and Markdown,
/// and back where the format can say so.
/// </summary>
static class CellLists
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>Each list item in a cell as kind:text, in order.</summary>
    static string Items(TextDocument d) => string.Join("; ", d.Paragraphs.Where(p => p.Format.InTable && p.Format.IsList)
        .Select(p => $"{(p.Format.List == ListKind.Bullet ? "•" : "1.")} {p.Text.Trim()}"));

    public static TextDocument Sample()
    {
        var cells = TableOperations.BuildTable(31, 1, 2, CharacterFormat.Default).Paragraphs.Where(p => p.Format.InTable).ToList();
        var left = cells[0].Format;
        var right = cells[1].Format;
        var paragraphs = new List<Paragraph> { new("Before the table.") };
        foreach (var item in new[] { "Spade", "Rake" }) paragraphs.Add(new Paragraph(item, CharacterFormat.Default, left with { List = ListKind.Bullet }));
        foreach (var item in new[] { "Dig", "Sow", "Water" }) paragraphs.Add(new Paragraph(item, CharacterFormat.Default, right with { List = ListKind.Number }));
        paragraphs.Add(new Paragraph("After the table."));
        return new TextDocument(paragraphs);
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Lists in table cells (35)");
        var document = Sample();
        var expected = Items(document);
        Check("the sample: two bullets in one cell, three numbers in the next", expected == "• Spade; • Rake; 1. Dig; 1. Sow; 1. Water", expected);
        var markers = document.ListMarkers();
        Check("numbering is the cell's own: 1, 2, 3", string.Join(" ", markers.Where(m => m.Length > 0)) == "• • 1. 2. 3.", string.Join(" ", markers));

        // Laid out: each item's marker drawn, inside its cell.
        var editor = new DocumentEditor { Document = document };
        editor.PrepareForPrint(PageSetup.PointsPerInch);
        Check("laid out on one page", editor.PageCount == 1);

        var docx = Path.Combine(directory, "cell-lists.docx");
        ExportHelper.ExportToDocx(document, docx, "cell-lists");
        Check("docx: read back with the lists", Items(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx))) == expected, Items(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx))));

        var rtf = Path.Combine(directory, "cell-lists.rtf");
        ExportHelper.ExportToRtf(document, rtf, "cell-lists");
        Check("rtf: read back with the lists", Items(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf))) == expected, Items(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf))));

        var markdown = MarkdownWriter.Write(document, "cell-lists-images").Text;
        Check("markdown: each item with its marker in the cell", markdown.Contains("• Spade<br>• Rake") && markdown.Contains("1. Dig<br>2. Sow<br>3. Water"), markdown.Replace("\n", " / "));

        var tex = Path.Combine(directory, "cell-lists.tex");
        LatexWriter.Export(document, tex, "cell-lists");
        var texText = File.ReadAllText(tex);
        Check("latex: each item with its marker boxed before it", texText.Contains(@"\makebox[1.4em][l]{\textbullet}Spade") && texText.Contains(@"\makebox[1.4em][l]{3.}Water"), "");
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            Check("latex: compiles", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        return _failures;
    }
}

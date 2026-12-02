using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Tab stops and first-line indents (40): kept both ways through #Writer's
/// DOCX and RTF, the DOCX valid; the same file goes to Word at the phase's end.
/// </summary>
static class Tabs
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static string Stops(TextDocument d) => string.Join(" | ", d.Paragraphs.Where(p => p.Text.Length > 0)
        .Select(p => $"{p.Format.IndentLeft:0.#}/{p.Format.FirstLineIndent:0.#}: {p.Format.Tabs?.ToString() ?? "none"}"));

    public static TextDocument Sample()
    {
        var f = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };
        TabStops S(params TabStop[] s) => new(s);
        return new TextDocument(new[]
        {
            new Paragraph("Name\tQty\tPrice", f, ParagraphFormat.Default with
                { Tabs = S(new TabStop(180, TabAlignment.Center), new TabStop(324, TabAlignment.Decimal)) }),
            new Paragraph("Apples\t12\t3.50", f, ParagraphFormat.Default with
                { Tabs = S(new TabStop(180, TabAlignment.Center), new TabStop(324, TabAlignment.Decimal)) }),
            new Paragraph("Chapter One\t7", f, ParagraphFormat.Default with { Tabs = S(new TabStop(432, TabAlignment.Right, TabLeader.Dots)) }),
            new Paragraph("Signed\tDated", f, ParagraphFormat.Default with
                { Tabs = S(new TabStop(216, TabAlignment.Left, TabLeader.Line), new TabStop(360, TabAlignment.Right, TabLeader.Dashes)) }),
            new Paragraph("1.\tA hanging indent, its first line out at the margin and its tab to the indent.", f,
                ParagraphFormat.Default with { IndentLeft = 36, FirstLineIndent = -36 }),
            new Paragraph("A first line indented a quarter inch, the rest of the paragraph at the margin as usual.", f,
                ParagraphFormat.Default with { FirstLineIndent = 18 }),
        });
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Tab stops and first-line indents (40)");
        var document = Sample();
        var expected = Stops(document);

        var docx = Path.Combine(directory, "tabs.docx");
        ExportHelper.ExportToDocx(document, docx, "tabs");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
        }
        var fromDocx = Stops(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back as written", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

        var rtf = Path.Combine(directory, "tabs.rtf");
        ExportHelper.ExportToRtf(document, rtf, "tabs");
        var fromRtf = Stops(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back as written", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        // Where #Writer puts the text after each tab, against where Word put it
        // opening this file (2026-11-08: Arial 11, from the left margin).
        var editor = new DocumentEditor { Document = Sample(), ViewMode = EditorViewMode.Page };
        editor.PrepareForPrint(PageSetup.PointsPerInch);
        var caret = typeof(DocumentEditor).GetMethod("CaretRect", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        double At(int paragraph, int inner)
        {
            var offset = editor.Document.StartOfParagraph(paragraph) + inner;
            editor.SetSelection(offset, offset);
            var frame = editor.RulerFrame()!.Value;
            return (((Avalonia.Rect)caret.Invoke(editor, null)!).X - frame.Left) / frame.Scale;
        }
        var word = new (string What, int Paragraph, int Inner, double Word)[]
        {
            ("Qty centred", 0, 5, 171.8), ("Price, no point, ending on its decimal stop", 0, 9, 299.3),
            ("12 centred", 1, 7, 174.0), ("3.50's point on the decimal stop", 1, 11, 324.0),
            ("7 ending on the right stop", 2, 12, 426.0), ("Dated after a line leader", 3, 7, 216.0),
            ("the hanging indent's text", 4, 3, 36.0),
        };
        foreach (var (what, paragraph, inner, wordAt) in word)
        {
            var ours = At(paragraph, inner);
            Check($"layout as Word's: {what}", Math.Abs(ours - wordAt) <= 1.0, $"{ours:F1}pt, Word {wordAt:F1}pt");
        }

        var pdf = Path.Combine(directory, "tabs.pdf");
        PdfExporter.Export(document, pdf, "tabs");
        Check("pdf: written", File.Exists(pdf) && new FileInfo(pdf).Length > 1000);
        return _failures;
    }
}

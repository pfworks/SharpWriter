using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Captions (44): SEQ fields and a table of figures (TOC \c), through #Writer's
/// DOCX and RTF and back, numbering themselves; the DOCX valid. The same files
/// go to Word, which updates the fields to its own numbers to compare.
/// </summary>
static class CaptionsExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static TextDocument Sample()
    {
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 });
        var style = sheet.Get(Captions.CaptionStyle);
        var body = sheet.Get(StyleSheet.NormalStyle);
        return new TextDocument(new[]
        {
            new Paragraph(new[] { Run.ForToc(new TocContent { Title = "Figures", Caption = "Figure", Levels = 1 }, body.Character) }),
            new Paragraph("A first picture would stand here.", body.Character),
            Captions.Make("Figure", PageNumberFormat.Decimal, "The garden in May", style),
            Captions.Make("Table", PageNumberFormat.UpperRoman, "Yields by bed", style),
            new Paragraph("And a second.", body.Character),
            Captions.Make("Figure", PageNumberFormat.Decimal, "The shed", style),
            Captions.Make("Figure", PageNumberFormat.Decimal, "The pond", style),
        }) { Styles = sheet };
    }

    static string Looks(TextDocument d) =>
        string.Join(" | ", Captions.Of(d.Paragraphs, "Figure").Concat(Captions.Of(d.Paragraphs, "Table")).Select(c => c.Text)) +
        " || " + string.Join(",", d.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsToc).Select(r => $"{r.Toc!.Title}:{r.Toc.Caption ?? "headings"}"));

    public static int Go(string directory)
    {
        Console.WriteLine("Captions and tables of figures (44)");
        var document = Sample();
        var expected = Looks(document);

        var docx = Path.Combine(directory, "captions.docx");
        ExportHelper.ExportToDocx(document, docx, "captions");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
            var codes = package.MainDocumentPart!.Document.Body!.Descendants<DocumentFormat.OpenXml.Wordprocessing.SimpleField>()
                .Select(f => f.Instruction?.Value?.Trim() ?? "").ToList();
            Check("docx: Word's SEQ fields, four of them", codes.Count(c => c.StartsWith("SEQ ")) == 4, string.Join("; ", codes));
        }
        var fromDocx = Looks(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back, the numbers counting themselves and the list of figures", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

        var rtf = Path.Combine(directory, "captions.rtf");
        ExportHelper.ExportToRtf(document, rtf, "captions");
        var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        var pdf = Path.Combine(directory, "captions.pdf");
        PdfExporter.Export(document, pdf, "captions");
        Check("pdf: written", File.Exists(pdf) && new FileInfo(pdf).Length > 1000);
        return _failures;
    }
}

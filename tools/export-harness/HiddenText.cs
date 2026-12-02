using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>Hidden text (43): kept, hidden, through #Writer's DOCX and RTF and back; the DOCX valid. The same file goes to Word.</summary>
static class HiddenText
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static string Hiddens(TextDocument d) => string.Join(" | ", d.Paragraphs.SelectMany(p => p.Runs).Where(r => r.Text.Trim().Length > 0)
        .Select(r => (r.Format.Hidden ? "[hidden] " : "") + r.Text.Trim()));

    public static int Go(string directory)
    {
        Console.WriteLine("Hidden text (43)");
        var f = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };
        var document = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("The answer is ", f), new Run("forty-two, ", f with { Hidden = true }), new Run("on the next page.", f) }),
            new Paragraph(new[] { new Run("A note for the editor alone.", f with { Hidden = true, Italic = true }) }),
        });
        var expected = Hiddens(document);

        var docx = Path.Combine(directory, "hidden.docx");
        ExportHelper.ExportToDocx(document, docx, "hidden");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
        }
        var fromDocx = Hiddens(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back, hidden where it was", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

        var rtf = Path.Combine(directory, "hidden.rtf");
        ExportHelper.ExportToRtf(document, rtf, "hidden");
        var fromRtf = Hiddens(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back, hidden where it was", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        var md = MarkdownWriter.Write(document, "img").Text;
        Check("markdown: left out", !md.Contains("forty-two") && md.Contains("The answer is"), md.Trim());
        return _failures;
    }
}

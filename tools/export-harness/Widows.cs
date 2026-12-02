using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Widow/orphan control (36): on unless turned off, kept both ways through
/// #Writer's DOCX (said only where it differs from the style; the styles say
/// it either way) and RTF (said on every paragraph, RTF's default being off).
/// </summary>
static class Widows
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static string Flags(TextDocument d) =>
        string.Join(" ", d.Paragraphs.Where(p => p.Text.Length > 0).Select(p => $"{p.Text.Split(' ')[0]}:{(p.Format.WidowControl ? "on" : "off")}"));

    public static int Go(string directory)
    {
        Console.WriteLine("Widow/orphan control (36)");
        var document = new TextDocument(new[]
        {
            new Paragraph("On: as every paragraph is unless turned off."),
            new Paragraph("Off: this one breaks wherever the page ends.", null, ParagraphFormat.Default with { WidowControl = false }),
            new Paragraph("On: again."),
        });
        var expected = Flags(document);
        Check("the sample: on, off, on", expected == "On::on Off::off On::on", expected);

        var docx = Path.Combine(directory, "widows.docx");
        ExportHelper.ExportToDocx(document, docx, "widows");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
            var said = package.MainDocumentPart!.Document.Body!.Descendants<DocumentFormat.OpenXml.Wordprocessing.WidowControl>().Count();
            Check("docx: said only on the paragraph where it is off", said == 1, $"{said}");
        }
        Check("docx: read back on, off, on", Flags(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx))) == expected,
              Flags(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx))));

        var rtf = Path.Combine(directory, "widows.rtf");
        ExportHelper.ExportToRtf(document, rtf, "widows");
        var text = File.ReadAllText(rtf);
        Check("rtf: \\widctlpar on two paragraphs, \\nowidctlpar on one",
              System.Text.RegularExpressions.Regex.Matches(text, @"\\nowidctlpar").Count >= 1 && System.Text.RegularExpressions.Regex.Matches(text, @"\\widctlpar").Count >= 2);
        Check("rtf: read back on, off, on", Flags(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf))) == expected,
              Flags(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf))));

        return _failures;
    }
}

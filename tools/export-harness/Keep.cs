using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// Keep with next and keep lines together (33) through DOCX and RTF and back:
/// the heading styles' own, one turned off on a heading, one set on a body
/// paragraph — after enough lines that the heading falls at a page's foot,
/// for Word to show it keeps the heading with its text too.
/// </summary>
static class Keep
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static string Shape(TextDocument d) => string.Join(" ", d.Paragraphs.Where(p => p.Text.Length > 0 && !p.Text.StartsWith("Filler"))
        .Select(p => $"{p.Text.Split(' ')[0]}:{(p.Format.KeepWithNext ? "N" : "-")}{(p.Format.KeepTogether ? "T" : "-")}"));

    public static TextDocument Sample(int filler)
    {
        var styles = StyleSheet.CreateDefault();
        Paragraph Heading(string text) => new(new[] { new Run(text, styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1")));
        var plain = styles.Get(StyleSheet.NormalStyle);
        Paragraph Body(string text, ParagraphFormat? format = null) => new(new[] { new Run(text, plain.Character) }, format ?? StyleSheet.ApplyTo(ParagraphFormat.Default, plain));
        var paragraphs = Enumerable.Range(1, filler).Select(i => Body($"Filler line {i}.")).ToList();
        paragraphs.Add(Heading("Kept heading"));
        paragraphs.Add(Body("Text under the kept heading, which it goes with to the next page."));
        paragraphs.Add(Heading("Loose heading") is var loose ? loose.WithFormat(loose.Format with { KeepWithNext = false }) : loose);
        paragraphs.Add(Body("Together: a body paragraph whose lines are kept on one page.", StyleSheet.ApplyTo(ParagraphFormat.Default, plain) with { KeepTogether = true }));
        return new TextDocument(paragraphs) { Styles = styles };
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Keep with next and keep lines together (33)");

        // Enough filler that the kept heading would fall at the foot of the first page.
        var filler = 1;
        while (filler < 80)
        {
            var probe = Sample(filler);
            var editor = new DocumentEditor { Document = probe };
            editor.PrepareForPrint(PageSetup.PointsPerInch);
            var heading = editor.HeadingPlaces().First(h => h.Heading.Text == "Kept heading");
            if (heading.Page == 1) break;   // moved over: it was near the foot
            filler++;
        }
        var document = Sample(filler);
        var expected = Shape(document);
        Check("the sample: a kept heading, one turned off, a body paragraph kept together",
              expected == "Kept:NT Text:-- Loose:-T Together::-T", $"{expected}; {filler} filler lines");

        // DOCX: in the heading style, off on the loose heading, on the body paragraph.
        var docx = Path.Combine(directory, "keep.docx");
        ExportHelper.ExportToDocx(document, docx, "keep");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => e.Description)));
            var style = package.MainDocumentPart!.StyleDefinitionsPart!.Styles!.Elements<W.Style>().First(s => s.StyleId == "Heading1");
            Check("docx: the heading style keeps with next and keeps its lines",
                  style.StyleParagraphProperties?.KeepNext != null && style.StyleParagraphProperties.KeepLines != null);
            var paragraphs = package.MainDocumentPart.Document.Body!.Elements<W.Paragraph>().ToList();
            W.Paragraph Find(string start) => paragraphs.First(p => p.InnerText.StartsWith(start));
            Check("docx: the loose heading says keep with next is off", Find("Loose").ParagraphProperties?.KeepNext?.Val?.Value == false);
            Check("docx: the body paragraph keeps its lines", Find("Together").ParagraphProperties?.KeepLines is { } lines && lines.Val?.Value != false);
        }
        Check("docx: read back the same", Shape(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx))) == expected,
              Shape(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx))));

        // RTF: \keepn and \keep on the paragraphs and in the style sheet.
        var rtf = Path.Combine(directory, "keep.rtf");
        ExportHelper.ExportToRtf(document, rtf, "keep");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: \\keepn and \\keep", rtfText.Contains(@"\keepn") && rtfText.Contains(@"\keep"));
        Check("rtf: read back the same", Shape(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf))) == expected,
              Shape(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf))));

        // PDF: the heading on the page with its text, as the editor lays it out.
        var pdf = Path.Combine(directory, "keep.pdf");
        PdfExporter.Export(document, pdf, "keep");
        var laid = new DocumentEditor { Document = document };
        laid.PrepareForPrint(PageSetup.PointsPerInch);
        Check("pdf: two pages, the kept heading starting the second",
              laid.PageCount == 2 && laid.HeadingPlaces().First(h => h.Heading.Text == "Kept heading").Page == 1 && File.Exists(pdf));

        Check(".swdoc: read back the same", Shape(DocumentFile.Deserialize(DocumentFile.Serialize(document))) == expected);
        return _failures;
    }
}

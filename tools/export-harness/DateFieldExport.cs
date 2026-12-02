using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>Date fields (52): Word's DATE, TIME, CREATEDATE and SAVEDATE in DOCX and RTF, their results the dates shown, and back as fields. The same files go to Word.</summary>
static class DateFieldExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static TextDocument Sample()
    {
        var body = CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 };
        return new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("Today is ", body), Run.ForDateField(new DateFieldContent(DateFieldKind.Date, "dddd, MMMM d, yyyy"), body with { Bold = true }), new Run(".", body) }),
            new Paragraph(new[] { new Run("The time: ", body), Run.ForDateField(new DateFieldContent(DateFieldKind.Time, "h:mm am/pm"), body) }),
            new Paragraph(new[] { new Run("Written ", body), Run.ForDateField(new DateFieldContent(DateFieldKind.CreateDate, "d MMMM yyyy"), body),
                                  new Run(", saved ", body), Run.ForDateField(new DateFieldContent(DateFieldKind.SaveDate, "yyyy-MM-dd"), body) }),
        })
        {
            Properties = new DocumentProperties { Created = new DateTime(2024, 3, 3, 9, 30, 0), Modified = new DateTime(2025, 6, 7, 16, 45, 0) },
        };
    }

    static string Fields(TextDocument d) =>
        string.Join(" | ", d.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsDateField).Select(r => r.DateField!.FieldInstruction + (r.Format.Bold ? " (bold)" : "")));

    public static int Go(string directory)
    {
        Console.WriteLine("Date fields (52)");
        var clock = DateFields.Clock;
        DateFields.Clock = () => new DateTime(2026, 11, 15, 14, 23, 14);
        try
        {
            var document = Sample();
            var expected = Fields(document);

            var docx = Path.Combine(directory, "date-fields.docx");
            ExportHelper.ExportToDocx(document, docx, "date-fields");
            using (var package = WordprocessingDocument.Open(docx, false))
            {
                var errors = new OpenXmlValidator().Validate(package).ToList();
                Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
                var fields = package.MainDocumentPart!.Document.Body!.Descendants<W.SimpleField>().Select(f => $"{f.Instruction!.Value!.Trim()} = {f.InnerText}").ToList();
                // \* MERGEFORMAT: Word updates a date field as it opens the file, and only so keeps the result's lettering.
                Check("docx: Word's fields, MERGEFORMAT on each, with the date it shows",
                      fields.SequenceEqual(new[]
                      {
                          "DATE \\@ \"dddd, MMMM d, yyyy\" \\* MERGEFORMAT = Sunday, November 15, 2026", "TIME \\@ \"h:mm am/pm\" \\* MERGEFORMAT = 2:23 PM",
                          "CREATEDATE \\@ \"d MMMM yyyy\" \\* MERGEFORMAT = 3 March 2024", "SAVEDATE \\@ \"yyyy-MM-dd\" \\* MERGEFORMAT = 2025-06-07",
                      }), string.Join(" / ", fields));
            }
            var fromDocx = Fields(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
            Check("docx: read back as the same fields, bold kept", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

            var rtf = Path.Combine(directory, "date-fields.rtf");
            ExportHelper.ExportToRtf(document, rtf, "date-fields");
            var text = File.ReadAllText(rtf);
            Check("rtf: \\field with DATE's instruction and its date", text.Contains(@"{\field{\*\fldinst {DATE \\@ ""dddd, MMMM d, yyyy"" \\* MERGEFORMAT }}{\fldrslt {") && text.Contains("Sunday, November 15, 2026"));
            var fromRtf = Fields(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
            Check("rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

            var pdf = Path.Combine(directory, "date-fields.pdf");
            PdfExporter.Export(document, pdf, "date-fields");
            Check("pdf: written", new FileInfo(pdf).Length > 1000);
        }
        finally
        {
            DateFields.Clock = clock;
        }
        return _failures;
    }
}

using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>Line numbers (54): Word's w:lnNumType and w:suppressLineNumbers in DOCX, \linemod and \noline in RTF, and back. The same files go to Word.</summary>
static class LineNumbersExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>Short lines: two, a blank one, one suppressed, a table, and more after it; numbered from 1, every line, restarting each page.</summary>
    public static TextDocument Sample(LineNumbering numbering)
    {
        var body = CharacterFormat.Default with { FontFamily = "Calibri", FontSize = 11 };
        Paragraph P(string text, ParagraphFormat? format = null) => new(new[] { new Run(text, body) }, format ?? ParagraphFormat.Default);
        var table = TableOperations.BuildTable(1, 2, 2).Paragraphs.Where(p => p.Format.InTable).ToList();
        var cells = new[] { "cell one", "cell two", "cell three", "cell four" };
        var paragraphs = new List<Paragraph>
        {
            P("First line."), P("Second line."), P(""), P("Fourth, after a blank one."),
            P("Suppressed: not counted.", ParagraphFormat.Default with { SuppressLineNumbers = true }),
            P("After the suppressed one."), P("A table follows."),
        };
        paragraphs.AddRange(table.Select((p, i) => new Paragraph(new[] { new Run(cells[i], body) }, p.Format)));
        paragraphs.Add(P("After the table."));
        var document = new TextDocument(paragraphs);
        document.FinalSection = document.FinalSection with { LineNumbers = numbering };
        return document;
    }

    static string Looks(TextDocument d) =>
        (d.FinalSection.LineNumbers is { } n ? $"from {n.Start} by {n.CountBy} at {n.Distance} {n.Restart}" : "none") +
        "; suppressed: " + string.Join(",", d.Paragraphs.Where(p => p.Format.SuppressLineNumbers).Select(p => p.Text));

    public static int Go(string directory)
    {
        Console.WriteLine("Line numbers (54)");
        foreach (var (name, numbering) in new[]
        {
            ("line-numbers", new LineNumbering()),
            ("line-numbers-by-5", new LineNumbering { Start = 3, CountBy = 5, Distance = 36, Restart = LineNumberRestart.Continuous }),
        })
        {
            var document = Sample(numbering);
            var expected = Looks(document);
            var docx = Path.Combine(directory, name + ".docx");
            ExportHelper.ExportToDocx(document, docx, name);
            using (var package = WordprocessingDocument.Open(docx, false))
            {
                var errors = new OpenXmlValidator().Validate(package).ToList();
                Check($"{name} docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
                var body = package.MainDocumentPart!.Document.Body!;
                var type = body.Descendants<W.LineNumberType>().FirstOrDefault();
                var wanted = name.EndsWith("5") ? "<w:lnNumType w:countBy=\"5\" w:start=\"2\" w:distance=\"720\" w:restart=\"continuous\"" : "<w:lnNumType w:countBy=\"1\"";
                Check($"{name} docx: Word's w:lnNumType", type?.OuterXml.StartsWith(wanted) == true, type?.OuterXml ?? "(none)");
                Check($"{name} docx: w:suppressLineNumbers on the one paragraph", body.Descendants<W.SuppressLineNumbers>().Count() == 1);
            }
            var fromDocx = Looks(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
            Check($"{name} docx: read back the same", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

            var rtf = Path.Combine(directory, name + ".rtf");
            ExportHelper.ExportToRtf(document, rtf, name);
            var text = File.ReadAllText(rtf);
            Check($"{name} rtf: \\linemod and \\noline", text.Contains($@"\linemod{numbering.CountBy}") && text.Contains(@"\noline"));
            var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
            Check($"{name} rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

            var pdf = Path.Combine(directory, name + ".pdf");
            PdfExporter.Export(document, pdf, name);
            Check($"{name} pdf: written", new FileInfo(pdf).Length > 1000);
        }
        return _failures;
    }
}

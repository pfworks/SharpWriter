using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// Table formulas (61.3): a table of sales with Word's = fields under and
/// beside it, through DOCX (valid; Word's field and its result), RTF and back
/// (worked out again on reading), ODT, HTML, Markdown and LaTeX (the results).
/// table-formulas.docx goes to Word, whose own update of the fields is set
/// beside #Writer's results.
/// </summary>
static class TableFormulaExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>The formulas and the pictures, each with the result Word gives it, in reading order.</summary>
    public static readonly (int Row, int Column, string Formula, string Picture, string Expected)[] Formulas =
    {
        (1, 3, "SUM(LEFT)", "", "12"),
        (2, 3, "SUM(LEFT)", "", "10"),
        (3, 3, "SUM(LEFT)", "#,##0.00", "  15.00"),
        (4, 1, "SUM(ABOVE)", "", "21"),
        (4, 2, "AVERAGE(ABOVE)", "0.00", "5.33"),
        (4, 3, "B5+C5", "$#,##0.00;($#,##0.00)", "$  26.33"),
    };

    public static TextDocument Sample()
    {
        var body = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };
        string[][] cells =
        {
            new[] { "Region", "Jan", "Feb", "Total" },
            new[] { "East", "7", "5", "" },
            new[] { "West", "6", "4", "" },
            new[] { "South", "8", "7", "" },
            new[] { "Total", "", "", "" },
        };
        var table = TableConversion.ToTable(cells.Select(r => new Paragraph(string.Join("\t", r), body)).ToList(), TableSeparator.Tabs, '-', 4, TableFit.Fixed, 1, true, true);
        var paragraphs = table.Select(p =>
        {
            if (p.Format.Cell is not { } cell || Formulas.FirstOrDefault(f => f.Row == cell.Row && f.Column == cell.Column) is not { Formula: not null } f) return p;
            return new Paragraph(new[] { Run.ForDateField(new DateFieldContent(DateFieldKind.Formula, f.Picture, f.Formula), body) }, p.Format);
        }).ToList();
        return new TextDocument(TableFormulas.UpdateAll(paragraphs) ?? paragraphs) { Styles = StyleSheet.CreateDefault(body) };
    }

    static string Results(TextDocument d) => string.Join(" | ", d.Paragraphs.SelectMany(p => p.Runs).Select(r => r.DateField).OfType<DateFieldContent>()
        .Where(f => f.Kind == DateFieldKind.Formula).Select(f => $"={f.Formula}:{f.Result}"));

    public static int Go(string directory)
    {
        Console.WriteLine("Table formulas (61.3)");
        var document = Sample();
        var expected = Results(document);
        var wanted = string.Join(" | ", Formulas.Select(f => $"={f.Formula}:{f.Expected}"));
        Check("the results as Word gives them", expected == wanted, expected == wanted ? "" : $"\n      wanted {wanted}\n      got    {expected}");

        var docx = Path.Combine(directory, "table-formulas.docx");
        ExportHelper.ExportToDocx(document, docx, "table-formulas");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
            var fields = package.MainDocumentPart!.Document.Body!.Descendants<W.SimpleField>().Select(f => (f.Instruction?.Value ?? "").Trim()).ToList();
            Check("docx: Word's = fields with their pictures", fields.Count == 6 && fields[2].StartsWith("=SUM(LEFT) \\# \"#,##0.00\"") && fields[5].StartsWith("=B5+C5 \\# \"$#,##0.00;($#,##0.00)\""),
                  string.Join(" ; ", fields));
            var shown = package.MainDocumentPart.Document.Body.Descendants<W.SimpleField>().Select(f => f.InnerText).ToList();
            Check("docx: each with its result", shown.SequenceEqual(Formulas.Select(f => f.Expected)), string.Join(",", shown));
        }
        var fromDocx = Results(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back and worked out again, the same", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

        var rtf = Path.Combine(directory, "table-formulas.rtf");
        ExportHelper.ExportToRtf(document, rtf, "table-formulas");
        var fromRtf = Results(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        var odt = Path.Combine(directory, "table-formulas.odt");
        ExportHelper.ExportToOdt(document, odt, "table-formulas");
        var odtText = SharpWriter.Import.OdtImporter.Read(File.ReadAllBytes(odt)).GetText();
        Check("odt: the results as text", odtText.Contains("$  26.33") && odtText.Contains("5.33"));
        var html = HtmlWriter.Page(document);
        var at = html.IndexOf("26.33", StringComparison.Ordinal);
        Check("html: the results", at > 0 && html.Contains("5.33"), at > 0 ? html.Substring(Math.Max(0, at - 30), 40) : "none");
        var markdown = MarkdownWriter.Write(document, "pictures").Text;
        Check("markdown: the results", markdown.Contains("26.33") && markdown.Contains("5.33"), markdown.Length > 300 ? markdown[..300] : markdown);
        return _failures;
    }
}

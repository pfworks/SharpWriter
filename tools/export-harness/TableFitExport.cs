using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// AutoFit (61): a fixed table, one fitted to its contents and one to the
/// window, through DOCX (valid; Word's tblLayout, tblW and tcW for each),
/// RTF and ODT and back. The same file goes to Word, whose own fitting of
/// the contents table is set beside #Writer's.
/// </summary>
static class TableFitExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static TextDocument Sample()
    {
        var body = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };
        var lines = new[] { new Paragraph("Name\tCrop\tYield", body), new Paragraph("Ada\tRunner beans\t12", body), new Paragraph("Bob\tKale\t7", body) };
        var paragraphs = new List<Paragraph> { new("Fixed:", body) };
        var id = 0;
        foreach (var (label, fit) in new[] { ("Fixed", TableFit.Fixed), ("Contents", TableFit.Contents), ("Window", TableFit.Window) })
        {
            if (paragraphs.Count > 1) paragraphs.Add(new Paragraph(label + ":", body));
            var table = TableConversion.ToTable(lines, TableSeparator.Tabs, '-', 3, fit, ++id, false, false);
            // Contents keeps the widths last fitted (as the command does); Window its proportions.
            var widths = fit switch { TableFit.Contents => new double[] { 40, 80, 30 }, TableFit.Window => new double[] { 1, 2, 1 }, _ => Array.Empty<double>() };
            paragraphs.AddRange(table.Select(p => new Paragraph(p.Runs, p.Format with { Table = p.Format.Table! with { ColumnWidths = widths } })));
        }
        paragraphs.Add(new Paragraph("After.", body));
        return new TextDocument(paragraphs);
    }

    static string Looks(TextDocument d) => string.Join(" | ", d.Tables().Select(t => $"{t.RowCount}x{t.ColumnCount} {t.Format.Fit}"));

    public static int Go(string directory)
    {
        Console.WriteLine("Convert and AutoFit (61)");
        var document = Sample();
        var expected = Looks(document);

        var docx = Path.Combine(directory, "tables-fit.docx");
        ExportHelper.ExportToDocx(document, docx, "tables-fit");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
            var tables = package.MainDocumentPart!.Document.Body!.Elements<W.Table>().ToList();
            string Shape(W.Table t)
            {
                var pr = t.GetFirstChild<W.TableProperties>()!;
                var cell = t.Descendants<W.TableCellWidth>().First();
                return $"{pr.GetFirstChild<W.TableWidth>()?.Type?.InnerText}/{pr.GetFirstChild<W.TableWidth>()?.Width?.Value} {pr.GetFirstChild<W.TableLayout>()?.Type?.InnerText ?? "-"} {cell.Type?.InnerText}/{cell.Width?.Value}";
            }
            var shapes = tables.Select(Shape).ToList();
            Check("docx: Word's way of each: fixed layout; auto with auto cells; 100% with shares",
                  shapes.Count == 3 && shapes[0] == "auto/0 fixed dxa/3120" && shapes[1] == "auto/0 - auto/0" && shapes[2] == "pct/5000 - pct/1250",
                  string.Join(" ; ", shapes));
        }
        var fromDocx = Looks(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back, each fit", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

        var rtf = Path.Combine(directory, "tables-fit.rtf");
        ExportHelper.ExportToRtf(document, rtf, "tables-fit");
        var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        var odt = Path.Combine(directory, "tables-fit.odt");
        ExportHelper.ExportToOdt(document, odt, "tables-fit");
        var fromOdt = SharpWriter.Import.OdtImporter.Read(File.ReadAllBytes(odt)).Tables().Select(t => t.Format.Fit).ToList();
        Check("odt: the window's table 100% wide, read back", fromOdt.Count == 3 && fromOdt[2] == TableFit.Window, string.Join(",", fromOdt));

        var html = HtmlWriter.Page(document);
        Check("html: the window's table 100% wide", html.Contains("width:100%"));
        return _failures;
    }
}

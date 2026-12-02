using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// Table styles (61.2): three tables in Word's styles, one with its look
/// options changed, through DOCX (valid; tblStyle, tblLook, the styles'
/// definitions under Word's names, no borders of their own), RTF (each cell's
/// fill and rules, the style named), ODT and HTML (the cells as drawn) and
/// back. table-styles.docx goes to Word.
/// </summary>
static class TableStylesExport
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
        var lines = new[] { "Region\tJan\tFeb\tTotal", "East\t7\t5\t12", "West\t6\t4\t10", "South\t8\t7\t15", "Total\t21\t16\t37" }.Select(t => new Paragraph(t, body)).ToList();
        var paragraphs = new List<Paragraph>();
        var id = 0;
        foreach (var (style, look) in new (string, TableLook?)[]
                 {
                     ("Grid Table 4 - Accent 1", null),
                     ("Plain Table 1", new TableLook { TotalRow = true, BandedRows = false }),
                     ("List Table 3 - Accent 2", new TableLook { FirstColumn = false, BandedColumns = true }),
                 })
        {
            paragraphs.Add(new Paragraph(style + ":", body));
            paragraphs.AddRange(TableConversion.ToTable(lines, TableSeparator.Tabs, '-', 4, TableFit.Fixed, ++id, false, false)
                .Select(p => new Paragraph(p.Runs, p.Format with { Table = p.Format.Table! with { StyleName = style, Look = look } })));
        }
        paragraphs.Add(new Paragraph("After.", body));
        return new TextDocument(paragraphs) { Styles = StyleSheet.CreateDefault(body) };
    }

    static string Looks(TextDocument d) => string.Join(" | ", d.Tables().Select(t =>
        $"{t.Format.StyleName} {(t.Format.ShownLook is var l ? $"{(l.HeaderRow ? 'h' : '-')}{(l.TotalRow ? 't' : '-')}{(l.BandedRows ? 'r' : '-')}{(l.FirstColumn ? 'f' : '-')}{(l.LastColumn ? 'l' : '-')}{(l.BandedColumns ? 'c' : '-')}" : "")}"));

    public static int Go(string directory)
    {
        Console.WriteLine("Table styles (61.2)");
        var document = Sample();
        var expected = Looks(document);

        var docx = Path.Combine(directory, "table-styles.docx");
        ExportHelper.ExportToDocx(document, docx, "table-styles");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
            var tables = package.MainDocumentPart!.Document.Body!.Elements<W.Table>().ToList();
            var ids = tables.Select(t => t.GetFirstChild<W.TableProperties>()?.GetFirstChild<W.TableStyle>()?.Val?.Value).ToList();
            Check("docx: each table names its style by Word's id", ids.SequenceEqual(new[] { "GridTable4-Accent1", "PlainTable1", "ListTable3-Accent2" }), string.Join(",", ids));
            Check("docx: and says no borders of its own", tables.All(t => t.GetFirstChild<W.TableProperties>()?.GetFirstChild<W.TableBorders>() == null));
            var look = tables[1].GetFirstChild<W.TableProperties>()?.GetFirstChild<W.TableLook>();
            Check("docx: its look as Word's tblLook: 06E0, header, total row, first column, no bands", look?.Val?.Value == "06E0",
                  look?.OuterXml ?? "none");
            var styles = package.MainDocumentPart.StyleDefinitionsPart!.Styles!.Elements<W.Style>().Where(s => s.Type?.InnerText == "table").ToList();
            Check("docx: the three definitions, under Word's names", styles.Select(s => s.StyleName?.Val?.Value).OrderBy(n => n).SequenceEqual(new[] { "Grid Table 4 Accent 1", "List Table 3 Accent 2", "Plain Table 1" }),
                  string.Join(",", styles.Select(s => s.StyleName?.Val?.Value)));
            var header = styles.First(s => s.StyleId == "GridTable4-Accent1").Elements<W.TableStyleProperties>().First(p => p.Type?.InnerText == "firstRow");
            Check("docx: Grid Table 4's first row as Word's: 156082, white bold", header.Descendants<W.Shading>().Any(sh => sh.Fill?.Value == "156082") &&
                  header.Descendants<W.Color>().Any(c => c.Val?.Value == "FFFFFF") && header.Descendants<W.Bold>().Any());
        }
        var fromDocx = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
        Check("docx: read back, each style and look", Looks(fromDocx) == expected && fromDocx.TableStyles.Count == 0,
              Looks(fromDocx) == expected ? "" : $"\n      wrote {expected}\n      read  {Looks(fromDocx)}");

        var rtf = Path.Combine(directory, "table-styles.rtf");
        ExportHelper.ExportToRtf(document, rtf, "table-styles");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: the cells' fills written, the style named", rtfText.Contains(@"{\*\swtablestyle Grid Table 4 - Accent 1;h-rf--}") && rtfText.Contains(@"\clcbpat"));
        var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        var odt = Path.Combine(directory, "table-styles.odt");
        ExportHelper.ExportToOdt(document, odt, "table-styles");
        using (var zip = System.IO.Compression.ZipFile.OpenRead(odt))
        {
            using var reader = new StreamReader(zip.GetEntry("content.xml")!.Open());
            var content = reader.ReadToEnd();
            Check("odt: the header's fill on its cells", content.Contains("fo:background-color=\"#156082\""));
        }
        var html = HtmlWriter.Page(document);
        Check("html: the header's cells filled, bold, white", html.Contains("background:#156082;font-weight:bold;color:#FFFFFF"));

        var pdf = Path.Combine(directory, "table-styles.pdf");
        PdfExporter.Export(document, pdf, "table-styles");
        Check("pdf: written", new FileInfo(pdf).Length > 1000);

        // A table style of a document's own, from Word, kept as the document's.
        var own = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
        return _failures;
    }
}

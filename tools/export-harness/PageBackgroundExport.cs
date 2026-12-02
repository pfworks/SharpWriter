using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>Watermarks and page borders (53): Word's VML watermark in the headers and w:pgBorders in DOCX, \shp and \pgbrdr in RTF, and back. The same files go to Word.</summary>
static class PageBackgroundExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>Words corner to corner, half see-through, and a red double border round the first page, from the text.</summary>
    public static TextDocument Words()
    {
        var body = CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 };
        var document = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("A page with a watermark behind it and a border round it.", body) }),
        });
        document.FinalSection = document.FinalSection with
        {
            Header = PageFurniture.Empty with { Center = "Report" },
            Watermark = new Watermark { Text = "CONFIDENTIAL" },
            PageBorder = new PageBorder { Style = BorderStyle.Double, Width = 1.5, Colour = "#FF0000", FromText = true, Top = 10, Bottom = 4, Left = 4, Right = 4, Pages = PageBorderPages.FirstOnly },
        };
        return document;
    }

    /// <summary>A picture, washed out, at twice its size, and a dotted blue border on the top and bottom from the page's edge; no header.</summary>
    public static TextDocument Picture()
    {
        var document = new TextDocument(new[] { new Paragraph(new[] { new Run("A picture behind the text.") }) });
        var picture = Float.TinyPng() with { Width = 72, Height = 72 };
        document.FinalSection = document.FinalSection with
        {
            Watermark = new Watermark { Kind = WatermarkKind.Picture, Picture = picture, Scale = 200 },
            PageBorder = new PageBorder { Edges = BoxEdges.TopBottom, Style = BorderStyle.Dotted, Width = 3, Colour = "#0000FF", Top = 30, Bottom = 30 },
        };
        return document;
    }

    static string Looks(TextDocument d)
    {
        var f = d.FinalSection;
        var w = f.Watermark is { } m
            ? m.Kind == WatermarkKind.Text ? $"text {m.Text} {m.Font} {m.Size} {m.Colour} semi {m.SemiTransparent} diagonal {m.Diagonal}"
              : $"picture {m.Picture?.PixelWidth}x{m.Picture?.PixelHeight} scale {m.Scale} washout {m.Washout}"
            : "no watermark";
        var b = f.PageBorder is { } p ? $"border {p.Edges} {p.Style} {p.Width} {p.Colour} text {p.FromText} {p.Top}/{p.Bottom}/{p.Left}/{p.Right} {p.Pages}" : "no border";
        return $"{w}; {b}; header [{f.Header.Center}]";
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Watermarks and page borders (53)");
        foreach (var (name, document) in new[] { ("watermark-words", Words()), ("watermark-picture", Picture()) })
        {
            var expected = Looks(document);
            var docx = Path.Combine(directory, name + ".docx");
            ExportHelper.ExportToDocx(document, docx, name);
            using (var package = WordprocessingDocument.Open(docx, false))
            {
                var errors = new OpenXmlValidator().Validate(package).ToList();
                Check($"{name} docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
                var main = package.MainDocumentPart!;
                var shapes = main.HeaderParts.SelectMany(h => h.Header!.Descendants().Where(e => e.LocalName == "shape")).Select(s => s.GetAttributes().First(a => a.LocalName == "id").Value).ToList();
                Check($"{name} docx: Word's watermark shape in the header", shapes.Count == 1 && (shapes[0]!.StartsWith("PowerPlusWaterMarkObject") || shapes[0]!.StartsWith("WordPictureWatermark")), string.Join(", ", shapes));
                var borders = main.Document.Body!.Descendants<W.PageBorders>().FirstOrDefault();
                Check($"{name} docx: w:pgBorders", borders != null && borders.ChildElements.Count == (name.EndsWith("words") ? 4 : 2), borders?.OuterXml ?? "(none)");
            }
            var fromDocx = Looks(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
            Check($"{name} docx: read back the same", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

            var rtf = Path.Combine(directory, name + ".rtf");
            ExportHelper.ExportToRtf(document, rtf, name);
            var text = File.ReadAllText(rtf);
            Check($"{name} rtf: \\pgbrdr and the watermark's \\shp", text.Contains(@"\pgbrdropt") && text.Contains(@"\shp{\*\shpinst"));
            var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
            Check($"{name} rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

            var pdf = Path.Combine(directory, name + ".pdf");
            PdfExporter.Export(document, pdf, name);
            Check($"{name} pdf: written", new FileInfo(pdf).Length > 1000);
        }
        return _failures;
    }
}

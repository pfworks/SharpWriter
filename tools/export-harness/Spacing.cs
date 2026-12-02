using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Line spacing by Word's rules and borders on any side, in each style (41):
/// kept both ways through #Writer's DOCX and RTF, the DOCX valid. The same
/// file goes to Word at the phase's end.
/// </summary>
static class Spacing
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static string Looks(TextDocument d) => string.Join(" | ", d.Paragraphs.Where(p => p.Text.Length > 0).Select(p =>
    {
        var f = p.Format;
        var line = f.LineRule == LineSpacingRule.Multiple ? $"x{f.LineSpacing:0.##}" : $"{f.LineRule} {f.LinePoints:0.#}";
        var box = f.Box is { } b ? $" [{b.Edges} {b.Style} {b.BorderWidth:0.##} {b.Border}{(b.Fill.Length > 0 ? " on " + b.Fill : "")}]" : "";
        return line + box;
    }));

    public static TextDocument Sample()
    {
        var f = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };
        return new TextDocument(new[]
        {
            new Paragraph("Exactly 18 points a line, whatever the size of the text in it.", f, ParagraphFormat.Default with { LineRule = LineSpacingRule.Exactly, LinePoints = 18 }),
            new Paragraph("At least 16 points a line.", f, ParagraphFormat.Default with { LineRule = LineSpacingRule.AtLeast, LinePoints = 16 }),
            new Paragraph("One and a half lines.", f, ParagraphFormat.Default with { LineSpacing = 1.5 }),
            new Paragraph("Ruled above only.", f, ParagraphFormat.Default with { Box = new ParagraphBox { Edges = BoxEdges.Top, BorderWidth = 1 } }),
            new Paragraph("Ruled double, left and right.", f, ParagraphFormat.Default with { Box = new ParagraphBox { Edges = BoxEdges.Left | BoxEdges.Right, Style = BorderStyle.Double, BorderWidth = 0.75, Border = "#1F5FA8" } }),
            new Paragraph("A dotted box, shaded.", f, ParagraphFormat.Default with { Box = new ParagraphBox { Style = BorderStyle.Dotted, BorderWidth = 1.5, Border = "#C00000", Fill = "#FFF2CC" } }),
            new Paragraph("Dashed below.", f, ParagraphFormat.Default with { Box = new ParagraphBox { Edges = BoxEdges.Bottom, Style = BorderStyle.Dashed, BorderWidth = 2.25 } }),
        });
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Line spacing rules and borders (41)");
        var document = Sample();
        var expected = Looks(document);

        var docx = Path.Combine(directory, "spacing.docx");
        ExportHelper.ExportToDocx(document, docx, "spacing");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
        }
        var fromDocx = Looks(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back as written", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

        var rtf = Path.Combine(directory, "spacing.rtf");
        ExportHelper.ExportToRtf(document, rtf, "spacing");
        var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back as written", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        var pdf = Path.Combine(directory, "spacing.pdf");
        PdfExporter.Export(document, pdf, "spacing");
        Check("pdf: written", File.Exists(pdf) && new FileInfo(pdf).Length > 1000);
        return _failures;
    }
}

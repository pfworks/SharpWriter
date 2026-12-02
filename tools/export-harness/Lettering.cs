using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Character formatting (39): superscript, subscript, small and all caps,
/// each underline style with a colour of its own, kept both ways through
/// #Writer's DOCX and RTF, the DOCX valid. The same file goes to Word at the
/// phase's end.
/// </summary>
static class Lettering
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static readonly CharacterFormat Plain = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 12 };

    /// <summary>Each lettered run, by its words, as one line per run.</summary>
    static string Lettered(TextDocument d) => string.Join(" | ", d.Paragraphs.SelectMany(p => p.Runs)
        .Where(r => r.Text.Trim().Length > 0 && (r.Format.Position != VerticalPosition.Normal || r.Format.SmallCaps || r.Format.AllCaps || r.Format.Underline))
        .Select(r =>
        {
            var f = r.Format;
            var parts = new List<string> { r.Text.Trim() };
            if (f.Position != VerticalPosition.Normal) parts.Add(f.Position.ToString());
            if (f.SmallCaps) parts.Add("SmallCaps");
            if (f.AllCaps) parts.Add("AllCaps");
            if (f.Underline) parts.Add("u:" + f.UnderlineStyle + (f.UnderlineColour.Length > 0 ? f.UnderlineColour : ""));
            return string.Join(" ", parts);
        }));

    public static TextDocument Sample()
    {
        var runs = new List<Run>
        {
            new("Water is H", Plain), new("2", Plain with { Position = VerticalPosition.Subscript }),
            new("O and energy is mc", Plain), new("2", Plain with { Position = VerticalPosition.Superscript }),
            new(". ", Plain), new("Small capitals", Plain with { SmallCaps = true }),
            new(" and ", Plain), new("all capitals", Plain with { AllCaps = true }), new(".", Plain),
        };
        var underlines = new List<Run>();
        foreach (var style in Enum.GetValues<UnderlineStyle>())
        {
            underlines.Add(new Run(style.ToString().ToLowerInvariant() + " line", Plain with { Underline = true, UnderlineStyle = style }));
            underlines.Add(new Run(", ", Plain));
        }
        underlines.Add(new Run("red under blue", Plain with { Underline = true, UnderlineStyle = UnderlineStyle.Double, UnderlineColour = "#FF0000", Foreground = "#0000FF" }));
        return new TextDocument(new[] { new Paragraph(runs), new Paragraph(underlines) });
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Character formatting (39)");
        var document = Sample();
        var expected = Lettered(document);

        var docx = Path.Combine(directory, "lettering.docx");
        ExportHelper.ExportToDocx(document, docx, "lettering");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
        }
        var fromDocx = Lettered(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back as written", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

        var rtf = Path.Combine(directory, "lettering.rtf");
        ExportHelper.ExportToRtf(document, rtf, "lettering");
        var fromRtf = Lettered(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back as written", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        // Raised and lowered in the PDF too: it is the editor's own drawing.
        var pdf = Path.Combine(directory, "lettering.pdf");
        PdfExporter.Export(document, pdf, "lettering");
        Check("pdf: written", File.Exists(pdf) && new FileInfo(pdf).Length > 1000);

        return _failures;
    }
}

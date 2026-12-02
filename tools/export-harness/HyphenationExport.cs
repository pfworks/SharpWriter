using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>Hyphenation (55): Word's settings and w:suppressAutoHyphens in DOCX, \hyphauto and \hyphpar0 in RTF, both hyphens both ways. The file goes to Word.</summary>
static class HyphenationExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public const string Long =
        "Extraordinary circumstances notwithstanding, the administration's comprehensive reorganization necessitated considerable " +
        "experimentation, unquestionably complicating international communications and characteristically overwhelming departmental " +
        "representatives, whose responsibilities multiplied incomprehensibly throughout the reorganization.";

    /// <summary>Two justified paragraphs, the second not to be hyphenated; an optional and a non-breaking hyphen; hyphenation on, Word's way.</summary>
    public static TextDocument Sample()
    {
        var body = CharacterFormat.Default with { FontFamily = "Calibri", FontSize = 11 };
        var justified = ParagraphFormat.Default with { Alignment = ParagraphAlignment.Justify };
        return new TextDocument(new[]
        {
            new Paragraph(new[] { new Run(Long, body) }, justified),
            new Paragraph(new[] { new Run(Long, body) }, justified with { NoHyphenation = true }),
            new Paragraph(new[] { new Run("An extra­ordinary word and a well‑known one.", body) }),
        })
        {
            Hyphenation = new HyphenationSettings { Automatic = true, Caps = false, Zone = 21.6, ConsecutiveLimit = 2 },
        };
    }

    static string Looks(TextDocument d) =>
        $"{d.Hyphenation}; not hyphenated: {string.Join(",", d.Paragraphs.Select((p, i) => p.Format.NoHyphenation ? i.ToString() : null).OfType<string>())}; " +
        $"optional {d.GetText().Count(c => c == '­')}, non-breaking {d.GetText().Count(c => c == '‑')}";

    public static int Go(string directory)
    {
        Console.WriteLine("Hyphenation (55)");
        var document = Sample();
        var expected = Looks(document);

        var docx = Path.Combine(directory, "hyphenation.docx");
        ExportHelper.ExportToDocx(document, docx, "hyphenation");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var settings = package.MainDocumentPart!.DocumentSettingsPart?.Settings;
            Check("docx: Word's w:autoHyphenation, w:consecutiveHyphenLimit, w:hyphenationZone (twips), w:doNotHyphenateCaps",
                  settings?.GetFirstChild<W.AutoHyphenation>() != null && settings.GetFirstChild<W.ConsecutiveHyphenLimit>()?.Val?.Value == 2 &&
                  settings.GetFirstChild<W.HyphenationZone>()?.Val?.Value == "432" && settings.GetFirstChild<W.DoNotHyphenateCaps>() != null, settings?.OuterXml[..Math.Min(300, settings.OuterXml.Length)] ?? "(none)");
            var body = package.MainDocumentPart.Document.Body!;
            Check("docx: w:suppressAutoHyphens on the second paragraph, w:softHyphen and w:noBreakHyphen in the third",
                  body.Descendants<W.SuppressAutoHyphens>().Count() == 1 && body.Descendants<W.SoftHyphen>().Count() == 1 && body.Descendants<W.NoBreakHyphen>().Count() == 1);
        }
        var fromDocx = Looks(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back the same", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

        var rtf = Path.Combine(directory, "hyphenation.rtf");
        ExportHelper.ExportToRtf(document, rtf, "hyphenation");
        var text = File.ReadAllText(rtf);
        Check("rtf: \\hyphauto1\\hyphcaps0\\hyphhotz432\\hyphconsec2, \\hyphpar0, \\- and \\_",
              text.Contains(@"\hyphauto1\hyphcaps0\hyphhotz432\hyphconsec2") && text.Contains(@"\hyphpar0") && text.Contains(@"extra\-ordinary") && text.Contains(@"well\_known"));
        var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        var tex = LatexWriter.ToLatex(document, "hyphenation", _ => "");
        Check("latex: TeX's \\- for the optional hyphen", tex.Contains(@"extra\-ordinary") && tex.Contains(@"well\mbox{-}known"));

        var pdf = Path.Combine(directory, "hyphenation.pdf");
        PdfExporter.Export(document, pdf, "hyphenation");
        Check("pdf: written", new FileInfo(pdf).Length > 1000);
        return _failures;
    }
}

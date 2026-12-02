using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// Phase 27's gaps in files: odd- and even-page section starts, and a page
/// break before everything (a blank first page), through DOCX, RTF, LaTeX and
/// PDF, and "page break before" on a first paragraph, which Word ignores.
/// </summary>
static class SmallGaps
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>Three sections: the second starts on an odd page, the third on an even one; a page break before everything.</summary>
    static TextDocument Sample()
    {
        var list = new List<Paragraph>
        {
            new("Chapter one, after a blank first page."),
            new("Chapter two, on an odd page."),
            new("Chapter three, on an even page."),
        };
        list[0] = list[0].WithFormat(list[0].Format with { BreakBefore = BreakKind.Page, SectionEnd = new SectionFormat { Break = SectionStart.OddPage } });
        list[1] = list[1].WithFormat(list[1].Format with { SectionEnd = new SectionFormat { Break = SectionStart.EvenPage } });
        return new TextDocument(list);
    }

    static string Shape(TextDocument d) =>
        string.Join(" | ", d.Sections().Select(s => $"{s.Start}:{d.Paragraphs[s.FirstParagraph].Text}")) +
        (d.Paragraphs[0].Format.BreakBefore == BreakKind.Page ? " +break first" : "");

    public static int Go(string directory)
    {
        Console.WriteLine("Odd and even pages, and a blank first page (27)");
        var document = Sample();
        var expected = Shape(document);

        // ---- DOCX ----
        var docx = Path.Combine(directory, "gaps.docx");
        ExportHelper.ExportToDocx(document, docx, "gaps");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => e.Description)));
            var types = package.MainDocumentPart!.Document.Body!.Descendants<W.SectionProperties>()
                .Select(s => s.GetFirstChild<W.SectionType>()?.Val?.InnerText ?? "nextPage").ToList();
            var first = package.MainDocumentPart.Document.Body.Elements<W.Paragraph>().First();
            Check("docx: each section's start as Word's (oddPage, evenPage), the first paragraph opening with a page break",
                  types.SequenceEqual(new[] { "nextPage", "oddPage", "evenPage" }) &&
                  first.Elements<W.Run>().First().GetFirstChild<W.Break>()?.Type?.Value == W.BreakValues.Page,
                  string.Join(", ", types));
        }
        var fromDocx = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
        Check("docx: read back the same", Shape(fromDocx) == expected, Shape(fromDocx));

        // Word's own "page break before" on the first paragraph does nothing there.
        var property = Path.Combine(directory, "gaps-pagebreakbefore.docx");
        using (var package = WordprocessingDocument.Create(property, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            main.Document = new W.Document(new W.Body(
                new W.Paragraph(new W.ParagraphProperties(new W.PageBreakBefore()), new W.Run(new W.Text("First."))),
                new W.Paragraph(new W.ParagraphProperties(new W.PageBreakBefore()), new W.Run(new W.Text("Second.")))));
        }
        var fromProperty = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(property));
        Check("docx: Word's \"page break before\" on the first paragraph is read as nothing, on a later one as a break",
              fromProperty.Paragraphs[0].Format.BreakBefore == BreakKind.None && fromProperty.Paragraphs[1].Format.BreakBefore == BreakKind.Page);

        // ---- RTF ----
        var rtf = Path.Combine(directory, "gaps.rtf");
        ExportHelper.ExportToRtf(document, rtf, "gaps");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: \\sbkodd and \\sbkeven", rtfText.Contains(@"\sbkodd") && rtfText.Contains(@"\sbkeven"));
        var fromRtf = SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf));
        Check("rtf: read back the same", Shape(fromRtf) == expected, Shape(fromRtf));
        var pagebb = SharpWriter.Import.RtfImporter.Read(@"{\rtf1\ansi\pard\pagebb First.\par\pard\pagebb Second.\par}");
        Check("rtf: \\pagebb on the first paragraph is read as nothing, on a later one as a break",
              pagebb.Paragraphs[0].Format.BreakBefore == BreakKind.None && pagebb.Paragraphs[1].Format.BreakBefore == BreakKind.Page);

        // ---- LaTeX ----
        var tex = Path.Combine(directory, "gaps.tex");
        LatexWriter.Export(document, tex, "gaps");
        var texText = File.ReadAllText(tex);
        Check("latex: a blank first page (\\null\\newpage), and the odd- and even-page commands defined and used",
              texText.Contains(@"\null\newpage") && Regex.IsMatch(texText, @"\\newcommand\{\\swoddpage\}") &&
              Regex.IsMatch(texText, @"^\\swoddpage\r?$", RegexOptions.Multiline) && Regex.IsMatch(texText, @"^\\swevenpage\r?$", RegexOptions.Multiline));
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            var pdf = Path.ChangeExtension(tex, ".pdf");
            // Its page objects are packed in compressed streams: counted inside them.
            var bytes = ok ? File.ReadAllBytes(pdf) : Array.Empty<byte>();
            var latin = System.Text.Encoding.Latin1.GetString(bytes);
            var pages = ok ? new[] { latin }.Concat(Properties.Streams(bytes, latin)).Sum(s => Regex.Matches(s, @"/Type\s*/Page(?![s\w])").Count) : 0;
            Check("latex: compiles to four pages: blank, chapter one, chapter two on odd page 3, chapter three on even page 4",
                  ok && pages == 4, ok ? $"{pages} pages" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        var fromTex = SharpWriter.Import.LatexImporter.Load(tex);
        Check("latex: read back the same", Shape(fromTex) == expected, Shape(fromTex));
        Check("latex: a \\newpage with nothing before it is dropped, as LaTeX drops it",
              SharpWriter.Import.LatexImporter.Read(@"\documentclass{article}\begin{document}\newpage Hello.\end{document}").Paragraphs[0].Format.BreakBefore == BreakKind.None);

        // ---- PDF: the editor's pages ----
        var pdfPath = Path.Combine(directory, "gaps.pdf");
        PdfExporter.Export(document, pdfPath, "gaps");
        var pdfPages = SharpWriter.Pdf.PdfFile.Read(File.ReadAllBytes(pdfPath))!.Objects.Values.Count(o => Regex.IsMatch(o.Body, @"/Type\s*/Page\b"));
        Check("pdf: four pages, as LaTeX's", pdfPages == 4, $"{pdfPages} pages");

        // And where a blank page is needed: one page of text, then an odd-page start.
        var blanking = new TextDocument(new[] { new Paragraph("One."), new Paragraph("Two, on page 3.") });
        blanking.MapParagraphFormat(0, 0, f => f with { SectionEnd = new SectionFormat { Break = SectionStart.OddPage } });
        var blankingPath = Path.Combine(directory, "gaps-blank.pdf");
        PdfExporter.Export(blanking, blankingPath, "blank");
        var blankingPages = SharpWriter.Pdf.PdfFile.Read(File.ReadAllBytes(blankingPath))!.Objects.Values.Count(o => Regex.IsMatch(o.Body, @"/Type\s*/Page\b"));
        Check("pdf: one page, then an odd-page start: a blank page 2, the section on page 3", blankingPages == 3, $"{blankingPages} pages");
        var blankTex = Path.Combine(directory, "gaps-blank.tex");
        LatexWriter.Export(blanking, blankTex, "blank");
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tec && File.Exists(tec))
        {
            var (ok, _) = Latex.Compile(tec, blankTex, directory);
            var bytes = ok ? File.ReadAllBytes(Path.ChangeExtension(blankTex, ".pdf")) : Array.Empty<byte>();
            var latin = System.Text.Encoding.Latin1.GetString(bytes);
            var pages = new[] { latin }.Concat(Properties.Streams(bytes, latin)).Sum(s => Regex.Matches(s, @"/Type\s*/Page(?![s\w])").Count);
            Check("latex: the same three pages", ok && pages == 3, $"{pages} pages");
        }

        // ---- .swdoc ----
        Check(".swdoc: read back the same", Shape(DocumentFile.Deserialize(DocumentFile.Serialize(document))) == expected);
        return _failures;
    }
}

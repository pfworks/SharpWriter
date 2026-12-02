using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// Cross-references (30) through every format and back: to a heading's words,
/// its page (the heading on page 2) and which way it is, and one back up.
/// </summary>
static class CrossRefs
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>Each reference as kind:heading, in order.</summary>
    static string References(TextDocument d) =>
        string.Join("; ", CrossReferences.All(d).Select(c => $"{c.Reference.Kind}:{c.Reference.Heading}"));

    /// <summary>The text of the first paragraph with each reference as it shows.</summary>
    static string FirstShown(TextDocument d, Func<int, string?>? pageOf) => string.Concat(d.Paragraphs[0].Runs.Select(r =>
        r.CrossRef is { } c ? CrossReferences.Shown(d, 0, c, pageOf) : r.Text));

    public static int Go(string directory)
    {
        Console.WriteLine("Cross-references (30)");
        var styles = StyleSheet.CreateDefault();
        Paragraph Heading(string text) => new(new[] { new Run(text, styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1")));
        var plain = styles.Get(StyleSheet.NormalStyle).Character;
        var road = new CrossRefContent("Part 1: The Road");
        var document = new TextDocument(new[]
        {
            new Paragraph(new[]
            {
                new Run("See ", plain), Run.ForCrossRef(road, plain), new Run(" on page ", plain),
                Run.ForCrossRef(road with { Kind = CrossRefKind.Page }, plain), new Run(", ", plain),
                Run.ForCrossRef(road with { Kind = CrossRefKind.AboveBelow }, plain), new Run(".", plain),
            }, ParagraphFormat.Default),
            Heading("Introduction"),
            new Paragraph(new[] { new Run("Part 1: The Road", styles.Get("Heading 1").Character) },
                          StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1")) with { BreakBefore = BreakKind.Page }),
            new Paragraph(new[] { new Run("Back to ", plain), Run.ForCrossRef(new CrossRefContent("Introduction"), plain), new Run(".", plain) }, ParagraphFormat.Default),
        }) { Styles = styles };
        var expected = References(document);
        Check("the sample has four references", expected == "Text:Part 1: The Road; Page:Part 1: The Road; AboveBelow:Part 1: The Road; Text:Introduction", expected);

        // Laid out: the heading is on page 2, and the references say so.
        var editor = new DocumentEditor { Document = document };
        editor.PrepareForPrint(PageSetup.PointsPerInch);
        var pages = editor.HeadingPageNumbers;
        var shown = FirstShown(document, h => pages.TryGetValue(h, out var p) ? p : null);
        Check("laid out: words, page and way shown", shown == "See Part 1: The Road on page 2, below.", shown);
        Check("laid out: shown in the editor as in the file", editor.ShownCrossRef(4, road) == "Part 1: The Road" &&
              editor.ShownCrossRef(4, road with { Kind = CrossRefKind.Page }) == "2", editor.ShownCrossRef(4, road with { Kind = CrossRefKind.Page }));

        // DOCX: Word's REF and PAGEREF fields to a bookmark on the heading, the results what is shown.
        var docx = Path.Combine(directory, "crossrefs.docx");
        ExportHelper.ExportToDocx(document, docx, "crossrefs", pages);
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => e.Description)));
            var body = package.MainDocumentPart!.Document.Body!;
            var fields = body.Descendants<W.SimpleField>().Select(f => (f.Instruction!.Value!.Trim(), f.InnerText)).ToList();
            var marks = body.Descendants<W.BookmarkStart>().ToDictionary(b => b.Name!.Value!, b => b.Ancestors<W.Paragraph>().First().InnerText);
            Check("docx: REF, PAGEREF and REF \\p fields with their results",
                  fields.Count == 4 && fields[0] == (@"REF _Ref1 \h", "Part 1: The Road") && fields[1] == (@"PAGEREF _Ref1 \h", "2") &&
                  fields[2] == (@"REF _Ref1 \p \h", "below") && fields[3] == (@"REF _Ref2 \h", "Introduction"),
                  string.Join(" | ", fields));
            Check("docx: the bookmarks are on the headings",
                  marks.GetValueOrDefault("_Ref1") == "Part 1: The Road" && marks.GetValueOrDefault("_Ref2") == "Introduction",
                  string.Join(", ", marks.Select(m => $"{m.Key}={m.Value}")));
        }
        Check("docx: read back the same", References(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx))) == expected);

        // RTF: the same fields.
        var rtf = Path.Combine(directory, "crossrefs.rtf");
        ExportHelper.ExportToRtf(document, rtf, "crossrefs", pages);
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: REF and PAGEREF fields to the bookmarks",
              rtfText.Contains(@"\fldinst { REF _Ref1 \\h }") && rtfText.Contains(@"\fldinst { PAGEREF _Ref1 \\h }") &&
              rtfText.Contains(@"\fldinst { REF _Ref1 \\p \\h }") && Regex.Matches(rtfText, @"\\bkmkstart _Ref\d").Count == 2, "");
        Check("rtf: read back the same", References(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf))) == expected);

        // Markdown: links to the headings, the words shown.
        var markdown = MarkdownWriter.Write(document, "crossrefs-images").Text;
        Check("markdown: links to the headings' anchors",
              markdown.Contains("See [Part 1: The Road](#part-1-the-road) on page [Part 1: The Road](#part-1-the-road), [below](#part-1-the-road).") &&
              markdown.Contains("Back to [Introduction](#introduction)."), markdown.Split('\n')[0]);

        // LaTeX: \hyperlink for the words, \pageref to a \label for the page.
        var tex = Path.Combine(directory, "crossrefs.tex");
        LatexWriter.Export(document, tex, "crossrefs");
        var texText = File.ReadAllText(tex);
        Check("latex: \\hyperlink, \\pageref and \\label",
              texText.Contains(@"\hyperlink{part-1-the-road}{Part 1: The Road} on page \pageref{part-1-the-road}, \hyperlink{part-1-the-road}{below}") &&
              Regex.IsMatch(texText, @"\\section\*\{Part 1: The Road\}\r?\n\\label\{part-1-the-road\}"), "");
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            Check("latex: compiles", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
            var pdfFromTex = Path.ChangeExtension(tex, ".pdf");
            if (ok && File.Exists(pdfFromTex))
            {
                // Its page objects are packed in compressed streams: counted inside them.
                var bytes = File.ReadAllBytes(pdfFromTex);
                var latin = System.Text.Encoding.Latin1.GetString(bytes);
                var count = new[] { latin }.Concat(Properties.Streams(bytes, latin)).Sum(s => Regex.Matches(s, @"/Type\s*/Page(?![s\w])").Count);
                Check("latex: two pages, and no reference left undefined",
                      count == 2 && !output.Any(l => l.Contains("undefined", StringComparison.OrdinalIgnoreCase)), $"{count} pages");
            }
        }
        Check("latex: the page reference read back", References(SharpWriter.Import.LatexImporter.Load(tex)).Contains("Page:Part 1: The Road"));

        // PDF: each reference a link to its heading.
        var pdfPath = Path.Combine(directory, "crossrefs.pdf");
        PdfExporter.Export(document, pdfPath, "crossrefs");
        var pdf = SharpWriter.Pdf.PdfFile.Read(File.ReadAllBytes(pdfPath))!;
        var dests = pdf.Objects.Values.Select(o => Regex.Match(o.Body, @"/Subtype\s*/Link\b[\s\S]*/Dest\s*/([\w.-]+)")).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
        Check("pdf: each reference a link to its heading", dests.Count(d => d == "heading-2") == 3 && dests.Count(d => d == "heading-1") == 1, string.Join(", ", dests));

        // Plain text: what each shows.
        var text = CrossReferences.PlainText(document, r => SharpWriter.Model.Hyperlinks.Target(document, r.Address) is { } h ? pages.GetValueOrDefault(h) : null);
        Check("plain text: what each shows", text.StartsWith("See Part 1: The Road on page 2, below.\n") && text.EndsWith("Back to Introduction."), text.Split('\n')[0]);

        Check(".swdoc: read back the same", References(DocumentFile.Deserialize(DocumentFile.Serialize(document))) == expected);
        Check("exporting leaves the document as it was", References(document) == expected);
        return _failures;
    }
}

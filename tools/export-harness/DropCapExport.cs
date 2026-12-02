using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>Drop caps (48): Word's frame paragraphs in DOCX and RTF, and back as one paragraph each; the DOCX valid. The same files go to Word.</summary>
static class DropCapExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static TextDocument Sample()
    {
        var body = CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 };
        const string story = "nce upon a time there was a garden at the edge of the town, where the beans grew taller than the shed and the marrows were as fat as pigs.";
        return new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("O" + story, body) }, ParagraphFormat.Default with { DropCap = new DropCap(DropCapKind.Dropped, 3, 4) }),
            new Paragraph(new[] { new Run("The second paragraph has none.", body) }),
            new Paragraph(new[] { new Run("Margins are for notes, and here for a letter as well, standing out beside two lines of text.", body) },
                          ParagraphFormat.Default with { DropCap = new DropCap(DropCapKind.InMargin, 2, 0, "Times New Roman") }),
        });
    }

    static string Looks(TextDocument d) =>
        string.Join(" | ", d.Paragraphs.Where(p => p.Length > 0).Select(p => p.Text[..12] + (p.Format.DropCap is { } c ? $" [{c.Kind} {c.Lines} {c.Distance} {c.Font}]" : "")));

    public static int Go(string directory)
    {
        Console.WriteLine("Drop caps (48)");
        var document = Sample();
        var expected = Looks(document);

        var docx = Path.Combine(directory, "drop-caps.docx");
        ExportHelper.ExportToDocx(document, docx, "drop-caps");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var paragraphs = package.MainDocumentPart!.Document.Body!.Elements<W.Paragraph>().ToList();
            var frames = paragraphs.Where(p => p.ParagraphProperties?.FrameProperties?.DropCap != null).ToList();
            Check("docx: Word's frame paragraphs, drop and margin, each its letter, the paragraph after without it",
                  frames.Count == 2 && frames[0].InnerText == "O" && frames[1].InnerText == "M" &&
                  paragraphs[paragraphs.IndexOf(frames[0]) + 1].InnerText.StartsWith("nce upon"), string.Join(" / ", paragraphs.Select(p => p.InnerText.Length > 10 ? p.InnerText[..10] : p.InnerText)));
        }
        var fromDocx = Looks(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back, each one paragraph with its drop cap", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

        var rtf = Path.Combine(directory, "drop-caps.rtf");
        ExportHelper.ExportToRtf(document, rtf, "drop-caps");
        Check("rtf: \\dropcapt and \\dropcapli frames", File.ReadAllText(rtf) is var text && text.Contains(@"\dropcapli3\dropcapt1") && text.Contains(@"\dropcapli2\dropcapt2"));
        var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        var pdf = Path.Combine(directory, "drop-caps.pdf");
        PdfExporter.Export(document, pdf, "drop-caps");
        Check("pdf: written", new FileInfo(pdf).Length > 1000);
        return _failures;
    }
}

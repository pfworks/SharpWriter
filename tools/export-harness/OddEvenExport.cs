using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// Different odd and even pages and a different first page (47): laid out
/// page by page, through DOCX and RTF and back; the DOCX valid. The same
/// files go to Word.
/// </summary>
static class OddEvenExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>Four pages: a title page of its own, then odd pages with the title right, even pages with the page left.</summary>
    public static TextDocument Sample()
    {
        var paragraphs = Enumerable.Range(1, 4).Select(i => new Paragraph(new[] { new Run($"Page {i} text.") },
            ParagraphFormat.Default with { BreakBefore = i > 1 ? BreakKind.Page : BreakKind.None })).ToList();
        return new TextDocument(paragraphs)
        {
            FinalSection = SectionFormat.Default with
            {
                Header = new PageFurniture { Right = "The Garden {page}" },
                Footer = new PageFurniture { Center = "Odd footer" },
                OddEven = true,
                EvenHeader = new PageFurniture { Left = "{page} Chapter One" },
                EvenFooter = new PageFurniture { Center = "Even footer" },
                DifferentFirst = true,
                FirstHeader = new PageFurniture { Center = "A Garden Book" },
                FirstFooter = PageFurniture.Empty,
            },
        };
    }

    static string Looks(SectionFormat s) =>
        $"odd [{s.Header.Left}|{s.Header.Center}|{s.Header.Right}] even [{s.EvenHeader?.Left}|{s.EvenHeader?.Center}|{s.EvenHeader?.Right}] " +
        $"first [{s.FirstHeader?.Left}|{s.FirstHeader?.Center}|{s.FirstHeader?.Right}] {(s.OddEven ? "odd-even" : "")} {(s.DifferentFirst ? "first" : "")} " +
        $"feet {s.Footer.Center}/{s.EvenFooter?.Center}/{s.FirstFooter?.Center}";

    public static int Go(string directory)
    {
        Console.WriteLine("Odd and even headers (47)");
        var document = Sample();
        var editor = new DocumentEditor { Document = document };
        editor.PrepareForPrint(PageSetup.PointsPerInch);
        var pages = editor.FurnitureLaid();
        var heads = string.Join(" / ", pages.Select(p => p.Header));
        Check("laid out: the title page its own, then odd and even by the page", heads == "|A Garden Book| / 2 Chapter One|| / ||The Garden 3 / 4 Chapter One||", heads);
        Check("laid out: footers likewise, the title page bare", string.Join(" / ", pages.Select(p => p.Footer)) == " / |Even footer| / |Odd footer| / |Even footer|",
              string.Join(" / ", pages.Select(p => p.Footer)));

        var expected = Looks(document.FinalSection);
        var docx = Path.Combine(directory, "odd-even.docx");
        ExportHelper.ExportToDocx(document, docx, "odd-even");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var section = package.MainDocumentPart!.Document.Body!.GetFirstChild<W.SectionProperties>()!;
            Check("docx: default, even and first headers, titlePg, and evenAndOddHeaders in the settings",
                  section.Elements<W.HeaderReference>().Select(h => h.Type?.InnerText ?? "default").OrderBy(t => t).SequenceEqual(new[] { "default", "even", "first" }) &&
                  section.GetFirstChild<W.TitlePage>() != null && package.MainDocumentPart.DocumentSettingsPart?.Settings?.GetFirstChild<W.EvenAndOddHeaders>() != null);
        }
        var fromDocx = Looks(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)).FinalSection);
        Check("docx: read back the same", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

        var rtf = Path.Combine(directory, "odd-even.rtf");
        ExportHelper.ExportToRtf(document, rtf, "odd-even");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: \\facingp, \\titlepg, \\headerr, \\headerl and \\headerf", rtfText.Contains(@"\facingp") && rtfText.Contains(@"\titlepg") &&
              rtfText.Contains(@"{\headerr") && rtfText.Contains(@"{\headerl") && rtfText.Contains(@"{\headerf"));
        var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)).FinalSection);
        Check("rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

        var tex = LatexWriter.ToLatex(document, "odd-even", _ => "");
        Check("latex: each slot by the page's parity, and a first-page style of its own", tex.Contains(@"\ifodd\value{page}") && tex.Contains(@"\fancypagestyle{firstpage}"));
        return _failures;
    }
}

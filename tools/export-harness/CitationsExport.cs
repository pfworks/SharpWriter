using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// Citations and the bibliography (58): in DOCX Word's sources part, its
/// CITATION fields in their content controls and its BIBLIOGRAPHY field; in
/// RTF the same fields and the sources in #Writer's group; read back. The
/// rest show their words. The same files go to Word.
/// </summary>
static class CitationsExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static TextDocument Sample(CitationStyle style = CitationStyle.Chicago)
    {
        var body = CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 };
        var sheet = StyleSheet.CreateDefault(body);
        var sources = new[]
        {
            new Source { Tag = "Smi19", Type = SourceType.Book, Authors = new[] { new Person("Smith", "John", "A.") }, Title = "The Art of Gardening", Year = "2019", City = "London", Publisher = "Green Press" },
            new Source { Tag = "Tay20", Type = SourceType.JournalArticle, Authors = new[] { new Person("Taylor", "Emma", "R.") }, Title = "Pollinators in Decline",
                         JournalName = "Journal of Ecology", Year = "2020", Volume = "45", Issue = "3", Pages = "112-130" },
            new Source { Tag = "Wil18", Type = SourceType.BookSection, Authors = new[] { new Person("Wilson", "Mark") }, Editors = new[] { new Person("Clarke", "Ruth") },
                         Title = "Composting Basics", BookTitle = "The Gardener's Handbook", Year = "2018", City = "Boston", Publisher = "Leaf Publishing", Pages = "45-67" },
            new Source { Tag = "Roy22", Type = SourceType.InternetSite, Corporate = "Royal Horticultural Society", Title = "Pruning Roses", InternetSiteTitle = "RHS",
                         Year = "2022", Month = "June", Day = "5", YearAccessed = "2024", MonthAccessed = "March", DayAccessed = "3", Url = "https://www.rhs.org.uk/pruning" },
        };
        return new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("Gardens ", body), Run.ForCitation(new CitationContent("Smi19", "23"), body), new Run(", bees ", body),
                                  Run.ForCitation(new CitationContent("Tay20"), body with { Bold = true }), new Run(" and compost ", body), Run.ForCitation(new CitationContent("Wil18"), body), new Run(".", body) }),
            new Paragraph(new[] { new Run("Roses: ", body), Run.ForCitation(new CitationContent("Roy22"), body), new Run(".", body) }),
            new Paragraph(new[] { new Run("Bibliography", sheet.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, sheet.Get("Heading 1"))),
            new Paragraph(new[] { Run.ForBibliography(new BibliographyContent(), body) }),
            new Paragraph(new[] { new Run("The end.", body) }),
        }) { Styles = sheet, Sources = sources, CitationStyle = style };
    }

    /// <summary>The body: a citation as ⟨tag:pages⟩, the bibliography as ⟨bibliography⟩.</summary>
    static string Shown(TextDocument d) => string.Join(" ¶ ", d.Paragraphs.Select(p => string.Concat(p.Runs.Select(r =>
        r.Citation is { } c ? $"⟨{c.Tag}:{c.Pages}{(r.Format.Bold ? " bold" : "")}⟩" : r.IsBibliography ? "⟨bibliography⟩" : r.Text))).Where(t => t.Length > 0));

    static string Sources(TextDocument d) => string.Join(" | ", d.Sources.Select(s => Citations.Marked(Citations.Bibliography(new[] { s }, CitationStyle.Apa, Array.Empty<string>())[0])));

    public static int Go(string directory)
    {
        Console.WriteLine("Citations and the bibliography (58)");
        var document = Sample();
        var expected = Shown(document);
        var entries = Citations.Entries(document).Select(Citations.Marked).ToList();

        var docx = Path.Combine(directory, "citations.docx");
        ExportHelper.ExportToDocx(document, docx, "citations");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var main = package.MainDocumentPart!;
            var part = main.CustomXmlParts.FirstOrDefault();
            var root = part == null ? null : XElement.Load(part.GetStream());
            Check("docx: the sources in Word's customXml part, its style Chicago",
                  SourcesXml.IsSources(root) && root!.Attribute("StyleName")?.Value == "Chicago" && root.Elements(SourcesXml.B + "Source").Count() == 4 &&
                  part!.CustomXmlPropertiesPart?.DataStoreItem?.SchemaReferences?.InnerXml.Contains("bibliography") == true);
            var body = main.Document.Body!;
            var codes = body.Descendants<W.FieldCode>().Select(c => c.Text.Trim()).ToList();
            Check("docx: CITATION fields, the pages as \\p, and BIBLIOGRAPHY",
                  codes.SequenceEqual(new[] { @"CITATION Smi19 \l 1033 \p 23", @"CITATION Tay20 \l 1033", @"CITATION Wil18 \l 1033", @"CITATION Roy22 \l 1033", "BIBLIOGRAPHY" }), string.Join(" / ", codes));
            Check("docx: each citation in Word's citation content control",
                  body.Descendants<W.SdtRun>().Count(s => s.SdtProperties?.GetFirstChild<W.SdtContentCitation>() != null) == 4);
            var results = body.Descendants<W.SdtRun>().Select(s => string.Concat(s.Descendants<W.Text>().Select(t => t.Text))).ToList();
            Check("docx: their results Chicago's", results.SequenceEqual(new[] { "(Smith 2019, 23)", "(Taylor 2020)", "(Wilson 2018)", "(Royal Horticultural Society 2022)" }), string.Join(" / ", results));
            var bib = body.Elements<W.Paragraph>().Where(p => p.ParagraphProperties?.ParagraphStyleId?.Val?.Value == "Bibliography").ToList();
            string Marked(W.Paragraph p) => string.Concat(p.Elements<W.Run>().Select(r => string.Concat(r.Elements<W.Text>().Select(t => t.Text)) is var words && r.RunProperties?.Italic != null ? "*" + words + "*" : words)).Replace("**", "");
            Check("docx: an entry a paragraph in the Bibliography style, its italics Word's", bib.Select(Marked).SequenceEqual(entries), string.Join(" / ", bib.Select(Marked)));
            Check("docx: with Word's half-inch hanging indent", bib.All(p => p.ParagraphProperties?.Indentation?.Hanging?.Value == "720"));
        }
        var fromDocx = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
        Check("docx: read back the same citations and bibliography", Shown(fromDocx) == expected, Shown(fromDocx) == expected ? "" : $"\n      wrote {expected}\n      read  {Shown(fromDocx)}");
        Check("docx: the same sources and style", Sources(fromDocx) == Sources(document) && fromDocx.CitationStyle == CitationStyle.Chicago, Sources(fromDocx));

        var rtf = Path.Combine(directory, "citations.rtf");
        ExportHelper.ExportToRtf(document, rtf, "citations");
        var text = File.ReadAllText(rtf);
        Check("rtf: CITATION and BIBLIOGRAPHY fields, the sources in #Writer's group",
              text.Contains(@"{\field{\*\fldinst { CITATION Smi19 \\l 1033 \\p 23 }}{\fldrslt {") && text.Contains(" BIBLIOGRAPHY ") && text.Contains(@"{\*\swsources "));
        var fromRtf = SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf));
        Check("rtf: read back the same", Shown(fromRtf) == expected, Shown(fromRtf) == expected ? "" : $"\n      wrote {expected}\n      read  {Shown(fromRtf)}");
        Check("rtf: the same sources and style", Sources(fromRtf) == Sources(document) && fromRtf.CitationStyle == CitationStyle.Chicago, Sources(fromRtf));

        // Every style through DOCX: its citations' words as written are the ones read back and worked out again.
        foreach (var style in Enum.GetValues<CitationStyle>())
        {
            var styled = Sample(style);
            var path = Path.Combine(directory, $"citations-{style}.docx");
            ExportHelper.ExportToDocx(styled, path, "citations");
            var back = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(path));
            var wrote = string.Join(" / ", styled.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsCitation).Select(r => Citations.Shown(styled, r.Citation!)));
            var read = string.Join(" / ", back.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsCitation).Select(r => Citations.Shown(back, r.Citation!)));
            // What #Writer shows, for the Word check to hold Word's against.
            File.WriteAllLines(Path.ChangeExtension(path, ".expected.txt"),
                styled.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsCitation).Select(r => "cite: " + Citations.Shown(styled, r.Citation!))
                      .Concat(Citations.Entries(styled).Select(e => "bib: " + Citations.Marked(e).Replace("**", ""))));
            Check($"docx in {Citations.NameOf(style)}: back the same", back.CitationStyle == style && wrote == read, wrote == read ? wrote : $"\n      wrote {wrote}\n      read  {read}");
        }

        // The rest show what Word would.
        var odt = Path.Combine(directory, "citations.odt");
        ExportHelper.ExportToOdt(document, odt, "citations");
        var fromOdt = SharpWriter.Import.OdtImporter.Read(File.ReadAllBytes(odt));
        var odtText = fromOdt.GetText();
        Check("odt: the citations' and entries' words", odtText.Contains("Gardens (Smith 2019, 23), bees (Taylor 2020)") && odtText.Contains("Smith, John A. 2019. The Art of Gardening. London: Green Press."), odtText.Replace("\n", " / "));
        var html = HtmlWriter.Page(document);
        Check("html: the citations, and the entries with their italics and hanging indent",
              html.Contains("Gardens (Smith 2019, 23)") && html.Contains("<p style=\"margin-left:36pt;text-indent:-36pt\">Smith, John A. 2019. <i>The Art of Gardening.</i> London: Green Press.</p>"));
        var markdown = MarkdownWriter.Write(document, "pictures").Text;
        Check("markdown: the same, italics in asterisks", markdown.Contains("Gardens (Smith 2019, 23)") && markdown.Contains("Smith, John A. 2019. *The Art of Gardening.* London: Green Press."), markdown);
        var latex = LatexWriter.ToLatex(document, "citations", _ => "");
        Check("latex: the citations, and the entries hanging", latex.Contains("Gardens (Smith 2019, 23)") && latex.Contains(@"\noindent\hangindent=0.5in Smith, John A. 2019. \textit{The Art of Gardening.} London: Green Press.\par"));
        var plain = CrossReferences.PlainText(document, null);
        Check("plain text: the same words", plain.Contains("Gardens (Smith 2019, 23)") && plain.Contains("Wilson, Mark. 2018. \"Composting Basics.\" In The Gardener's Handbook"), plain.Replace("\n", " / "));

        var pdf = Path.Combine(directory, "citations.pdf");
        PdfExporter.Export(document, pdf, "citations");
        Check("pdf: written", new FileInfo(pdf).Length > 1000);
        return _failures;
    }
}

using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// Hyperlinks (26) through every format and back: a link with a bold word in
/// it and an address with characters to escape, a mail link, one in a table
/// cell, one in a footnote, and one whose address LaTeX must escape.
/// </summary>
static class Hyperlinks
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    const string Guide = "https://example.com/guide?a=1&b=2";
    const string Mail = "mailto:ada@example.org";
    const string Cell = "https://example.com/cell";
    const string Note = "https://example.org/note";
    const string Odd = "https://example.com/a_b~c%20d#part";

    static CharacterFormat To(string address) => CharacterFormat.Default with { Link = address };

    public static TextDocument Sample()
    {
        var plain = CharacterFormat.Default;
        var note = new NoteContent
        {
            Kind = NoteKind.Footnote,
            Paragraphs = new[] { new Paragraph(new[] { new Run("See ", plain), new Run("the note's link", To(Note)), new Run(".", plain) }, ParagraphFormat.Default) },
        };
        var document = new TextDocument(new[]
        {
            new Paragraph(new[]
            {
                new Run("Read the ", plain), new Run("user ", To(Guide)), new Run("guide", To(Guide) with { Bold = true }),
                new Run(" or mail ", plain), new Run("Ada", To(Mail)), new Run(".", plain), Run.ForNote(note, plain),
            }, ParagraphFormat.Default),
            new Paragraph(new[] { new Run("An odd one: ", plain), new Run("this", To(Odd)), new Run(".", plain) }, ParagraphFormat.Default),
        });
        document.Insert(document.Length, TableOperations.BuildTable(1, 1, 2));
        var at = document.StartOfParagraph(document.Tables()[0].Cell(0, 1)[0]);
        document.Replace(at, 0, new DocumentFragment(new[]
        {
            new Paragraph(new[] { new Run("In a ", plain), new Run("cell", To(Cell)) }, document.Paragraphs[document.Locate(at).Index].Format),
        }));
        return document;
    }

    /// <summary>Every link's text and address, in the body then the notes: "user guide→https://…; Ada→mailto:…".</summary>
    static string Links(TextDocument d)
    {
        var paragraphs = d.Paragraphs.Concat(d.Notes().SelectMany(n => n.Note.Paragraphs));
        var links = new List<string>();
        foreach (var p in paragraphs)
        {
            string? current = null;
            var text = new StringBuilder();
            foreach (var run in p.Runs.Where(r => !r.IsObject).Append(new Run("", CharacterFormat.Default)))
            {
                if (run.Format.Link != current)
                {
                    if (current != null) links.Add($"{text}→{current}");
                    text.Clear();
                    current = run.Format.Link;
                }
                text.Append(run.Text);
            }
        }
        return string.Join("; ", links);
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Hyperlinks (26)");
        var document = Sample();
        var expected = Links(document);
        Check("the sample has its five links", expected.Split("; ").Length == 5, expected);

        // ---- DOCX ----
        var docx = Path.Combine(directory, "links.docx");
        ExportHelper.ExportToDocx(document, docx, "links");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => e.Description)));
            var main = package.MainDocumentPart!;
            var links = main.Document.Body!.Descendants<W.Hyperlink>().ToList();
            var targets = links.Select(l => main.HyperlinkRelationships.First(r => r.Id == l.Id!.Value).Uri.OriginalString).ToList();
            Check("docx: a w:hyperlink each, to its address by an external relationship, the bold word inside the guide's",
                  targets.SequenceEqual(new[] { Guide, Mail, Odd, Cell }) && main.HyperlinkRelationships.All(r => r.IsExternal) &&
                  links[0].Descendants<W.Text>().Count() == 2 && links[0].Descendants<W.Bold>().Any(),
                  string.Join(", ", targets));
            var footnotes = main.FootnotesPart!;
            var inNote = footnotes.Footnotes!.Descendants<W.Hyperlink>().ToList();
            Check("docx: the footnote's link is a relationship of the footnotes part",
                  inNote.Count == 1 && footnotes.HyperlinkRelationships.Any(r => r.Id == inNote[0].Id!.Value && r.Uri.OriginalString == Note));
            Check("docx: links in Word's Hyperlink style, which is defined",
                  main.Document.Body.Descendants<W.Hyperlink>().SelectMany(h => h.Descendants<W.Run>()).All(r => r.RunProperties?.RunStyle?.Val?.Value == "Hyperlink") &&
                  main.StyleDefinitionsPart!.Styles!.Elements<W.Style>().Any(s => s.StyleId == "Hyperlink" && s.Type!.Value == W.StyleValues.Character));
        }
        var fromDocx = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
        Check("docx: read back, every link as it was", Links(fromDocx) == expected, Links(fromDocx));
        Check("docx: read back without Word's blue (the editor shows it), the bold kept",
              fromDocx.Paragraphs[0].Runs.Where(r => r.Format.Link == Guide).All(r => r.Format.Foreground == "" && !r.Format.Underline) &&
              fromDocx.Paragraphs[0].Runs.Any(r => r.Format.Link == Guide && r.Format.Bold));

        // As Word writes a link typed in it: a complex HYPERLINK field.
        var word = Path.Combine(directory, "links-field.docx");
        using (var package = WordprocessingDocument.Create(word, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            main.Document = new W.Document(new W.Body(new W.Paragraph(
                new W.Run(new W.Text("Go ") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve }),
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }),
                new W.Run(new W.FieldCode(" HYPERLINK \"https://example.com/field\" ") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve }),
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }),
                new W.Run(new W.Text("there")),
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End }),
                new W.Run(new W.Text(" or ") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve }),
                new W.SimpleField(new W.Run(new W.Text("here"))) { Instruction = " HYPERLINK \"https://example.com/simple\" " },
                new W.Hyperlink(new W.Run(new W.Text(" or inside") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve })) { Anchor = "_Toc1" })));
        }
        var fromField = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(word));
        Check("docx as Word writes fields: HYPERLINK fields read as links, a link within the document as text",
              Links(fromField) == "there→https://example.com/field; here→https://example.com/simple" && fromField.GetText() == "Go there or here or inside",
              Links(fromField) + " / " + fromField.GetText());

        // ---- RTF ----
        var rtf = Path.Combine(directory, "links.rtf");
        ExportHelper.ExportToRtf(document, rtf, "links");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: HYPERLINK fields, the result in the link's blue and underlined, its groups balanced",
              Regex.Matches(rtfText, @"\\fldinst \{HYPERLINK").Count == 5 && rtfText.Contains(@"\red5\green99\blue193") &&
              rtfText.Count(c => c == '{') - Regex.Matches(rtfText, @"\\\{").Count == rtfText.Count(c => c == '}') - Regex.Matches(rtfText, @"\\\}").Count);
        var fromRtf = SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf));
        Check("rtf: read back, every link as it was, without the blue", Links(fromRtf) == expected &&
              fromRtf.Paragraphs[0].Runs.Where(r => r.Format.Link != null).All(r => r.Format.Foreground == ""), Links(fromRtf));

        // ---- Markdown ----
        var markdown = MarkdownWriter.Write(document, "links-images").Text;
        Check("markdown: [text](address) and <address>", markdown.Contains("[user **guide**](https://example.com/guide?a=1&b=2)") &&
              markdown.Contains("[Ada](mailto:ada@example.org)") && markdown.Contains("(https://example.com/a_b~c%20d#part)"), markdown.Split('\n')[0]);
        var fromMarkdown = SharpWriter.Import.MarkdownImporter.Read(markdown);
        Check("markdown: read back, every link as it was", Links(fromMarkdown) == expected, Links(fromMarkdown));

        // ---- LaTeX ----
        var tex = Path.Combine(directory, "links.tex");
        LatexWriter.Export(document, tex, "links");
        var texText = File.ReadAllText(tex);
        Check("latex: \\href each, hyperref in the link's blue", Regex.Matches(texText, @"\\href\{").Count == 5 &&
              texText.Contains(@"\href{https://example.com/a\_b\~c\%20d\#part}{") && texText.Contains("urlcolor=swlink"));
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            var pdf = Path.ChangeExtension(tex, ".pdf");
            var pdfBytes = ok ? File.ReadAllBytes(pdf) : Array.Empty<byte>();
            // Its objects are packed in streams: Properties' search looks inside them.
            Check("latex: compiles, each address a link in its PDF, the odd one exact",
                  ok && Properties.PdfHas(pdfBytes, "https://example.com/a_b~c%20d#part") && Properties.PdfHas(pdfBytes, "mailto:ada@example.org"),
                  ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        var fromTex = SharpWriter.Import.LatexImporter.Load(tex);
        // (LaTeX reads an apostrophe as a curly one, as typesetting it would.)
        Check("latex: read back, every link as it was", Links(fromTex).Replace('’', '\'') == expected, Links(fromTex));

        // ---- .swdoc ----
        Check(".swdoc: read back, every link as it was", Links(DocumentFile.Deserialize(DocumentFile.Serialize(document))) == expected);

        // ---- PDF ----
        var pdfPath = Path.Combine(directory, "links.pdf");
        PdfExporter.Export(document, pdfPath, "links");
        var file = SharpWriter.Pdf.PdfFile.Read(File.ReadAllBytes(pdfPath))!;
        var uris = file.Objects.Values.Select(o => Regex.Match(o.Body, @"/S\s*/URI\s*/URI\s*\(([^)]*)\)")).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
        Check("pdf: a link area for each link, the note's and the cell's too, each to its address",
              new[] { Guide, Mail, Odd, Cell, Note }.All(a => uris.Contains(new Uri(a).AbsoluteUri)), string.Join(", ", uris.Distinct()));
        var rects = file.Objects.Values.Where(o => o.Body.Contains("/URI")).Select(o => Regex.Match(o.Body, @"/Rect \[([^\]]*)\]").Groups[1].Value).ToList();
        Check("pdf: the guide's two runs, plain and bold, are one link area", uris.Count(u => u == new Uri(Guide).AbsoluteUri) == 1, string.Join(" | ", rects));

        Check("exporting leaves the document as it was", Links(document) == expected);

        Places(directory);
        return _failures;
    }

    /// <summary>Links to places in the document (29): to a heading after them and one before, through every format.</summary>
    static void Places(string directory)
    {
        Console.WriteLine("Links to places in the document (29)");
        var styles = StyleSheet.CreateDefault();
        Paragraph Heading(string text) => new(new[] { new Run(text, styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1")));
        var plain = styles.Get(StyleSheet.NormalStyle).Character;
        var document = new TextDocument(new[]
        {
            Heading("Introduction"),
            new Paragraph(new[] { new Run("Go on to ", plain), new Run("the road", plain with { Link = "#Part 1: The Road" }), new Run(".", plain) }, ParagraphFormat.Default),
            Heading("Part 1: The Road"),
            new Paragraph(new[] { new Run("Back to ", plain), new Run("the start", plain with { Link = "#Introduction" }), new Run(".", plain) }, ParagraphFormat.Default),
        }) { Styles = styles };
        var expected = Links(document);
        Check("the sample links on to a heading and back to one", expected == "the road→#Part 1: The Road; the start→#Introduction", expected);

        // DOCX: each link a w:hyperlink to its heading's bookmark.
        var docx = Path.Combine(directory, "places.docx");
        ExportHelper.ExportToDocx(document, docx, "places");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => e.Description)));
            var body = package.MainDocumentPart!.Document.Body!;
            var anchors = body.Descendants<W.Hyperlink>().Select(h => h.Anchor?.Value).ToList();
            var marks = body.Descendants<W.BookmarkStart>().ToDictionary(b => b.Name!.Value!, b => b.Ancestors<W.Paragraph>().First().InnerText);
            Check("docx: each link a w:hyperlink to a bookmark on its heading",
                  anchors.Count == 2 && anchors.All(a => a != null && marks.ContainsKey(a)) &&
                  marks[anchors[0]!] == "Part 1: The Road" && marks[anchors[1]!] == "Introduction",
                  string.Join(", ", anchors) + " / " + string.Join(", ", marks.Select(m => $"{m.Key}={m.Value}")));
        }
        Check("docx: read back to the same headings", Links(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx))) == expected);

        // RTF: HYPERLINK \l to the bookmark.
        var rtf = Path.Combine(directory, "places.rtf");
        ExportHelper.ExportToRtf(document, rtf, "places");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: HYPERLINK \\l fields to bookmarks on the headings",
              Regex.Matches(rtfText, @"HYPERLINK \\\\l ""_Ref\d""").Count == 2 && Regex.Matches(rtfText, @"\\bkmkstart _Ref\d").Count == 2, "");
        Check("rtf: read back to the same headings", Links(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf))) == expected);

        // Markdown: GitHub's anchors.
        var markdown = MarkdownWriter.Write(document, "places-images").Text;
        Check("markdown: [text](#anchor)", markdown.Contains("[the road](#part-1-the-road)") && markdown.Contains("[the start](#introduction)"));
        Check("markdown: read back to the same headings", Links(SharpWriter.Import.MarkdownImporter.Read(markdown)) == expected);

        // LaTeX: \hyperlink and \hypertarget.
        var tex = Path.Combine(directory, "places.tex");
        LatexWriter.Export(document, tex, "places");
        var texText = File.ReadAllText(tex);
        Check("latex: \\hyperlink to a \\hypertarget before each heading",
              texText.Contains(@"\hyperlink{part-1-the-road}{the road}") && texText.Contains(@"\hypertarget{part-1-the-road}{}") && texText.Contains(@"\hypertarget{introduction}{}"));
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            Check("latex: compiles", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        Check("latex: read back to the same headings", Links(SharpWriter.Import.LatexImporter.Load(tex)) == expected);

        // PDF: a link to the heading's destination.
        var pdfPath = Path.Combine(directory, "places.pdf");
        PdfExporter.Export(document, pdfPath, "places");
        var pdf = SharpWriter.Pdf.PdfFile.Read(File.ReadAllBytes(pdfPath))!;
        var dests = pdf.Objects.Values.Select(o => Regex.Match(o.Body, @"/Subtype\s*/Link\b[\s\S]*/Dest\s*/([\w.-]+)")).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
        Check("pdf: each link goes to its heading's destination", dests.SequenceEqual(new[] { "heading-2", "heading-0" }), string.Join(", ", dests));

        Check(".swdoc: read back the same", Links(DocumentFile.Deserialize(DocumentFile.Serialize(document))) == expected);
    }
}

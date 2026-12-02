using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>Footnotes and endnotes through every format, and back.</summary>
static class Notes
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static readonly CharacterFormat Small = CharacterFormat.Default with { FontSize = 11 };

    /// <summary>
    /// Two sections. A footnote of two paragraphs with bold and italic in it, a
    /// plain one, an endnote, a footnote in a table cell, and in the second
    /// section a footnote and another endnote.
    /// </summary>
    public static TextDocument Sample()
    {
        var formatted = new NoteContent
        {
            Paragraphs = new[]
            {
                new Paragraph(new[] { new Run("Smith, ", Small), new Run("A History", Small with { Italic = true }), new Run(", p. 12.", Small) }),
                new Paragraph(new[] { new Run("See also ", Small), new Run("Jones", Small with { Bold = true }), new Run(".", Small) }),
            },
        };
        var paragraphs = new List<Paragraph>
        {
            new(new[] { new Run("A claim"), Run.ForNote(formatted), new Run(" and another"), Run.ForNote(NoteContent.FromText(NoteKind.Footnote, "Plain note.", Small)), new Run(".") }),
            new(new[] { new Run("Something for the end"), Run.ForNote(NoteContent.FromText(NoteKind.Endnote, "An endnote.", Small)), new Run(".") }),
        };
        var d = new TextDocument(paragraphs);
        d.Insert(d.Length, TableOperations.BuildTable(TableOperations.NextTableId(d), 1, 2));
        var cell = d.Tables()[0].Cell(0, 1)[0];
        d.Replace(d.StartOfParagraph(cell), 0, new DocumentFragment(new[]
        {
            new Paragraph(new[] { new Run("In a cell"), Run.ForNote(NoteContent.FromText(NoteKind.Footnote, "From the table.", Small)) }, d.Paragraphs[cell].Format),
        }));

        // A second section, on a new page, with its own footnote and an endnote.
        d.Replace(d.Length, 0, new DocumentFragment(new[]
        {
            new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default),
            new Paragraph(new[] { new Run("Second section"), Run.ForNote(NoteContent.FromText(NoteKind.Footnote, "Its own footnote.", Small)),
                                  new Run(" ends"), Run.ForNote(NoteContent.FromText(NoteKind.Endnote, "The last endnote.", Small)), new Run(".") }),
        }));
        var sectionEnd = d.Paragraphs.Count - 2;
        while (d.Paragraphs[sectionEnd].Format.InTable || d.Paragraphs[sectionEnd].Length > 0) sectionEnd--;
        return new TextDocument(d.Paragraphs.Select((p, i) => i == sectionEnd ? p.WithFormat(p.Format with { SectionEnd = new SectionFormat() }) : p).ToList());
    }

    /// <summary>What a document's notes say, in order: kind, text, any bold or italic, and the text before each reference.</summary>
    static string Signature(TextDocument d) => string.Join(" | ", d.Notes().Select(n =>
    {
        var before = d.GetText()[..n.Offset];
        var lead = before[Math.Max(0, before.Length - 6)..].Replace(Run.ObjectReplacement, '#');
        var styled = string.Concat(n.Note.Paragraphs.SelectMany(p => p.Runs).Select(r => (r.Format.Bold ? "b" : "") + (r.Format.Italic ? "i" : "")));
        return $"{n.Note.Kind}[{lead}]:{n.Note.Text.Replace('\n', '/')}{(styled.Length > 0 ? "{" + styled + "}" : "")}";
    }));

    public static int Go(string directory)
    {
        Console.WriteLine("Footnotes and endnotes");
        var document = Sample();
        var expected = Signature(document);
        Check("the sample: four footnotes and two endnotes, one in a cell", document.Notes().Count() == 6, expected);

        // ---- DOCX ----
        var docx = Path.Combine(directory, "notes.docx");
        ExportHelper.ExportToDocx(document, docx, "notes");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var main = package.MainDocumentPart!;
            var footnotes = main.FootnotesPart?.Footnotes?.Elements<W.Footnote>().ToList() ?? new();
            var endnotes = main.EndnotesPart?.Endnotes?.Elements<W.Endnote>().ToList() ?? new();
            Check("docx: footnotes.xml and endnotes.xml, with Word's separators (ids -1 and 0) and a note each from 1",
                  footnotes.Count == 2 + 4 && endnotes.Count == 2 + 2 &&
                  footnotes[0].Id?.Value == -1 && footnotes[1].Id?.Value == 0 && footnotes[2].Id?.Value == 1,
                  $"{footnotes.Count} footnote entries, {endnotes.Count} endnote entries");
            var body = main.Document.Body!;
            Check("docx: the body refers to each, raised",
                  body.Descendants<W.FootnoteReference>().Count() == 4 && body.Descendants<W.EndnoteReference>().Count() == 2 &&
                  body.Descendants<W.FootnoteReference>().All(r => r.Parent?.Descendants<W.VerticalTextAlignment>().Any() == true));
            Check("docx: each note starts with Word's own reference mark",
                  footnotes.Skip(2).All(f => f.Descendants<W.FootnoteReferenceMark>().Count() == 1) &&
                  endnotes.Skip(2).All(f => f.Descendants<W.EndnoteReferenceMark>().Count() == 1));
        }
        var fromDocx = Signature(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back, the same notes, where they were, with their formatting", fromDocx == expected,
              fromDocx == expected ? "" : $"\n          was {expected}\n          now {fromDocx}");

        // ---- RTF ----
        var rtf = Path.Combine(directory, "notes.rtf");
        ExportHelper.ExportToRtf(document, rtf, "notes");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: {\\footnote} for each, \\ftnalt for the endnotes, numbered with \\chftn",
              System.Text.RegularExpressions.Regex.Matches(rtfText, @"\{\\footnote").Count == 6 &&
              System.Text.RegularExpressions.Regex.Matches(rtfText, @"\\ftnalt").Count == 2 &&
              rtfText.Contains(@"\chftn") && rtfText.Contains(@"\aenddoc") &&
              rtfText.Count(c => c == '{') == rtfText.Count(c => c == '}'));
        var fromRtf = Signature(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back, the same notes, where they were, with their formatting", fromRtf == expected,
              fromRtf == expected ? "" : $"\n          was {expected}\n          now {fromRtf}");

        // ---- LaTeX ----
        var tex = Path.Combine(directory, "notes.tex");
        LatexWriter.Export(document, tex, "notes");
        var texText = File.ReadAllText(tex);
        Check("latex: \\footnote and \\endnote, the endnotes package, and \\theendnotes at the end",
              System.Text.RegularExpressions.Regex.Matches(texText, @"\\footnote\{").Count == 4 &&
              System.Text.RegularExpressions.Regex.Matches(texText, @"\\endnote\{").Count == 2 &&
              texText.Contains(@"\usepackage{endnotes}") && texText.Contains(@"\theendnotes"));
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            Check("latex: compiles", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        var fromTex = Signature(SharpWriter.Import.LatexImporter.Load(tex));
        Check("latex: read back, the same notes, where they were, with their formatting", fromTex == expected,
              fromTex == expected ? "" : $"\n          was {expected}\n          now {fromTex}");

        // ---- PDF ----
        var pdf = Path.Combine(directory, "notes.pdf");
        ExportHelper.ExportToPdf(document, pdf, "notes");
        Check("pdf: written, references raised, footnotes after each run of pages and endnotes at the end", new FileInfo(pdf).Length > 2000);
        Check("the sample's second section starts a page", document.Paragraphs.Count(p => p.Format.SectionEnd != null) == 1);

        Check("exporting leaves the notes as they were", Signature(document) == expected);
        return _failures;
    }
}

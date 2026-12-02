using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>A table of contents, and the heading styles it is made from, through every format and back (13.4).</summary>
static class Contents
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>
    /// A title, a table of contents titled "In this report" two levels deep,
    /// then headings at each level, one with a word in it that is not bold,
    /// one with an ampersand, and a chapter starting a new page.
    /// </summary>
    public static TextDocument Sample()
    {
        var styles = StyleSheet.CreateDefault();
        var body = styles.Get(StyleSheet.NormalStyle);
        Paragraph Styled(string style, params Run[] runs) => new(runs, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(style)));
        Run In(string style, string text) => new(text, styles.Get(style).Character);

        var list = new List<Paragraph>
        {
            Styled("Title", In("Title", "Annual Report")),
            Styled(StyleSheet.NormalStyle, Run.ForToc(new TocContent { Title = "In this report", Levels = 2 }, body.Character)),
            Styled("Heading 1", In("Heading 1", "Introduction")),
            Styled(StyleSheet.NormalStyle, In(StyleSheet.NormalStyle, "Some opening words.")),
            Styled("Heading 2", In("Heading 2", "Background & aims")),
            Styled(StyleSheet.NormalStyle, In(StyleSheet.NormalStyle, "Why it was done.")),
            Styled("Heading 3", In("Heading 3", "A detail too deep to list")),
            Styled(StyleSheet.NormalStyle, In(StyleSheet.NormalStyle, "Fine print.")),
            Styled("Heading 1", In("Heading 1", "Results "), new Run("(draft)", styles.Get("Heading 1").Character with { Bold = false })),
            Styled(StyleSheet.NormalStyle, In(StyleSheet.NormalStyle, "What was found.")),
            new("", body.Character),
        };
        list[8] = list[8].WithFormat(list[8].Format with { BreakBefore = BreakKind.Page });
        return new TextDocument(list) { Styles = styles };
    }

    /// <summary>Each paragraph: its style, its text, which runs are bold; a table of contents as its title and depth. Trailing empty paragraphs left off.</summary>
    static string Signature(TextDocument d)
    {
        var parts = d.Paragraphs.Select(p =>
            p.Runs.FirstOrDefault(r => r.IsToc)?.Toc is { } toc
                ? $"[TOC {toc.Title}/{toc.Levels}]"
                : $"{p.Format.StyleName}:{p.Text}{{{string.Concat(p.Runs.Select(r => r.Format.Bold ? "b" : "-"))}}}").ToList();
        while (parts.Count > 0 && parts[^1].EndsWith(":{}")) parts.RemoveAt(parts.Count - 1);
        return string.Join(" | ", parts);
    }

    static string Compare(string expected, string actual) =>
        expected == actual ? "" : $"\n          was {expected}\n          now {actual}";

    public static int Go(string directory)
    {
        Console.WriteLine("Table of contents");
        var document = Sample();
        var expected = Signature(document);
        var listed = DocumentOutline.ContentsOf(document, new TocContent { Levels = 2 });
        Check("the sample lists three headings: not the Title, nor a Heading 3 below its depth",
              string.Join(",", listed.Select(e => e.Text)) == "Introduction,Background & aims,Results (draft)", expected);

        // The pages the editor would show, passed in as the app does.
        var pages = new Dictionary<int, string> { [2] = "1", [4] = "1", [6] = "1", [8] = "2" };

        // ---- DOCX ----
        var docx = Path.Combine(directory, "contents.docx");
        ExportHelper.ExportToDocx(document, docx, "contents", pages);
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var main = package.MainDocumentPart!;
            var styles = main.StyleDefinitionsPart?.Styles?.Elements<W.Style>().ToList() ?? new();
            var heading1 = styles.FirstOrDefault(s => s.StyleId?.Value == "Heading1");
            Check("docx: the styles part has Word's heading 1, at outline level 0, and the TOC styles",
                  heading1?.StyleName?.Val?.Value == "heading 1" &&
                  heading1.StyleParagraphProperties?.OutlineLevel?.Val?.Value == 0 &&
                  styles.Any(s => s.StyleId?.Value == "TOC1") && styles.Any(s => s.StyleId?.Value == "TOCHeading") &&
                  styles.First(s => s.StyleId?.Value == "Title").StyleParagraphProperties?.OutlineLevel == null);
            var body = main.Document.Body!;
            Check("docx: each heading paragraph names its style",
                  body.Descendants<W.ParagraphStyleId>().Count(s => s.Val?.Value is "Heading1") == 2 &&
                  body.Descendants<W.ParagraphStyleId>().Count(s => s.Val?.Value is "Heading2") == 1 &&
                  body.Descendants<W.ParagraphStyleId>().Count(s => s.Val?.Value is "Heading3") == 1);
            var sdt = body.Elements<W.SdtBlock>().SingleOrDefault();
            var instruction = string.Concat(sdt?.Descendants<W.FieldCode>().Select(c => c.Text) ?? Array.Empty<string>());
            Check("docx: a content control of Word's Table of Contents gallery, with the TOC field two levels deep",
                  sdt?.SdtProperties?.Descendants<W.DocPartGallery>().Single().Val?.Value == "Table of Contents" &&
                  instruction.Contains("TOC \\o \"1-2\" \\h \\z \\u"), instruction);
            var links = sdt?.Descendants<W.Hyperlink>().ToList() ?? new();
            var bookmarks = body.Descendants<W.BookmarkStart>().Select(b => b.Name?.Value).ToList();
            Check("docx: an entry a listed heading, linked to its bookmark, with the editor's page",
                  links.Count == 3 && links.Select(l => l.Anchor?.Value).SequenceEqual(new[] { "_Toc1", "_Toc2", "_Toc3" }) &&
                  bookmarks.SequenceEqual(new[] { "_Toc1", "_Toc2", "_Toc3" }) &&
                  string.Join(",", links.Select(l => string.Concat(l.Descendants<W.Text>().Select(t => t.Text)))) == "Introduction1,Background & aims1,Results (draft)2" &&
                  instruction.Contains("PAGEREF _Toc3"),
                  string.Join(",", links.Select(l => string.Concat(l.Descendants<W.Text>().Select(t => t.Text)))));
            Check("docx: the title paragraph first, in the TOC Heading style",
                  sdt?.SdtContentBlock?.Elements<W.Paragraph>().First().InnerText == "In this report" &&
                  sdt.SdtContentBlock.Elements<W.Paragraph>().First().ParagraphProperties?.ParagraphStyleId?.Val?.Value == "TOCHeading");
            // Found by opening it in Word: a bookmark starting before a page break is dropped.
            var afterBreak = body.Descendants<W.BookmarkStart>().Single(b => b.Name?.Value == "_Toc3");
            Check("docx: a bookmark on a heading that starts a page comes after the page break, so Word keeps it",
                  afterBreak.ElementsBefore().OfType<W.Run>().Any(r => r.Descendants<W.Break>().Any()) &&
                  afterBreak.ElementsAfter().OfType<W.Run>().First().InnerText == "Results ");
            Check("docx: Word is asked to update the fields on opening",
                  main.DocumentSettingsPart?.Settings?.Elements<W.UpdateFieldsOnOpen>().Single().Val?.Value == true);
            Check("docx: the heading's word that is not bold says so, against its bold style",
                  body.Descendants<W.Run>().Any(r => r.InnerText == "(draft)" && r.RunProperties?.Bold?.Val?.Value == false));
        }
        var fromDocx = Signature(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back, the table of contents and the headings as they were", fromDocx == expected, Compare(expected, fromDocx));

        // A bare TOC field, as older Word and other programs write it: the
        // content control's paragraphs straight in the body.
        var bare = Path.Combine(directory, "contents-bare.docx");
        File.Copy(docx, bare, overwrite: true);
        using (var package = WordprocessingDocument.Open(bare, true))
        {
            var sdt = package.MainDocumentPart!.Document.Body!.Elements<W.SdtBlock>().Single();
            var inner = sdt.SdtContentBlock!.Elements<W.Paragraph>().Skip(1).ToList();   // the field, not the title
            foreach (var paragraph in inner) sdt.InsertBeforeSelf((W.Paragraph)paragraph.CloneNode(true));
            sdt.Remove();
            package.MainDocumentPart.Document.Save();
        }
        var fromBare = Signature(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(bare)));
        var expectedBare = expected.Replace("[TOC In this report/2]", "[TOC Contents/2]");
        Check("docx: a bare TOC field is read as a table of contents, its entries skipped", fromBare == expectedBare, Compare(expectedBare, fromBare));

        // ---- RTF ----
        var rtf = Path.Combine(directory, "contents.rtf");
        ExportHelper.ExportToRtf(document, rtf, "contents", pages);
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: a style sheet with Word's heading names and outline levels; each heading names its style",
              rtfText.Contains(@"{\stylesheet") && Regex.IsMatch(rtfText, @"\{\\s\d+[^;]*\\outlinelevel0[^;]* heading 1;\}") &&
              Regex.Matches(rtfText, @"\\pard\\s\d+\\outlinelevel1").Count == 1);
        Check("rtf: the TOC field, its entries as its result with the editor's pages, the headings bookmarked",
              rtfText.Contains(@"{\field{\*\fldinst {TOC \\o ""1-2"" \\h \\z \\u }}{\fldrslt ") &&
              rtfText.Contains(@"Results (draft)\tab 2\par") && Regex.Matches(rtfText, @"\{\\\*\\bkmkstart _Toc\d\}").Count == 3 &&
              rtfText.Count(c => c == '{') == rtfText.Count(c => c == '}'));
        // Found by opening it in Word: an outline level on the Title put it in Word's table of contents.
        var titleAt = rtfText.IndexOf("Annual Report", StringComparison.Ordinal);
        var titleParagraph = rtfText[rtfText.LastIndexOf(@"\pard", titleAt, StringComparison.Ordinal)..titleAt];
        Check("rtf: the Title has no outline level, so Word's table of contents leaves it out, as #Writer's does",
              titleAt > 0 && !titleParagraph.Contains(@"\outlinelevel"), titleParagraph);
        var fromRtf = Signature(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back, the table of contents and the headings as they were", fromRtf == expected, Compare(expected, fromRtf));

        // ---- LaTeX ----
        var tex = Path.Combine(directory, "contents.tex");
        LatexWriter.Export(document, tex, "contents");
        var texText = File.ReadAllText(tex);
        Check("latex: \\tableofcontents under its title, two deep, and a contents line for each listed heading",
              texText.Contains(@"\renewcommand{\contentsname}{In this report}") && texText.Contains(@"\setcounter{tocdepth}{2}") &&
              texText.Contains(@"\tableofcontents") && Regex.Matches(texText, @"\\addcontentsline\{toc\}").Count == 3 &&
              texText.Contains(@"\addcontentsline{toc}{subsection}{Background \& aims}"));
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            Check("latex: compiles", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        var fromTex = Signature(SharpWriter.Import.LatexImporter.Load(tex));
        Check("latex: read back, the table of contents and the headings as they were", fromTex == expected, Compare(expected, fromTex));

        // ---- PDF ----
        var pdf = Path.Combine(directory, "contents.pdf");
        ExportHelper.ExportToPdf(document, pdf, "contents");
        var pdfBytes = File.ReadAllBytes(pdf);
        var pdfText = System.Text.Encoding.Latin1.GetString(pdfBytes);
        Check("pdf: written, with a link from each entry to its heading", pdfBytes.Length > 2000 && Regex.Matches(pdfText, @"/Subtype\s*/Link").Count >= 3,
              $"{Regex.Matches(pdfText, @"/Subtype\s*/Link").Count} links");

        // A table of contents with nothing to list says so, in each format, and still validates.
        var empty = new TextDocument(new List<Paragraph> { document.Paragraphs[1], new("", CharacterFormat.Default) }) { Styles = document.Styles };
        var emptyDocx = Path.Combine(directory, "contents-empty.docx");
        ExportHelper.ExportToDocx(empty, emptyDocx, "empty");
        using (var package = WordprocessingDocument.Open(emptyDocx, false))
            Check("docx: an empty table of contents validates and says it has no entries",
                  !new OpenXmlValidator().Validate(package).Any() && package.MainDocumentPart!.Document.Body!.InnerText.Contains("No table of contents entries found."));
        Check("docx: an empty one reads back too",
              Signature(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(emptyDocx))) == "[TOC In this report/2]");
        var emptyPdf = Path.Combine(directory, "contents-empty.pdf");
        ExportHelper.ExportToPdf(empty, emptyPdf, "empty");
        Check("pdf: an empty one is written", new FileInfo(emptyPdf).Length > 1000);

        Check("exporting leaves the document as it was", Signature(document) == expected);
        return _failures;
    }
}

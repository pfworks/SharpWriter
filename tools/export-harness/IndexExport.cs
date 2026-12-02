using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// The index (45): XE marks and the INDEX field through #Writer's DOCX and RTF
/// and back, the entries with the editor's page numbers, two columns as Word
/// sets them (section breaks inside the field) and read back as one section;
/// the DOCX valid. The same files go to Word.
/// </summary>
static class IndexExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>Word's own example (FEATURES.md, Phase 45), in a section numbered from 5 with a header, and the index after.</summary>
    public static TextDocument Sample(IndexContent index)
    {
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 });
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        Run M(string entry, string? see = null) => Run.ForIndexMark(new IndexMarkContent(entry, see), body);
        Run T(string text) => new(text, body);
        var document = new TextDocument(new[]
        {
            new Paragraph(new[] { T("Apples"), M("Apples"), T(" grow"), M("Apples:Green"), T(" on trees.") }),
            new Paragraph(new[] { T("Pears"), M("Pears", "See Fruit"), M("Apples"), T(" are like apples.") }),
            new Paragraph(new[] { T("Carrots"), M("Carrots"), T(" grow underground.") }, ParagraphFormat.Default with { BreakBefore = BreakKind.Page }),
            new Paragraph(new[] { T("Zucchini"), M("zucchini"), T(" and 3D"), M("3D printing"), T(" printing.") }),
            new Paragraph(new[] { Run.ForIndex(index, body) }),
            new Paragraph(new[] { T("After the index.") }),
        }) { Styles = sheet };
        document.FinalSection = document.FinalSection with
        {
            PageNumberStart = 5,
            Header = new PageFurniture { Left = "Garden notes" },
        };
        return document;
    }

    static string Looks(TextDocument d) =>
        string.Join(" ", d.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsIndexMark).Select(r => r.IndexMark!.Entry + (r.IndexMark.See is { } s ? "/" + s : ""))) +
        " || " + string.Join(",", d.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsIndex).Select(r => r.Index!.FieldInstruction)) +
        $" || {d.Sections().Count} section(s), from {d.FinalSection.PageNumberStart}, header {d.FinalSection.Header.Left}" +
        " || " + string.Join("/", d.Paragraphs.Where(p => !p.Runs.Any(r => r.IsObject) || p.Runs.Any(r => !r.IsObject)).Select(p => string.Concat(p.Runs.Where(r => !r.IsObject).Select(r => r.Text))));

    public static int Go(string directory)
    {
        Console.WriteLine("Index marks and the index (45)");
        foreach (var (name, index) in new[] { ("index", new IndexContent()), ("index-fancy", new IndexContent { Columns = 1, LetterHeadings = true, RightAlign = true }) })
        {
            var document = Sample(index);
            var expected = Looks(document);

            // The editor's pages for the marks: numbered from 5, Carrots on 6.
            var editor = new DocumentEditor { Document = document };
            editor.PrepareForPrint(PageSetup.PointsPerInch);
            var pages = editor.IndexPageNumbers;
            var shown = string.Join(" | ", editor.IndexRowsLaid().Select(r => string.Join(" ", r.Lines)));

            var docx = Path.Combine(directory, name + ".docx");
            ExportHelper.ExportToDocx(document, docx, name, editor.HeadingPageNumbers, pages);
            using (var package = WordprocessingDocument.Open(docx, false))
            {
                var errors = new OpenXmlValidator().Validate(package).ToList();
                Check($"{name}.docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
                var bodyXml = package.MainDocumentPart!.Document.Body!;
                var codes = bodyXml.Descendants<W.FieldCode>().Select(c => c.Text.Trim()).ToList();
                Check($"{name}.docx: seven XE fields and the INDEX field", codes.Count(c => c.StartsWith("XE ")) == 7 && codes.Count(c => c.StartsWith("INDEX")) == 1,
                      string.Join("; ", codes.Where(c => c.StartsWith("INDEX"))));
                var entries = bodyXml.Elements<W.Paragraph>().Where(p => p.ParagraphProperties?.ParagraphStyleId?.Val?.Value?.StartsWith("Index") == true)
                    .Select(p => string.Concat(p.Descendants().Select(e => e is W.Text t ? t.Text : e is W.TabChar ? "\t" : ""))).ToList();
                var editorLines = editor.IndexRowsLaid().Select(r => r.Lines[0]).ToList();
                Check($"{name}.docx: the entries as the editor shows them, its pages", entries.SequenceEqual(editorLines), string.Join(" | ", entries));
                var sections = bodyXml.Descendants<W.SectionProperties>().ToList();
                if (index.Columns > 1)
                    Check($"{name}.docx: two columns as Word sets them: three sections, the index's continuous in two, the last continuous with no header of its own",
                          sections.Count == 3 && sections[1].GetFirstChild<W.Columns>()?.ColumnCount?.Value == 2 &&
                          sections[1].GetFirstChild<W.SectionType>()?.Val?.InnerText == "continuous" &&
                          sections[2].GetFirstChild<W.SectionType>()?.Val?.InnerText == "continuous" && !sections[2].Elements<W.HeaderReference>().Any() &&
                          sections[0].GetFirstChild<W.PageNumberType>()?.Start?.Value == 5 && sections[2].GetFirstChild<W.PageNumberType>()?.Start == null,
                          $"{sections.Count} sections");
                else Check($"{name}.docx: one column: no section breaks of its own", sections.Count == 1);
            }
            var fromDocx = Looks(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
            Check($"{name}.docx: read back, marks, index and one section", fromDocx == expected, fromDocx == expected ? shown : $"\n      wrote {expected}\n      read  {fromDocx}");

            var rtf = Path.Combine(directory, name + ".rtf");
            ExportHelper.ExportToRtf(document, rtf, name, editor.HeadingPageNumbers, pages);
            var rtfText = File.ReadAllText(rtf);
            Check($"{name}.rtf: Word's \\xe marks", rtfText.Contains(@"{\xe {Apples\:Green}}") && rtfText.Contains(@"{\xe {Pears}{\txe See Fruit}}"));
            var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
            Check($"{name}.rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

            var pdf = Path.Combine(directory, name + ".pdf");
            PdfExporter.Export(document, pdf, name);
            Check($"{name}.pdf: written", File.Exists(pdf) && new FileInfo(pdf).Length > 1000);
        }
        return _failures;
    }
}

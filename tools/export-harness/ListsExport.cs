using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Multilevel lists (46.5): every kind of list through #Writer's DOCX and
/// back, the markers the same; the DOCX valid. The same file goes to Word,
/// which must number every paragraph as #Writer does.
/// </summary>
static class ListsExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>The sample, built through the editor as a user would: one of each kind of list.</summary>
    public static TextDocument Sample()
    {
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 });
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        Paragraph P(string text, string style = StyleSheet.NormalStyle) =>
            new(new[] { new Run(text, sheet.Get(style).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, sheet.Get(style)));
        var texts = new[]
        {
            P("Plans", "Heading 1"), P("Dig"), P("Sow"), P("Water"), P("Some words between."), P("Weed"),       // 0-5: plain, then plain again
            P("Terms", "Heading 1"), P("Scope"), P("Parties"), P("Notices"), P("Term"), P("Fees"), P("Law"),   // 6-12: legal, a restart, a set value
            P("Articles", "Heading 2"), P("Definitions"), P("Interpretation"),                                   // 13-15
            P("Clauses", "Heading 2"), P("First clause"), P("Second clause"), P("Between clauses."), P("Third clause"),   // 16-20: a list style twice
            P("Bullets", "Heading 2"), P("Arrow"), P("Square"),                                                  // 21-23: a symbol bullet, and Word's
        };
        var editor = new DocumentEditor { Document = new TextDocument(texts) { Styles = sheet } };
        void Select(int first, int last) => editor.SetSelection(editor.Document.StartOfParagraph(first), editor.Document.StartOfParagraph(last) + editor.Document.Paragraphs[last].Length);
        void Caret(int at) => editor.SetSelection(editor.Document.StartOfParagraph(at), editor.Document.StartOfParagraph(at));

        Select(1, 3); editor.SetListKind(ListKind.Number);
        Select(5, 5); editor.SetListKind(ListKind.Number);
        Select(7, 12); editor.ApplyListDefinition(ListLibrary.Legal);
        Caret(8); editor.ChangeListLevel(+1);
        Caret(9); editor.ChangeListLevel(+2);
        Caret(10); editor.SetListNumber();     // restart: 1. again
        Caret(12); editor.SetListNumber(5);    // set value: 5.
        Select(14, 15); editor.ApplyListDefinition(ListLibrary.Articles);
        Caret(15); editor.ChangeListLevel(+1);
        var clauses = ListLibrary.Outline with { Name = "Clauses", Levels = ListLibrary.Outline.Levels.Select((l, i) => i == 0 ? l with { Pattern = "Clause %1." } : l).ToList() };
        Select(17, 18); editor.ApplyListDefinition(clauses);
        Select(20, 20); editor.ApplyListDefinition(editor.ListStyles.Single());
        var arrows = ListLibrary.WordBullets with { Levels = ListLibrary.WordBullets.Levels.Select((l, i) => i == 0 ? l with { Pattern = "", Font = "Wingdings" } : l).ToList() };
        Select(22, 22); editor.ApplyListDefinition(arrows);
        Select(23, 23); editor.ApplyListDefinition(ListLibrary.WordBullets);
        Caret(0); editor.ApplyListDefinition(ListLibrary.NumberedHeadings);
        return editor.Document;
    }

    /// <summary>The markers, paragraph by paragraph, as the editor shows them; "-" for none.</summary>
    public static IReadOnlyList<string> Markers(TextDocument d) => d.ListMarkers().Select(m => m.Length == 0 ? "-" : m).ToList();

    public static int Go(string directory)
    {
        Console.WriteLine("Multilevel lists (46.5)");
        var document = Sample();
        var expected = Markers(document);
        Check("the sample numbers as meant", string.Join(" ", expected) ==
              "1 1. 2. 3. - 1. 2 1. 1.1. 1.1.1. 1. 2. 5. 2.1 Article I. Section 1.01 2.2 Clause 1. Clause 2. - Clause 1. 2.3  •",
              string.Join(" ", expected));

        var docx = Path.Combine(directory, "lists.docx");
        ExportHelper.ExportToDocx(document, docx, "lists");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var numbering = package.MainDocumentPart!.NumberingDefinitionsPart?.Numbering;
            Check("docx: a numbering style for the list style, linked from its lists", numbering != null &&
                  numbering.Elements<DocumentFormat.OpenXml.Wordprocessing.AbstractNum>().Count(a => a.GetFirstChild<DocumentFormat.OpenXml.Wordprocessing.NumberingStyleLink>() != null) == 2);
            var heading = package.MainDocumentPart.StyleDefinitionsPart!.Styles!.Elements<DocumentFormat.OpenXml.Wordprocessing.Style>().First(s => s.StyleId == "Heading2");
            Check("docx: Heading 2's style carries the heading list", heading.StyleParagraphProperties?.NumberingProperties?.NumberingLevelReference?.Val?.Value == 1);
        }
        var back = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
        var read = Markers(back);
        Check("docx: read back, every marker the same", read.SequenceEqual(expected), read.SequenceEqual(expected) ? "" : $"\n      wrote {string.Join(" ", expected)}\n      read  {string.Join(" ", read)}");
        Check("docx: read back, the list style by its name, the headings' list on their styles",
              back.Styles.Lists.Any(l => ListLibrary.IsListStyle(l) && l.Name == "Clauses") && back.Styles.Get("Heading 1").Paragraph.ListFromStyle);

        var rtf = Path.Combine(directory, "lists.rtf");
        ExportHelper.ExportToRtf(document, rtf, "lists");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: Word's list tables, a restart's start overridden", rtfText.Contains(@"{\*\listtable") && rtfText.Contains(@"{\*\listoverridetable") &&
              rtfText.Contains(@"\listoverridestartat\levelstartat5") && rtfText.Contains(@"{\listname Clauses;}"));
        var fromRtf = SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf));
        var rtfRead = Markers(fromRtf);
        Check("rtf: read back, every marker the same", rtfRead.SequenceEqual(expected), rtfRead.SequenceEqual(expected) ? "" : $"\n      wrote {string.Join(" ", expected)}\n      read  {string.Join(" ", rtfRead)}");
        Check("rtf: read back, the list style by its name, the headings' list on their styles",
              fromRtf.Styles.Lists.Any(l => ListLibrary.IsListStyle(l) && l.Name == "Clauses") && fromRtf.Styles.Get("Heading 1").Paragraph.ListFromStyle);

        var markdown = MarkdownWriter.Write(document, "lists-images").Text;
        Check("markdown: numbered headings as headings with their numbers; Word's legal numbers as words", markdown.Contains("# 1 Plans") && markdown.Contains("- 1.1. Parties"),
              string.Join(" / ", markdown.Split('\n').Where(l => l.Contains("Plans") || l.Contains("Parties"))));
        var tex = Path.Combine(directory, "lists.tex");
        LatexWriter.Export(document, tex, "lists");
        var texText = File.ReadAllText(tex);
        Check("latex: each item of a list its marker, each numbered heading its number", texText.Contains(@"\item[1.1.1.] ") && texText.Contains(@"\item[Clause 2.] ") && texText.Contains(@"\section*{2\quad "),
              "");
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            Check("latex: compiles", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        return _failures;
    }
}

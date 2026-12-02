using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Version history (38) belongs to .swdoc only, the user's choice: a document
/// with versions writes its current text to every other format, and none of
/// its history.
/// </summary>
static class History
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Version history stays in .swdoc (38)");
        var document = new TextDocument(new[] { new Paragraph("An early line that was later cut.") });
        DocumentHistory.Record(document, "A. Gardener", "first draft", new DateTime(2026, 11, 1, 9, 0, 0));
        document.Replace(0, document.Length, new DocumentFragment(new[] { new Paragraph("The text as it is now.") }));
        DocumentHistory.Record(document, "A. Gardener", "", new DateTime(2026, 11, 2, 9, 0, 0));

        var docx = Path.Combine(directory, "history.docx");
        ExportHelper.ExportToDocx(document, docx, "history");
        var fromDocx = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
        Check("docx: the current text, no history", fromDocx.GetText().Contains("as it is now") && fromDocx.History.Count == 0 &&
              !fromDocx.GetText().Contains("later cut"));

        var rtf = Path.Combine(directory, "history.rtf");
        ExportHelper.ExportToRtf(document, rtf, "history");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: the current text, no history", rtfText.Contains("as it is now") && !rtfText.Contains("later cut") && !rtfText.Contains("first draft"));

        var markdown = MarkdownWriter.Write(document, "history-images").Text;
        Check("markdown: the current text, no history", markdown.Contains("as it is now") && !markdown.Contains("later cut"));

        var swdoc = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Check(".swdoc: both versions", swdoc.History.Count == 2 && DocumentHistory.Open(swdoc, swdoc.History[0], "history").GetText().Contains("later cut"));
        return _failures;
    }
}

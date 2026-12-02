using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>Mail merge fields as Word's own, through DOCX and RTF and back (Phase 22).</summary>
static class MergeFields
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Mail merge fields (22)");
        var document = TextDocument.FromText("Dear «FirstName», of «Home Town»: «Bonjour».");
        document.MapCharacterFormat(5, 11, f => f with { Bold = true });
        document.MailMerge = new MailMergeSettings { DataSource = "people.csv", Fields = new[] { "FirstName", "Home Town", "Amount" } };
        const string Text = "Dear «FirstName», of «Home Town»: «Bonjour».";

        // DOCX
        var docx = Path.Combine(directory, "merge.docx");
        ExportHelper.ExportToDocx(document, docx, "merge");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => e.Description)));
            var fields = package.MainDocumentPart!.Document.Body!.Descendants<W.SimpleField>().ToList();
            Check("docx: the list's names as MERGEFIELDs (a spaced one quoted), «Bonjour» left as text, the field's run bold",
                  fields.Select(f => f.Instruction!.Value).SequenceEqual(new[] { " MERGEFIELD FirstName ", " MERGEFIELD \"Home Town\" " }) &&
                  fields[0].Descendants<W.Text>().Single().Text == "«FirstName»" && fields[0].Descendants<W.Bold>().Any() &&
                  package.MainDocumentPart.Document.Body.InnerText.Contains("«Bonjour»"),
                  string.Join(" | ", fields.Select(f => f.Instruction?.Value)));
        }
        var fromDocx = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
        Check("docx: read back the same text, its fields the document's", fromDocx.GetText() == Text && fromDocx.CharacterFormatAt(6).Bold &&
              fromDocx.MailMerge?.Fields.SequenceEqual(new[] { "FirstName", "Home Town" }) == true,
              $"{fromDocx.GetText()} / {string.Join(",", fromDocx.MailMerge?.Fields ?? Array.Empty<string>())}");

        // As Word leaves a field after previewing a recipient: a complex field whose result is a value.
        var previewed = Path.Combine(directory, "merge-previewed.docx");
        using (var package = WordprocessingDocument.Create(previewed, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            main.Document = new W.Document(new W.Body(new W.Paragraph(
                new W.Run(new W.Text("Dear ") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve }),
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }),
                new W.Run(new W.FieldCode(" MERGEFIELD  FirstName \\* MERGEFORMAT ") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve }),
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }),
                new W.Run(new W.Text("Ada")),
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End }),
                new W.Run(new W.Text(",")),
                new W.SimpleField(new W.Run(new W.Text("London"))) { Instruction = " MERGEFIELD Town " })));
        }
        var fromWord = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(previewed));
        Check("docx as Word previewed it: each MERGEFIELD read as «Name», not the value it showed",
              fromWord.GetText() == "Dear «FirstName»,«Town»" && fromWord.MailMerge?.Fields.SequenceEqual(new[] { "FirstName", "Town" }) == true,
              fromWord.GetText());

        // RTF
        var rtf = Path.Combine(directory, "merge.rtf");
        ExportHelper.ExportToRtf(document, rtf, "merge");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: \\field with MERGEFIELD and «Name» as its result, quoted when spaced; «Bonjour» as text",
              rtfText.Contains(@"{\field{\*\fldinst  MERGEFIELD FirstName }{\fldrslt \u171?FirstName\u187?}}") &&
              rtfText.Contains(@"MERGEFIELD ""Home Town""") && !rtfText.Contains("MERGEFIELD Bonjour"));
        var fromRtf = SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf));
        Check("rtf: read back the same text, bold kept, its fields the document's", fromRtf.GetText() == Text && fromRtf.CharacterFormatAt(6).Bold &&
              fromRtf.MailMerge?.Fields.SequenceEqual(new[] { "FirstName", "Home Town" }) == true, fromRtf.GetText());

        // Without a list, guillemets are text everywhere.
        var plain = TextDocument.FromText("«FirstName»");
        var plainDocx = Path.Combine(directory, "merge-none.docx");   // a file of its own, so merge.docx stays for Word to check
        ExportHelper.ExportToDocx(plain, plainDocx, "plain");
        using (var package = WordprocessingDocument.Open(plainDocx, false))
            Check("no list: no fields written", !package.MainDocumentPart!.Document.Body!.Descendants<W.SimpleField>().Any());
        return _failures;
    }
}

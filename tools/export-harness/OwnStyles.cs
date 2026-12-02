using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Styles of your own (42): a body style and a heading style the user made,
/// and Heading 4 to 6, through #Writer's DOCX and RTF and back, by name, with
/// their lettering, and the heading by its outline level. The same file goes
/// to Word at the phase's end.
/// </summary>
static class OwnStyles
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static TextDocument Sample()
    {
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 11 });
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        var callout = new ParagraphStyle
        {
            Name = "Callout",
            Character = body with { Italic = true, Foreground = "#1F5FA8" },
            Paragraph = ParagraphFormat.Default with { IndentLeft = 36, SpaceAfter = 8, Box = new ParagraphBox { Edges = BoxEdges.Left, BorderWidth = 2.25, Border = "#1F5FA8" } },
            NextStyle = StyleSheet.NormalStyle,
        };
        var part = new ParagraphStyle
        {
            Name = "Part Heading",
            Character = body with { FontFamily = "Segoe UI", FontSize = 22, Bold = true, SmallCaps = true },
            Paragraph = ParagraphFormat.Default with { SpaceBefore = 18, SpaceAfter = 10, Alignment = ParagraphAlignment.Center, KeepWithNext = true },
            OutlineLevel = 1,
            NextStyle = "Callout",
        };
        sheet = sheet.With(callout).With(part);
        Paragraph P(string text, string style) => new(new[] { new Run(text, sheet.Get(style).Character) }, sheet.Get(style).Paragraph with { StyleName = style });
        return new TextDocument(new[]
        {
            P("Part One", "Part Heading"),
            P("A callout, in a style of its own.", "Callout"),
            P("Four", "Heading 4"),
            P("Five", "Heading 5"),
            P("Six", "Heading 6"),
            P("Body text.", StyleSheet.NormalStyle),
        }) { Styles = sheet };
    }

    static string Looks(TextDocument d) => string.Join(" | ", d.Paragraphs.Where(p => p.Text.Length > 0).Select(p =>
        $"{p.Text}: {p.Format.StyleName} L{DocumentOutline.LevelOf(d, p)}" +
        (d.Styles.Contains(p.Format.StyleName) ? $" {(d.Styles.Get(p.Format.StyleName).Character.Italic ? "i" : "")}{(d.Styles.Get(p.Format.StyleName).Character.SmallCaps ? "sc" : "")}" : " ?")));

    public static int Go(string directory)
    {
        Console.WriteLine("Styles of your own (42)");
        var document = Sample();
        var expected = Looks(document);

        var docx = Path.Combine(directory, "styles.docx");
        ExportHelper.ExportToDocx(document, docx, "styles");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
        }
        var back = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
        var fromDocx = Looks(back);
        Check("docx: each style back by its name, its level and its lettering", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");
        Check("docx: the heading style's next style is kept", back.Styles.Get("Part Heading").NextStyle == "Callout", back.Styles.Get("Part Heading").NextStyle ?? "none");

        var rtf = Path.Combine(directory, "styles.rtf");
        ExportHelper.ExportToRtf(document, rtf, "styles");
        var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        // RTF's styles come back by name and look; an outline level of a style of one's own is DOCX's alone.
        var expectedRtf = expected.Replace("Part One: Part Heading L1", "Part One: Part Heading L0");
        Check("rtf: each style back by its name and its lettering", fromRtf == expectedRtf, fromRtf == expectedRtf ? "" : $"\n      wrote {expectedRtf}\n      read  {fromRtf}");
        return _failures;
    }
}

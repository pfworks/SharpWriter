using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>An adventure (14.1): its styles, its boxes, and that it is one, through every format and back.</summary>
static class Adventure
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>A new adventure's skeleton, with a second read-aloud paragraph, a sidebar under its heading, and a DM note.</summary>
    public static TextDocument Sample()
    {
        var document = AdventureSystem.Dnd5e.NewDocument(PageSetup.Default);
        var styles = document.Styles;
        Paragraph P(string style, string text) =>
            new(new List<Run> { new(text, styles.Get(style).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(style)));

        var paragraphs = document.Paragraphs.Take(document.Paragraphs.Count - 1).ToList();
        paragraphs.AddRange(new[]
        {
            P(AdventureStyles.ReadAloud, "The door creaks open on a hall of dust."),
            P(AdventureStyles.ReadAloud, "Something moves in the dark beyond."),
            P(StyleSheet.NormalStyle, "Treasure: 40 gp in a rotted pouch."),
            P(AdventureStyles.SidebarHeading, "Variant: Total Darkness"),
            P(AdventureStyles.Sidebar, "If the party carries no light, the hall is heavily obscured."),
            P(AdventureStyles.DmNote, "Keep the pace brisk here; the real danger is below."),
            new(new List<Run>(), StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(StyleSheet.NormalStyle))),
        });
        return new TextDocument(paragraphs) { Styles = styles, Adventure = document.Adventure, FinalSection = document.FinalSection };
    }

    /// <summary>Each paragraph's style, text and box (its fill and edges); the adventure's system first. Trailing empty paragraphs left off.</summary>
    static string Signature(TextDocument d)
    {
        var parts = d.Paragraphs.Select(p =>
            $"{p.Format.StyleName}:{p.Text}" + (p.Format.Box is { } b ? $"[{b.Fill}/{b.Edges}/{b.Border}/{b.BorderWidth}]" : "")).ToList();
        while (parts.Count > 0 && parts[^1].EndsWith(":")) parts.RemoveAt(parts.Count - 1);
        return (d.Adventure?.System ?? "ordinary") + " || " + string.Join(" | ", parts);
    }

    static string Compare(string expected, string actual) =>
        expected == actual ? "" : $"\n          was {expected}\n          now {actual}";

    public static int Go(string directory)
    {
        Console.WriteLine("Adventure documents and boxes");
        var document = Sample();
        var expected = Signature(document);
        Check("the sample: an adventure with read-aloud text, a sidebar and a DM note", expected.StartsWith(AdventureSystem.Dnd5e.Id) &&
              document.Paragraphs.Count(p => p.Format.Box != null) == 6, expected);

        // ---- DOCX ----
        var docx = Path.Combine(directory, "adventure.docx");
        ExportHelper.ExportToDocx(document, docx, "adventure");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var main = package.MainDocumentPart!;
            var variable = main.DocumentSettingsPart?.Settings?.Descendants<W.DocumentVariable>().SingleOrDefault();
            Check("docx: the adventure's system as a document variable", variable?.Name?.Value == AdventureSettings.DocumentVariable && variable.Val?.Value == AdventureSystem.Dnd5e.Id);
            var readAloud = main.Document.Body!.Elements<W.Paragraph>().Where(p => p.ParagraphProperties?.ParagraphStyleId?.Val?.Value == "Read-Aloud").ToList();
            Check("docx: read-aloud text is shaded, with a rule down its left only, as Word joins neighbours",
                  readAloud.Count == 3 && readAloud.All(p => p.ParagraphProperties!.ParagraphBorders is { LeftBorder: not null, TopBorder: null } &&
                                                             p.ParagraphProperties.Shading?.Fill?.Value == "EEE5CE"));
            var sidebarStyle = main.StyleDefinitionsPart?.Styles?.Elements<W.Style>().FirstOrDefault(s => s.StyleId?.Value == "Sidebar");
            Check("docx: the Sidebar style itself is shaded and ruled above and below",
                  sidebarStyle?.StyleParagraphProperties?.ParagraphBorders is { TopBorder: not null, BottomBorder: not null, LeftBorder: null } &&
                  sidebarStyle.StyleParagraphProperties.Shading?.Fill?.Value == "E0E5C1");
        }
        var fromDocx = Signature(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back, an adventure again, every style and box as it was", fromDocx == expected, Compare(expected, fromDocx));

        // ---- RTF ----
        var rtf = Path.Combine(directory, "adventure.rtf");
        ExportHelper.ExportToRtf(document, rtf, "adventure");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: the system as a document variable; boxes as paragraph borders and shading; braces balance",
              rtfText.Contains(@"{\*\docvar {" + AdventureSettings.DocumentVariable + "}{" + AdventureSystem.Dnd5e.Id + "}}") &&
              Regex.IsMatch(rtfText, @"\\brdrl\\brdrs\\brdrw\d+\\brsp\d+\\brdrcf\d+\\cbpat\d+") &&
              rtfText.Count(c => c == '{') == rtfText.Count(c => c == '}'));
        var fromRtf = Signature(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back, an adventure again, every style and box as it was", fromRtf == expected, Compare(expected, fromRtf));

        // ---- LaTeX ----
        var tex = Path.Combine(directory, "adventure.tex");
        LatexWriter.Export(document, tex, "adventure");
        var texText = File.ReadAllText(tex);
        Check("latex: boxes as tcolorboxes, one for each run of paragraphs sharing a box; styles marked; the adventure named",
              Regex.Matches(texText, @"\\begin\{tcolorbox\}").Count == 4 && texText.Contains(@"\swstyle{Read-Aloud}") &&
              texText.Contains(@"\providecommand{\swadventure}{" + AdventureSystem.Dnd5e.Id + "}"),
              $"{Regex.Matches(texText, @"\\begin\{tcolorbox\}").Count} boxes");
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            Check("latex: compiles", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        var fromTex = Signature(SharpWriter.Import.LatexImporter.Load(tex));
        Check("latex: read back, an adventure again, every style and box as it was", fromTex == expected, Compare(expected, fromTex));

        // ---- PDF ----
        var pdf = Path.Combine(directory, "adventure.pdf");
        ExportHelper.ExportToPdf(document, pdf, "adventure");
        Check("pdf: written", new FileInfo(pdf).Length > 2000, pdf);

        // ---- an ordinary document says nothing of adventures ----
        var plain = new TextDocument(new[] { new Paragraph("Just text.", CharacterFormat.Default) });
        var plainDocx = Path.Combine(directory, "adventure-plain.docx");
        ExportHelper.ExportToDocx(plain, plainDocx, "plain");
        using (var package = WordprocessingDocument.Open(plainDocx, false))
            Check("docx: an ordinary document has no adventure variable", !package.MainDocumentPart!.DocumentSettingsPart?.Settings?.Descendants<W.DocumentVariable>().Any() ?? true);
        Check("and reads back ordinary", SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(plainDocx)).Adventure == null);

        Check("exporting leaves the document as it was", Signature(document) == expected);
        return _failures;
    }
}

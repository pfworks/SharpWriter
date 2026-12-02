using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>Stat blocks (14.2) through every format and back.</summary>
static class StatBlocks
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>A legendary creature with everything filled in, saves, a minus and characters the formats must escape.</summary>
    public static StatBlockContent Dragon => new()
    {
        Name = "Young Bog Dragon", Size = "Large", Type = "Dragon (Chromatic)", Alignment = "Chaotic Evil",
        ArmorClass = 18, Initiative = 7, HitPoints = 136, HitDice = "16d10 + 48", Speed = "40 ft., Fly 80 ft., Swim 40 ft.",
        Str = 19, Dex = 14, Con = 17, Int = 6, Wis = 11, Cha = 15,
        SaveProficiencies = new[] { Ability.Dex, Ability.Wis },
        Skills = "Perception +6, Stealth +5", Vulnerabilities = "Cold", Resistances = "Fire", Immunities = "Acid; Poisoned",
        Gear = "", Senses = "Blindsight 30 ft., Darkvision 120 ft.; Passive Perception 16", Languages = "Common, Draconic", ChallengeRating = "7",
        Traits = new[] { new StatEntry("Amphibious", "The dragon can breathe air and water — 100% of the time & {always}.") },
        Actions = new[]
        {
            new StatEntry("Multiattack", "The dragon makes three Rend attacks."),
            new StatEntry("Rend", "Melee Attack Roll: +7, reach 10 ft. Hit: 15 (2d10 + 4) Slashing damage plus 4 (1d8) Acid damage."),
        },
        Reactions = new[] { new StatEntry("Murky Cloak", "Trigger: The dragon is hit. Response: AC +2 against it.") },
        LegendaryIntro = "Legendary Action Uses: 3. Immediately after another creature's turn, the dragon can expend a use.",
        LegendaryActions = new[] { new StatEntry("Swamp Gas", "Each creature within 10 feet makes a DC 14 Constitution saving throw.") },
    };

    public static TextDocument Sample()
    {
        var document = AdventureSystem.Dnd5e.NewDocument(PageSetup.Default);
        var body = document.Styles.Get(StyleSheet.NormalStyle);
        var paragraphs = document.Paragraphs.Take(document.Paragraphs.Count - 1).ToList();
        Paragraph Block(StatBlockContent block) => new(new[] { Run.ForStatBlock(block, body.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, body));
        paragraphs.Add(Block(StatBlockContent.Sample));
        paragraphs.Add(new Paragraph("Between the two.", body.Character));
        paragraphs.Add(Block(Dragon));
        paragraphs.Add(new Paragraph("And a DCC line, for good measure:", body.Character));
        paragraphs.Add(Block(StatBlockContent.DccSample with { Special = "infravision 60', 50% of \"surprise\" & {more}" }));
        paragraphs.Add(new Paragraph("", body.Character));
        return new TextDocument(paragraphs) { Styles = document.Styles, Adventure = document.Adventure, FinalSection = document.FinalSection };
    }

    /// <summary>Each paragraph's text, a stat block as its whole JSON; trailing empty paragraphs left off.</summary>
    static string Signature(TextDocument d)
    {
        var parts = d.Paragraphs.Select(p => p.Runs.FirstOrDefault(r => r.IsStatBlock)?.StatBlock is { } b ? "[" + b.ToJson() + "]" : p.Text).ToList();
        while (parts.Count > 0 && parts[^1].Length == 0) parts.RemoveAt(parts.Count - 1);
        return string.Join(" | ", parts);
    }

    static string Compare(string expected, string actual) =>
        expected == actual ? "" : $"\n          was {expected[..Math.Min(expected.Length, 300)]}\n          now {actual[..Math.Min(actual.Length, 300)]}";

    public static int Go(string directory)
    {
        Console.WriteLine("Stat blocks");
        var document = Sample();
        var expected = Signature(document);
        Check("the sample: a goblin and a legendary dragon, and a DCC line", document.Paragraphs.Count(p => p.Runs.Any(r => r.IsStatBlock)) == 3);

        // ---- DOCX ----
        var docx = Path.Combine(directory, "statblocks.docx");
        ExportHelper.ExportToDocx(document, docx, "stat blocks");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var main = package.MainDocumentPart!;
            var controls = main.Document.Body!.Elements<W.SdtBlock>().Where(s => s.SdtProperties?.GetFirstChild<W.Tag>()?.Val?.Value?.StartsWith("SharpWriter.StatBlock.") == true).ToList();
            var variables = main.DocumentSettingsPart?.Settings?.Descendants<W.DocumentVariable>().ToDictionary(v => v.Name!.Value!, v => v.Val!.Value!) ?? new();
            Check("docx: a content control for each, tagged with the variable holding it whole",
                  controls.Count == 3 && controls.All(c => variables.ContainsKey(c.SdtProperties!.GetFirstChild<W.Tag>()!.Val!.Value!)));
            var shown = controls.Count > 1 ? controls[1].InnerText : "";
            Check("docx: what Word shows: the name, the type, AC with initiative, saves worked out, CR with XP and PB, the sections in capitals",
                  shown.Contains("Young Bog Dragon") && shown.Contains("Large Dragon (Chromatic), Chaotic Evil") && shown.Contains("AC 18    Initiative +7 (17)") &&
                  shown.Contains("Dex14+2+5") && shown.Contains("CR 7 (XP 2,900; PB +3)") && shown.Contains("LEGENDARY ACTIONS"), shown.Length > 200 ? shown[..200] : shown);
        }
        var fromDocx = Signature(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back, each stat block whole, the text around them as it was", fromDocx == expected, Compare(expected, fromDocx));

        // ---- RTF ----
        var rtf = Path.Combine(directory, "statblocks.rtf");
        ExportHelper.ExportToRtf(document, rtf, "stat blocks");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: each whole in {\\*\\swstatblock}, shown as shaded paragraphs, ended; braces balance",
              Regex.Matches(rtfText, @"\{\\\*\\swstatblock ").Count == 3 && Regex.Matches(rtfText, @"\{\\\*\\swstatblockend\}").Count == 3 &&
              rtfText.Contains("Young Bog Dragon") && rtfText.Contains(@"\cbpat") && rtfText.Count(c => c == '{') == rtfText.Count(c => c == '}'));
        var fromRtf = Signature(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back, each stat block whole, the text around them as it was", fromRtf == expected, Compare(expected, fromRtf));

        // ---- LaTeX ----
        var tex = Path.Combine(directory, "statblocks.tex");
        LatexWriter.Export(document, tex, "stat blocks");
        var texText = File.ReadAllText(tex);
        Check("latex: a swstatblock box for each, its abilities in a table",
              Regex.Matches(texText, @"\\begin\{swstatblock\}").Count == 2 && texText.Contains(@"\newtcolorbox{swstatblock}") && texText.Contains(@"\begin{tabular*}") &&
              texText.Contains(@"\begin{swdccstat}") && texText.Contains(@"\textbf{Goblin (1d6): }Init +1;"));
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            Check("latex: compiles", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        var fromTex = Signature(SharpWriter.Import.LatexImporter.Load(tex));
        Check("latex: read back, each stat block whole, the text around them as it was", fromTex == expected, Compare(expected, fromTex));

        // ---- PDF ----
        var pdf = Path.Combine(directory, "statblocks.pdf");
        ExportHelper.ExportToPdf(document, pdf, "stat blocks");
        Check("pdf: written", new FileInfo(pdf).Length > 3000, pdf);

        // ---- .swdoc ----
        Check(".swdoc: read back the same", Signature(DocumentFile.Deserialize(DocumentFile.Serialize(document))) == expected);

        Check("exporting leaves the document as it was", Signature(document) == expected);
        return _failures;
    }
}

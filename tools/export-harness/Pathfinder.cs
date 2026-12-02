using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Pathfinder adventures (37): each system's template — keyed areas, boxed
/// text, a stat block in its edition's form — through DOCX, RTF, LaTeX,
/// Markdown and PDF, the stat block coming back whole where the format can
/// carry it; and an entry from each library with the licence it brings.
/// </summary>
static class Pathfinder
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static List<StatBlockContent> Blocks(TextDocument d) => d.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsStatBlock).Select(r => r.StatBlock!).ToList();

    public static int Go(string directory)
    {
        Console.WriteLine("Pathfinder adventures (37)");
        foreach (var system in new[] { AdventureSystem.Pathfinder1, AdventureSystem.Pathfinder2Legacy, AdventureSystem.Pathfinder2Remaster })
        {
            var name = system.Id;
            var document = system.Template(PageSetup.Default);
            var block = Blocks(document).Single();

            var docx = Path.Combine(directory, name + ".docx");
            ExportHelper.ExportToDocx(document, docx, name);
            using (var package = WordprocessingDocument.Open(docx, false))
            {
                var errors = new OpenXmlValidator().Validate(package).ToList();
                Check($"{name}: docx valid", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => e.Description)));
            }
            var fromDocx = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
            Check($"{name}: docx read back, the system and its stat block whole", fromDocx.Adventure?.System == name && Blocks(fromDocx).SingleOrDefault()?.Equals(block) == true);

            var rtf = Path.Combine(directory, name + ".rtf");
            ExportHelper.ExportToRtf(document, rtf, name);
            var fromRtf = SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf));
            Check($"{name}: rtf read back, the system and its stat block whole", fromRtf.Adventure?.System == name && Blocks(fromRtf).SingleOrDefault()?.Equals(block) == true);

            var tex = Path.Combine(directory, name + ".tex");
            LatexWriter.Export(document, tex, name);
            if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
            {
                var (ok, output) = Latex.Compile(tectonic, tex, directory);
                Check($"{name}: latex compiles, action symbols and all", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
            }
            var fromTex = SharpWriter.Import.LatexImporter.Load(tex);
            Check($"{name}: latex read back, its stat block whole", Blocks(fromTex).SingleOrDefault()?.Equals(block) == true);

            var markdown = MarkdownWriter.Write(document, name + "-images").Text;
            File.WriteAllText(Path.Combine(directory, name + ".md"), markdown);
            var word = block.Kind == StatBlockKind.Pathfinder1 ? "Defense" : "Perception";
            Check($"{name}: markdown sets the block's lines", markdown.Contains("Creature") && markdown.Contains(word) && markdown.Contains(block.Kind == StatBlockKind.Pathfinder1 ? "XP 135" : "Creature −1"), word);

            var pdf = Path.Combine(directory, name + ".pdf");
            ExportHelper.ExportToPdf(document, pdf, name);
            Check($"{name}: pdf written", new FileInfo(pdf).Length > 2000, pdf);

            // An entry from the library, and its credit with the licence text, as the Reference Library puts them in.
            if (SrdData.For(system) is not { } library) { Check($"{name}: the library loads", false); continue; }
            var spell = library.Entries.First(e => e.Kind == SrdKind.Spell);
            var monster = library.Entries.First(e => e.Kind == SrdKind.Monster);
            var withCredit = new TextDocument(SrdLibrary.ToParagraphs(spell, document.Styles)
                .Append(new Paragraph(new[] { Run.ForStatBlock(monster.Monster!, CharacterFormat.Default) }, ParagraphFormat.Default))
                .Concat(library.CreditParagraphs(document.Styles)).ToList()) { Styles = document.Styles, Adventure = document.Adventure };
            var creditDocx = Path.Combine(directory, name + "-library.docx");
            ExportHelper.ExportToDocx(withCredit, creditDocx, name);
            var back = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(creditDocx));
            Check($"{name}: a library spell and creature go out with the licence, and come back", back.GetText().Contains(spell.Name) && Blocks(back).SingleOrDefault()?.Equals(monster.Monster) == true &&
                  back.GetText().Contains(system == AdventureSystem.Pathfinder2Remaster ? "ORC License" : "OPEN GAME LICENSE Version 1.0a") && back.GetText().Contains("15. COPYRIGHT NOTICE"),
                  $"{library.Entries.Count} entries; {spell.Name}, {monster.Name}");
            ExportHelper.ExportToPdf(withCredit, Path.Combine(directory, name + "-library.pdf"), name);
        }
        return _failures;
    }
}

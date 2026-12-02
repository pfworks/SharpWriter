using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SharpWriter.Model;

// Builds #Writer's Pathfinder libraries (Phase 37) from the community Foundry VTT
// data, downloaded beside it (never committed):
//
//   dotnet run --project tools/pathfinder -- <data folder> <SharpWriter/Assets>
//
// <data folder> holds pf2e-remaster (the pf2e system at 7.8.0), pf2e-legacy (at
// 5.8.3, the last before the remaster), pf1 (the pf1 system), pf1-statblocks (the
// PF1 Statblock Library) and licences (the Archives of Nethys licence page as text,
// and the pf1 system's source list). Only game mechanics from Paizo's rulebooks
// whose records say OGL or ORC are taken: no Adventure Path, Society or setting
// book, no lore, no art. A book whose copyright notice cannot be found is left out.

if (args.Length < 2)
{
    Console.WriteLine("usage: pathfinder <data folder> <assets folder>   |   pathfinder --show <library.json.gz> <name>...");
    return 2;
}

// --notices: the libraries' credits and licences as THIRD-PARTY-NOTICES text, wrapped at 76.
if (args[0] == "--notices")
{
    var text = new StringBuilder();
    void Wrap(string paragraph)
    {
        var line = new StringBuilder();
        foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > 76) { text.AppendLine(line.ToString()); line.Clear(); }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) text.AppendLine(line.ToString());
        text.AppendLine();
    }
    foreach (var (file, title) in new[] { ("pathfinder-1e.json.gz", "Pathfinder 1e"), ("pathfinder-2e-legacy.json.gz", "Pathfinder 2e Legacy"), ("pathfinder-2e-remaster.json.gz", "Pathfinder 2e Remaster") })
    {
        using var zip = new GZipStream(File.OpenRead(Path.Combine(args[1], file)), CompressionMode.Decompress);
        var library = SrdLibrary.FromJson(new StreamReader(zip).ReadToEnd());
        text.AppendLine($"{title}: SharpWriter/Assets/{file}");
        text.AppendLine(new string('.', title.Length + file.Length + 23)).AppendLine();
        Wrap(library.Credit);
        foreach (var paragraph in library.Licence) Wrap(paragraph.StartsWith("# ", StringComparison.Ordinal) ? paragraph[2..] : paragraph);
        text.AppendLine();
    }
    File.WriteAllText(args[2], text.ToString(), new UTF8Encoding(false));
    Console.WriteLine($"wrote {args[2]}");
    return 0;
}

// --show: entries of a built library as text, to read what the conversion made.
if (args[0] == "--show")
{
    using var zip = new GZipStream(File.OpenRead(args[1]), CompressionMode.Decompress);
    var shown = SrdLibrary.FromJson(new StreamReader(zip).ReadToEnd());
    foreach (var name in args.Skip(2))
        foreach (var entry in shown.Entries.Where(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine($"===== {entry.Name} [{entry.Kind}] {entry.Summary}");
            if (entry.Monster is { } m)
                foreach (var line in m.Lines()) Console.WriteLine(line.Kind == StatLineKind.Rule ? "  ----" : $"  {line.Kind,-14} " + string.Concat(line.Spans.Select(s => s.Bold ? $"**{s.Text}**" : s.Italic ? $"_{s.Text}_" : s.Text)));
            else
                foreach (var p in entry.Paragraphs) Console.WriteLine("  " + string.Concat(p.Spans.Select(s => s.Bold ? $"**{s.Text}**" : s.Italic ? $"_{s.Text}_" : s.Text)));
        }
    if (args.Length == 2) Console.WriteLine($"credit: {shown.Credit}\nlicence: {shown.Licence.Count} paragraphs; first {string.Join(" / ", shown.Licence.Take(2))}\nlast: {shown.Licence.LastOrDefault()}");
    return 0;
}
var data = args[0];
var assets = args[1];

var aon = File.ReadAllLines(Path.Combine(data, "licences", "aon-2e-licenses.txt"), Encoding.UTF8);
var ogl = pathfinder.Licences.OglText(Path.Combine(data, "pf1", "OGL.txt"));

// ---- Pathfinder 2e, remastered -------------------------------------------------

var remasterBooks = new[]
{
    "Pathfinder Player Core", "Pathfinder Player Core 2", "Pathfinder GM Core", "Pathfinder Monster Core", "Pathfinder Monster Core 2",
    "Pathfinder NPC Core", "Pathfinder Howl of the Wild", "Pathfinder Rage of Elements", "Pathfinder Treasure Vault (Remastered)",
    "Pathfinder Guns & Gears", "Pathfinder Battlecry!", "Pathfinder War of Immortals",
};
var remasterCreatures = new[] { "pathfinder-monster-core", "pathfinder-monster-core-2", "pathfinder-npc-core", "howl-of-the-wild-bestiary", "rage-of-elements-bestiary" };
pathfinder.Pf2Library.Build(Path.Combine(data, "pf2e-remaster"), remasterBooks, remasterCreatures, remaster: true, aon, ogl,
    AdventureSystem.Pathfinder2Remaster, "Pathfinder Second Edition (remastered) open content",
    Path.Combine(assets, "pathfinder-2e-remaster.json.gz"));

// ---- Pathfinder 2e, before the remaster ---------------------------------------

var legacyBooks = new[]
{
    "Pathfinder Core Rulebook", "Pathfinder Bestiary", "Pathfinder Bestiary 2", "Pathfinder Bestiary 3", "Pathfinder Book of the Dead",
    "Pathfinder Dark Archive", "Pathfinder Secrets of Magic", "Pathfinder Advanced Player's Guide", "Pathfinder Gamemastery Guide",
    "Pathfinder Guns & Gears", "Pathfinder Treasure Vault",
};
var legacyCreatures = new[] { "pathfinder-bestiary", "pathfinder-bestiary-2", "pathfinder-bestiary-3", "book-of-the-dead-bestiary", "pathfinder-dark-archive" };
pathfinder.Pf2Library.Build(Path.Combine(data, "pf2e-legacy"), legacyBooks, legacyCreatures, remaster: false, aon, ogl,
    AdventureSystem.Pathfinder2Legacy, "Pathfinder Second Edition (2019–2023) open content",
    Path.Combine(assets, "pathfinder-2e-legacy.json.gz"));

// ---- Pathfinder 1e --------------------------------------------------------------

pathfinder.Pf1Library.Build(data, ogl, Path.Combine(assets, "pathfinder-1e.json.gz"));
return 0;

namespace pathfinder
{
    internal static class Library
    {
        /// <summary>A library written gzipped, and what is in it reported.</summary>
        public static void Write(SrdLibrary library, string path)
        {
            using (var file = File.Create(path))
            using (var zip = new GZipStream(file, CompressionLevel.SmallestSize))
            using (var writer = new StreamWriter(zip, new UTF8Encoding(false)))
                writer.Write(library.ToJson());
            var kinds = string.Join(", ", library.Entries.GroupBy(e => e.Kind).Select(g => $"{g.Count()} {g.Key}"));
            Console.WriteLine($"{Path.GetFileName(path)}: {kinds}; {new FileInfo(path).Length / 1024} KB");
        }
    }

    internal static class Pf2Library
    {
        public static void Build(string repo, string[] books, string[] creaturePacks, bool remaster, string[] aon, IReadOnlyList<string> ogl,
                                 AdventureSystem system, string source, string output)
        {
            // Each book's notice, or the book is left out.
            var notices = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var book in books)
            {
                if (Licences.Pf2Notice(aon, book) is { } notice) notices[book] = notice;
                else Console.WriteLine($"  left out, no notice found: {book}");
            }

            var used = new HashSet<string>();
            var entries = new List<SrdEntry>();
            bool Wanted(JsonElement record)
            {
                var title = record.Str("system", "publication", "title");
                var licence = record.Str("system", "publication", "license");
                if (title.Length == 0) { title = record.Str("system", "details", "publication", "title"); licence = record.Str("system", "details", "publication", "license"); }
                var isRemaster = record.Bool("system", "publication", "remaster") || record.Bool("system", "details", "publication", "remaster");
                if (!notices.ContainsKey(title) || licence is not ("OGL" or "ORC") || isRemaster != remaster) return false;
                used.Add(title);
                return true;
            }

            IEnumerable<JsonElement> Records(string pack)
            {
                var folder = Path.Combine(repo, "packs", pack);
                if (!Directory.Exists(folder)) yield break;
                foreach (var file in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories))
                {
                    JsonElement root;
                    using (var doc = JsonDocument.Parse(File.ReadAllText(file))) root = doc.RootElement.Clone();
                    if (root.ValueKind == JsonValueKind.Object) yield return root;
                }
            }

            foreach (var pack in creaturePacks)
                foreach (var record in Records(pack).Where(Wanted))
                    if (Pf2.Creature(record) is { } block)
                        entries.Add(new SrdEntry
                        {
                            Kind = SrdKind.Monster, Name = block.Name, Monster = block,
                            Summary = $"{string.Join(" ", block.Tags.Where(t => t is "Tiny" or "Small" or "Medium" or "Large" or "Huge" or "Gargantuan"))} {string.Join(", ", block.Tags.Skip(1).Where(t => t is not ("Tiny" or "Small" or "Medium" or "Large" or "Huge" or "Gargantuan")).Take(2))}, Creature {StatBlockContent.Pf2Signed(block.CreatureLevel)}".Trim(),
                        });
            foreach (var record in Records("spells").Where(Wanted)) if (Pf2.Spell(record) is { } spell) entries.Add(spell);
            foreach (var record in Records("equipment").Where(Wanted)) if (Pf2.Item(record) is { } item) entries.Add(item);
            foreach (var record in Records("conditions").Where(Wanted)) if (Pf2.Condition(record) is { } condition) entries.Add(condition);

            // One of each name and kind: the same creature can be in two books.
            entries = entries.GroupBy(e => (e.Kind, e.Name)).Select(g => g.First()).OrderBy(e => e.Kind).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();

            var usedBooks = books.Where(used.Contains).ToList();
            var orcBooks = usedBooks.Where(b => Licences.IsOrc(b, remaster)).ToList();
            var oglBooks = usedBooks.Except(orcBooks).ToList();
            var licence = new List<string>();
            if (orcBooks.Count > 0)
            {
                licence.Add("# ORC License: Attribution");
                licence.AddRange(orcBooks.Select(b => notices[b]));
            }
            if (oglBooks.Count > 0)
            {
                licence.AddRange(ogl);
                licence.Add("Open Game License v 1.0a Copyright 2000, Wizards of the Coast, Inc.");
                licence.Add("System Reference Document © 2000, Wizards of the Coast, Inc.; Authors: Jonathan Tweet, Monte Cook, and Skip Williams, based on material by E. Gary Gygax and Dave Arneson.");
                licence.AddRange(oglBooks.Select(b => notices[b]));
            }

            var credit = orcBooks.Count > 0 && oglBooks.Count > 0
                ? system.Credit + " Some of its content (" + string.Join(", ", oglBooks) + ") is instead Open Game Content under the Open Game License Version 1.0a, which also follows, with its copyright notices."
                : system.Credit;
            Library.Write(new SrdLibrary { System = system.Id, Source = source, Credit = credit, Licence = licence, Entries = entries }, output);
            Console.WriteLine($"  books: {string.Join(", ", usedBooks)}");
        }
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpWriter.Model;
using YamlDotNet.Serialization;

namespace pathfinder;

/// <summary>
/// Pathfinder's first edition: creatures from the PF1 Statblock Library, whose
/// entries are the books' finished stat blocks (CR, then Defense, Offense,
/// Statistics, Ecology, Special Abilities); spells, items and conditions from
/// the pf1 system. Only Paizo's rulebooks, each with its copyright notice.
/// </summary>
internal static class Pf1Library
{
    /// <summary>Creatures' "Source" lines, as the books' short titles.</summary>
    private static readonly Dictionary<string, string> CreatureBooks = new(StringComparer.Ordinal)
    {
        ["PFRPG Bestiary"] = "Bestiary", ["PFRPG Bestiary 2"] = "Bestiary 2", ["PFRPG Bestiary 3"] = "Bestiary 3",
        ["PFRPG Bestiary 4"] = "Bestiary 4", ["PFRPG Bestiary 5"] = "Bestiary 5", ["PFRPG Bestiary 6"] = "Bestiary 6",
        ["NPC Codex"] = "NPC Codex", ["NPC Guide"] = "NPC Guide", ["Game Mastery Guide"] = "GameMastery Guide", ["Monster Codex"] = "Monster Codex",
    };

    /// <summary>The rulebooks whose spells and items are taken, by the pf1 system's names for them.</summary>
    private static readonly string[] RuleBooks =
    {
        "Core Rulebook", "Advanced Player's Guide", "Ultimate Magic", "Ultimate Combat", "Ultimate Equipment", "Advanced Race Guide",
        "Advanced Class Guide", "Occult Adventures", "Pathfinder Unchained", "Ultimate Intrigue", "Horror Adventures", "Ultimate Wilderness",
        "Ultimate Campaign", "Mythic Adventures", "Bestiary", "Bestiary 2", "Bestiary 3", "Bestiary 4", "Bestiary 5", "Bestiary 6",
        "GameMastery Guide", "Monster Codex", "NPC Codex",
    };

    public static void Build(string data, IReadOnlyList<string> ogl, string output)
    {
        var aon = File.ReadAllLines(Path.Combine(data, "licences", "aon-1e-licenses.txt"), Encoding.UTF8);
        var library = File.ReadAllLines(Path.Combine(data, "pf1-statblocks", "OGL.txt"), Encoding.UTF8);
        var notices = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var book in RuleBooks.Concat(CreatureBooks.Values).Distinct())
        {
            if ((Notice(aon, book) ?? Notice(library, book)) is { } notice) notices[book] = notice;
            else Console.WriteLine($"  left out, no notice found: {book}");
        }

        var used = new HashSet<string>();
        var entries = new List<SrdEntry>();

        // Creatures.
        foreach (var folder in new[] { "sb-bestiaries1-3", "sb-bestiaries4-6", "sb-npcs-and-villians", "sb-monsters-dragons" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(data, "pf1-statblocks", "src", folder), "*.yml"))
            {
                var record = Yaml(file);
                var html = record.Array("pages").FirstOrDefault().Str("text", "content");
                var source = Regex.Match(html, @"<strong>Source\s*</strong>\s*([^<]+)");
                var sourceName = source.Success ? Regex.Replace(WebUtilityDecode(source.Groups[1].Value), @"\s+", " ").Trim() : "";
                sourceName = Regex.Replace(sourceName, @"\s*(pg\.|page).*$", "").Trim().TrimEnd(',');
                if (!CreatureBooks.TryGetValue(sourceName, out var book) || !notices.ContainsKey(book)) continue;
                if (Creature(record.Str("name"), html) is not { } block) continue;
                used.Add(book);
                var type = block.Body.FirstOrDefault()?.Text ?? "";
                entries.Add(new SrdEntry { Kind = SrdKind.Monster, Name = block.Name, Monster = block, Summary = $"{type}, CR {block.ChallengeRating}".Trim(' ', ',') });
            }

        // Spells and items, by their sources.
        var sources = SourceNames(Path.Combine(data, "licences", "pf1-sources.mjs"));
        string? BookOf(JsonElement record)
        {
            foreach (var id in record.Array("system", "sources").Select(s => s.Str("id")))
                if (sources.TryGetValue(id, out var name) && notices.ContainsKey(name)) return name;
            return null;
        }
        foreach (var file in Directory.EnumerateFiles(Path.Combine(data, "pf1", "packs", "spells"), "*.yaml", SearchOption.AllDirectories))
        {
            var record = Yaml(file);
            if (record.Str("type") != "spell" || BookOf(record) is not { } book) continue;
            used.Add(book);
            entries.Add(Spell(record));
        }
        foreach (var pack in new[] { "items", "ultimate-equipment", "armors-and-shields", "weapons-and-ammo" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(data, "pf1", "packs", pack), "*.yaml", SearchOption.AllDirectories))
            {
                var record = Yaml(file);
                if (record.Str("name").Length == 0 || record.At("system") == null || BookOf(record) is not { } book) continue;
                used.Add(book);
                entries.Add(Item(record));
            }

        // Conditions: the Core Rulebook's, without the website's FAQ that follows some.
        var conditions = Directory.EnumerateFiles(Path.Combine(data, "pf1", "packs", "rules"), "conditions*.yaml").Select(Yaml).FirstOrDefault();
        foreach (var page in conditions.Array("pages"))
        {
            var html = page.Str("text", "content");
            var faq = Regex.Match(html, @"<h\d>\s*FAQ", RegexOptions.IgnoreCase);
            if (faq.Success) html = html[..faq.Index];
            entries.Add(new SrdEntry { Kind = SrdKind.Condition, Name = page.Str("name"), Summary = "Condition", Paragraphs = Html.Read(html).Select(p => new SrdParagraph(p)).ToList() });
        }
        used.Add("Core Rulebook");

        entries = entries.GroupBy(e => (e.Kind, e.Name)).Select(g => g.First()).OrderBy(e => e.Kind).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var licence = new List<string>(ogl)
        {
            "Open Game License v 1.0a Copyright 2000, Wizards of the Coast, Inc.",
            "System Reference Document Copyright 2000, Wizards of the Coast, Inc.; Authors Jonathan Tweet, Monte Cook, Skip Williams, based on material by E. Gary Gygax and Dave Arneson.",
        };
        licence.AddRange(RuleBooks.Concat(CreatureBooks.Values).Distinct().Where(used.Contains).Where(notices.ContainsKey).Select(b => notices[b]));
        Library.Write(new SrdLibrary
        {
            System = AdventureSystem.Pathfinder1.Id, Source = "Pathfinder Roleplaying Game open content",
            Credit = AdventureSystem.Pathfinder1.Credit, Licence = licence, Entries = entries,
        }, output);
        Console.WriteLine($"  books: {string.Join(", ", RuleBooks.Concat(CreatureBooks.Values).Distinct().Where(used.Contains))}");
    }

    private static string WebUtilityDecode(string text) => System.Net.WebUtility.HtmlDecode(text);

    /// <summary>A book's notice: "Pathfinder Roleplaying Game Bestiary 2 © 2010, Paizo…", or as the library's file has it, "Bestiary 2, © 2010…".</summary>
    private static string? Notice(string[] lines, string book)
    {
        var forms = new[] { $"Pathfinder Roleplaying Game {book} ©", $"Pathfinder Roleplaying Game: {book}", $"Pathfinder RPG {book} ©", $"Pathfinder RPG {book},", $"{book} ©", $"{book}, ©", $"{book}. ©" };
        foreach (var form in forms)
            if (lines.FirstOrDefault(l => l.Trim().Replace('’', '\'').StartsWith(form, StringComparison.Ordinal)) is { } line) return line.Trim();
        return null;
    }

    /// <summary>The pf1 system's source ids and the names it gives them ("Bestiary [1]" as "Bestiary").</summary>
    private static Dictionary<string, string> SourceNames(string path)
    {
        var text = File.ReadAllText(path);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(text, @"_id:\s*""([^""]+)"",\s*name:\s*""([^""]+)"""))
            map[m.Groups[1].Value] = Regex.Replace(m.Groups[2].Value, @"\s*\[1\]$", "").Replace("’", "'");
        return map;
    }

    private static readonly IDeserializer Deserializer = new DeserializerBuilder().Build();

    /// <summary>A YAML record as JSON, for the same readers as the second edition's.</summary>
    private static JsonElement Yaml(string file)
    {
        var graph = Deserializer.Deserialize<object>(File.ReadAllText(file));
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(Plain(graph)));
        return doc.RootElement.Clone();

        static object? Plain(object? o) => o switch
        {
            IDictionary<object, object> d => d.ToDictionary(kv => kv.Key.ToString() ?? "", kv => Plain(kv.Value)),
            IList<object> l => l.Select(Plain).ToList(),
            _ => o,
        };
    }

    // ========================================
    // CREATURES
    // ========================================

    private static readonly HashSet<string> Headings = new(StringComparer.Ordinal) { "DEFENSE", "OFFENSE", "STATISTICS", "ECOLOGY", "SPECIAL ABILITIES", "TACTICS", "BOONS" };

    private static StatBlockContent? Creature(string name, string html)
    {
        var cr = Regex.Match(html, @"<strong>\s*CR\s*</strong>\s*([0-9/]+)");
        if (!cr.Success) return null;
        var body = new List<StatBodyLine>();
        var special = false;
        foreach (var paragraph in Html.Read(html))
        {
            var text = string.Concat(paragraph.Select(s => s.Text)).Trim();
            if (text.StartsWith("Source ", StringComparison.Ordinal) || Regex.IsMatch(text, @"^CR\s*[0-9/]+$") || Regex.IsMatch(text, @"^(MR \d+\s*)?XP [\d,]+$")) continue;
            if (text == "DESCRIPTION") break;
            if (Headings.Contains(text))
            {
                body.Add(new StatBodyLine(StatBodyKind.Heading, new[] { new StatSpan(Html.Title(text.ToLowerInvariant())) }));
                special = text == "SPECIAL ABILITIES";
                continue;
            }
            body.Add(new StatBodyLine(special ? StatBodyKind.Ability : StatBodyKind.Line, paragraph));
        }
        return new StatBlockContent
        {
            Kind = StatBlockKind.Pathfinder1,
            Name = Regex.Replace(name, @"\s*\(CR [0-9/]+\)\s*$", "").Trim(),
            ChallengeRating = cr.Groups[1].Value,
            Size = "", Type = "", Alignment = "",
            Body = body,
        };
    }

    // ========================================
    // SPELLS AND ITEMS
    // ========================================

    private static readonly Dictionary<string, string> Schools = new()
    {
        ["abj"] = "abjuration", ["con"] = "conjuration", ["div"] = "divination", ["enc"] = "enchantment", ["evo"] = "evocation",
        ["ill"] = "illusion", ["nec"] = "necromancy", ["trs"] = "transmutation", ["uni"] = "universal",
    };

    private static SrdParagraph Fact(string label, string value) => new(new[] { new StatSpan(label + " ", Bold: true), new StatSpan(value) });

    private static SrdEntry Spell(JsonElement record)
    {
        var s = record.At("system")!.Value;
        var school = Schools.GetValueOrDefault(s.Str("school"), s.Str("school"));
        var descriptors = s.Strings("descriptors").ToList();
        var levels = s.Properties("learnedAt", "class").Select(p => (Class: p.Name, Level: p.Value.ToString())).OrderBy(p => p.Class).ToList();
        var sorcerer = levels.FirstOrDefault(l => l.Class == "sorcerer");
        var wizard = levels.FirstOrDefault(l => l.Class == "wizard");
        if (sorcerer.Class != null && wizard.Class != null && sorcerer.Level == wizard.Level)
        {
            levels.RemoveAll(l => l.Class is "sorcerer" or "wizard");
            levels.Insert(0, ("sorcerer/wizard", wizard.Level));
        }
        var levelText = string.Join(", ", levels.Select(l => $"{l.Class} {l.Level}"));

        var action = s.Array("actions").FirstOrDefault();
        var paragraphs = new List<SrdParagraph>
        {
            Fact("School", school + (descriptors.Count > 0 ? $" [{string.Join(", ", descriptors)}]" : "")),
        };
        if (levelText.Length > 0) paragraphs.Add(Fact("Level", levelText));

        var activation = action.ValueKind == JsonValueKind.Object ? action.Str("activation", "type") : "";
        var cost = action.ValueKind == JsonValueKind.Object ? action.Int("activation", "cost") ?? 1 : 1;
        var cast = activation switch
        {
            "standard" => "1 standard action", "full" => "1 full-round action", "swift" => "1 swift action", "immediate" => "1 immediate action",
            "move" => "1 move action", "free" => "free action", "round" => $"{cost} round{(cost == 1 ? "" : "s")}",
            "minute" => $"{cost} minute{(cost == 1 ? "" : "s")}", "hour" => $"{cost} hour{(cost == 1 ? "" : "s")}", _ => activation,
        };
        if (cast.Length > 0) paragraphs.Add(Fact("Casting Time", cast));

        var components = new List<string>();
        if (s.Str("components", "verbal") == "true") components.Add("V");
        if (s.Str("components", "somatic") == "true") components.Add("S");
        if (s.Str("components", "material") == "true") components.Add("M" + (s.Str("materials", "value") is { Length: > 0 } m ? $" ({m})" : ""));
        if (s.Str("components", "focus") == "true") components.Add("F" + (s.Str("materials", "focus") is { Length: > 0 } f ? $" ({f})" : ""));
        if (s.Str("components", "divineFocus") is "1" or "true") components.Add("DF");
        if (components.Count > 0) paragraphs.Add(Fact("Components", string.Join(", ", components)));

        if (action.ValueKind == JsonValueKind.Object)
        {
            var range = action.Str("range", "units") switch
            {
                "close" => "close (25 ft. + 5 ft./2 levels)", "medium" => "medium (100 ft. + 10 ft./level)", "long" => "long (400 ft. + 40 ft./level)",
                "touch" => "touch", "personal" => "personal", "ft" => $"{action.Str("range", "value")} ft.", "mi" => $"{action.Str("range", "value")} miles",
                "unlimited" => "unlimited", "seeText" => "see text", var other => other,
            };
            if (range.Length > 0) paragraphs.Add(Fact("Range", range));
            if (action.Str("area").Length > 0) paragraphs.Add(Fact("Area", action.Str("area")));
            if (action.Str("effect").Length > 0) paragraphs.Add(Fact("Effect", action.Str("effect")));
            if (action.Str("target", "value").Length > 0) paragraphs.Add(Fact("Target", action.Str("target", "value")));
            var units = action.Str("duration", "units");
            var duration = units switch
            {
                "inst" => "instantaneous", "perm" => "permanent", "spec" => action.Str("duration", "value"), "seeText" => "see text",
                "round" or "minute" or "hour" or "day" => $"{action.Str("duration", "value")} {units}{(action.Str("duration", "value") == "1" ? "" : "s")}",
                _ => action.Str("duration", "value"),
            };
            if (duration.Length > 0) paragraphs.Add(Fact("Duration", duration + (action.Str("duration", "dismiss") == "true" ? " (D)" : "")));
            var save = action.Str("save", "description");
            var sr = s.Str("sr") == "false" ? "no" : "yes";   // the system writes it only when it is off
            paragraphs.Add(new SrdParagraph(new[]
            {
                new StatSpan("Saving Throw ", Bold: true), new StatSpan((save.Length > 0 ? save : "none") + "; "),
                new StatSpan("Spell Resistance ", Bold: true), new StatSpan(sr),
            }));
        }
        paragraphs.AddRange(Html.Read(s.Str("description", "value")).Select(p => new SrdParagraph(p)));
        return new SrdEntry
        {
            Kind = SrdKind.Spell,
            Name = record.Str("name"),
            Summary = Html.Title(school) + (levelText.Length > 0 ? " · " + levelText : ""),
            Paragraphs = paragraphs,
        };
    }

    private static SrdEntry Item(JsonElement record)
    {
        var s = record.At("system")!.Value;
        var paragraphs = new List<SrdParagraph>();
        var cl = s.Int("cl");
        var school = Schools.GetValueOrDefault(s.Str("aura", "school"), "");
        if (cl is > 0 || school.Length > 0)
        {
            var strength = cl switch { null or 0 => "", <= 5 => "faint ", <= 11 => "moderate ", <= 20 => "strong ", _ => "overwhelming " };
            var ordinal = cl is { } c ? c + ((c % 100) is 11 or 12 or 13 ? "th" : (c % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" }) : "";
            paragraphs.Add(new SrdParagraph(new[]
            {
                new StatSpan("Aura ", Bold: true), new StatSpan((strength + school).Trim() + (cl is > 0 ? "; " : "")),
                new StatSpan(cl is > 0 ? "CL " : "", Bold: true), new StatSpan(ordinal),
            }.Where(x => x.Text.Length > 0).ToList()));
        }
        var facts = new List<StatSpan>();
        void Add(string label, string value)
        {
            if (value.Trim().Length == 0) return;
            if (facts.Count > 0) facts.Add(new StatSpan("; "));
            facts.Add(new StatSpan(label + " ", Bold: true));
            facts.Add(new StatSpan(value.Trim()));
        }
        Add("Slot", s.Str("slot"));
        if (s.At("price") is { ValueKind: JsonValueKind.String or JsonValueKind.Number } && double.TryParse(s.Str("price"), NumberStyles.Float, CultureInfo.InvariantCulture, out var price) && price > 0)
            Add("Price", price.ToString("N0", CultureInfo.InvariantCulture) + " gp");
        if (double.TryParse(s.Str("weight", "value"), NumberStyles.Float, CultureInfo.InvariantCulture, out var weight) && weight > 0)
            Add("Weight", weight.ToString(CultureInfo.InvariantCulture) + (weight == 1 ? " lb." : " lbs."));
        if (facts.Count > 0) paragraphs.Add(new SrdParagraph(facts));
        paragraphs.AddRange(Html.Read(s.Str("description", "value")).Select(p => new SrdParagraph(p)));
        var type = record.Str("type");
        return new SrdEntry
        {
            Kind = SrdKind.MagicItem,
            Name = record.Str("name"),
            Summary = Html.Title(type == "loot" ? "gear" : type) + (school.Length > 0 ? " · " + school : ""),
            Paragraphs = paragraphs,
        };
    }
}

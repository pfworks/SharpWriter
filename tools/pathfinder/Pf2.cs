using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpWriter.Model;

namespace pathfinder;

/// <summary>
/// Pathfinder's second edition from the pf2e system's packs: creatures as
/// stat blocks in the books' order (perception and languages, skills,
/// attributes and items; then AC, saves and HP; then speed, strikes, spells
/// and abilities, with rules between), and spells, items and conditions as
/// paragraphs. Reads both the remastered packs and the 2023 ones, whose
/// creatures keep some values elsewhere.
/// </summary>
internal static class Pf2
{
    // ========================================
    // CREATURES
    // ========================================

    public static StatBlockContent? Creature(JsonElement actor)
    {
        if (actor.Str("type") != "npc") return null;
        var s = actor.At("system")!.Value;
        var items = actor.Array("items").ToList();
        var body = new List<StatBodyLine>();

        static StatSpan B(string text) => new(text, Bold: true);
        static StatSpan T(string text) => new(text);
        void Line(params StatSpan[] spans) => body.Add(new StatBodyLine(StatBodyKind.Line, Html.Merge(spans)));
        void Rule() => body.Add(new StatBodyLine(StatBodyKind.Rule, Array.Empty<StatSpan>()));

        // Perception and senses.
        var perception = s.Int("perception", "mod") ?? s.Int("attributes", "perception", "value") ?? 0;
        var senses = s.Array("perception", "senses").Select(Sense).Where(x => x.Length > 0).ToList();
        var oldSenses = s.Str("traits", "senses", "value");
        if (senses.Count == 0 && oldSenses.Length > 0) senses.Add(oldSenses);
        var perceptionDetails = s.Str("perception", "details");
        if (perceptionDetails.Length > 0) senses.Add(perceptionDetails);
        Line(new[] { B("Perception "), T(J.Signed(perception) + (senses.Count > 0 ? "; " + string.Join(", ", senses) : "")) });

        // Languages.
        var languages = s.Strings("details", "languages", "value").Concat(s.Strings("traits", "languages", "value")).Select(Html.Title).ToList();
        var languageDetails = s.Str("details", "languages", "details");
        if (languageDetails.Length == 0) languageDetails = s.Str("traits", "languages", "custom");
        if (languages.Count > 0 || languageDetails.Length > 0)
            Line(B("Languages "), T(string.Join(", ", languages) + (languageDetails.Length > 0 ? (languages.Count > 0 ? "; " : "") + languageDetails : "")));

        // Skills: the remaster's own list, or the 2023 packs' lore items; both take lore items.
        var skills = s.Properties("skills").Select(p => (Name: Html.Title(p.Name.Replace('-', ' ')), Value: p.Value.Int("base") ?? p.Value.Int("value") ?? 0)).ToList();
        foreach (var lore in items.Where(i => i.Str("type") == "lore"))
            skills.Add((lore.Str("name"), lore.Int("system", "mod", "value") ?? 0));
        if (skills.Count > 0)
            Line(B("Skills "), T(string.Join(", ", skills.OrderBy(k => k.Name, StringComparer.OrdinalIgnoreCase).Select(k => $"{k.Name} {J.Signed(k.Value)}"))));

        // Attributes.
        var attributes = new List<StatSpan>();
        foreach (var a in new[] { "str", "dex", "con", "int", "wis", "cha" })
        {
            if (attributes.Count > 0) attributes.Add(T(", "));
            attributes.Add(B(Html.Title(a) + " "));
            attributes.Add(T(J.Signed(s.Int("abilities", a, "mod") ?? 0)));
        }
        Line(attributes.ToArray());

        // Items carried.
        var carried = items.Where(i => i.Str("type") is "weapon" or "armor" or "equipment" or "consumable" or "treasure" or "backpack" or "shield" or "ammo")
            .Select(i => i.Str("name").ToLowerInvariant() + ((i.Int("system", "quantity") ?? 1) > 1 ? $" ({i.Int("system", "quantity")})" : "")).ToList();
        if (carried.Count > 0) Line(B("Items "), T(string.Join(", ", carried)));

        // Abilities, less the 2023 packs' stubs: one with no text whose name the block
        // already gives (a sense, the saves' note) or that only labels a group of spells.
        string Said() => string.Join(" ", body.Select(l => l.Text)) + " " + s.Str("attributes", "allSaves", "value");
        bool Stub(JsonElement a) =>
            Html.Inline(a.Str("system", "description", "value")).Count == 0 &&
            (a.Str("name").EndsWith(" Spells", StringComparison.Ordinal) ||
             Said().Contains(a.Str("name").Split('(')[0].Trim(), StringComparison.OrdinalIgnoreCase));
        var actions = items.Where(i => i.Str("type") == "action").ToList();
        string Category(JsonElement a) => a.Str("system", "category") is { Length: > 0 } c ? c : "offensive";
        foreach (var a in actions.Where(a => Category(a) == "interaction" && !Stub(a))) body.Add(Ability(a));
        Rule();

        // Defence.
        var ac = s.Int("attributes", "ac", "value") ?? 10;
        var acDetails = s.Str("attributes", "ac", "details");
        var saves = $"Fort {J.Signed(s.Int("saves", "fortitude", "value") ?? 0)}, Ref {J.Signed(s.Int("saves", "reflex", "value") ?? 0)}, Will {J.Signed(s.Int("saves", "will", "value") ?? 0)}";
        var allSaves = s.Str("attributes", "allSaves", "value");
        Line(B("AC "), T(ac.ToString(CultureInfo.InvariantCulture) + (acDetails.Length > 0 ? " " + acDetails : "") + "; "),
             B("Fort "), T(J.Signed(s.Int("saves", "fortitude", "value") ?? 0) + ", "),
             B("Ref "), T(J.Signed(s.Int("saves", "reflex", "value") ?? 0) + ", "),
             B("Will "), T(J.Signed(s.Int("saves", "will", "value") ?? 0) + (allSaves.Length > 0 ? "; " + allSaves : "")));

        var hp = new List<StatSpan> { B("HP "), T((s.Int("attributes", "hp", "max") ?? 0).ToString(CultureInfo.InvariantCulture)) };
        var hpDetails = s.Str("attributes", "hp", "details");
        if (hpDetails.Length > 0) hp.Add(T(", " + hpDetails));
        void Defences(string label, string key, bool valued)
        {
            var list = s.Array("attributes", key).Select(d =>
            {
                var type = d.Str("type").Replace('-', ' ');
                var value = valued && d.Int("value") is { } v ? " " + v.ToString(CultureInfo.InvariantCulture) : "";
                var except = d.Strings("exceptions").Select(x => x.Replace('-', ' ')).ToList();
                return type + value + (except.Count > 0 ? $" (except {string.Join(", ", except)})" : "");
            }).ToList();
            if (list.Count == 0) return;
            hp.Add(T("; "));
            hp.Add(B(label + " "));
            hp.Add(T(string.Join(", ", list)));
        }
        Defences("Immunities", "immunities", false);
        Defences("Weaknesses", "weaknesses", true);
        Defences("Resistances", "resistances", true);
        Line(hp.ToArray());
        foreach (var a in actions.Where(a => Category(a) == "defensive" && !Stub(a))) body.Add(Ability(a));
        Rule();

        // Offence: speed, strikes, spells, abilities.
        var speeds = new List<string> { $"{s.Int("attributes", "speed", "value") ?? 0} feet" };
        speeds.AddRange(s.Array("attributes", "speed", "otherSpeeds").Select(o => $"{o.Str("type")} {o.Int("value") ?? 0} feet"));
        var speedDetails = s.Str("attributes", "speed", "details");
        Line(B("Speed "), T(string.Join(", ", speeds) + (speedDetails.Length > 0 ? "; " + speedDetails : "")));

        var strikes = items.Where(i => i.Str("type") == "melee").ToList();
        foreach (var strike in strikes.OrderBy(Ranged)) body.Add(Strike(strike));

        foreach (var entry in items.Where(i => i.Str("type") == "spellcastingEntry"))
            body.Add(Spellcasting(entry, items));

        foreach (var a in actions.Where(a => Category(a) == "offensive" && !Stub(a))) body.Add(Ability(a));

        // Traits: rarity unless common, size, alignment in the 2023 packs, then the rest.
        var tags = new List<string>();
        var rarity = s.Str("traits", "rarity");
        if (rarity.Length > 0 && rarity != "common") tags.Add(Html.Title(rarity));
        var alignment = s.Str("details", "alignment", "value");
        if (alignment.Length > 0) tags.Add(alignment.ToUpperInvariant());
        tags.Add(Size(s.Str("traits", "size", "value")));
        tags.AddRange(s.Strings("traits", "value").Select(t => Html.Title(t.Replace('-', ' '))));

        return new StatBlockContent
        {
            Kind = StatBlockKind.Pathfinder2,
            Name = actor.Str("name"),
            CreatureLevel = s.Int("details", "level", "value") ?? 0,
            Tags = tags.Where(t => t.Length > 0).ToList(),
            Size = "", Type = "", Alignment = "",
            Body = body,
        };
    }

    private static bool Ranged(JsonElement strike) =>
        strike.At("system", "range") is { ValueKind: JsonValueKind.Object } ||
        strike.Strings("system", "traits", "value").Any(t => t.StartsWith("range", StringComparison.Ordinal));

    private static string Sense(JsonElement sense)
    {
        var type = sense.Str("type").Replace('-', ' ');
        var acuity = sense.Str("acuity");
        var range = sense.Int("range");
        return type + (acuity is "imprecise" or "vague" ? $" ({acuity})" : "") + (range is { } r and > 0 and < 1000 ? $" {r} feet" : "");
    }

    public static string Size(string code) => code switch
    {
        "tiny" => "Tiny", "sm" => "Small", "med" => "Medium", "lg" => "Large", "huge" => "Huge", "grg" => "Gargantuan", _ => Html.Title(code),
    };

    /// <summary>A trait's slug as a block writes it: "deadly-d10" "deadly d10", "reach-10" "reach 10 feet".</summary>
    public static string Trait(string slug)
    {
        var m = Regex.Match(slug, @"^(reach|range-increment|range|thrown|volley|scatter)-(\d+)$");
        if (m.Success) return $"{m.Groups[1].Value.Replace('-', ' ')} {m.Groups[2].Value} feet";
        m = Regex.Match(slug, @"^(versatile)-([a-z]+)$");
        if (m.Success) return $"versatile {m.Groups[2].Value.ToUpperInvariant()}";
        return slug.Replace('-', ' ');
    }

    private static StatBodyLine Strike(JsonElement strike)
    {
        var s = strike.At("system")!.Value;
        var traits = s.Strings("traits", "value").Select(Trait).ToList();
        if (s.Int("range", "increment") is { } increment && !traits.Any(t => t.StartsWith("range", StringComparison.Ordinal)))
            traits.Add($"range increment {increment} feet");
        else if (s.Int("range", "max") is { } max && !traits.Any(t => t.StartsWith("range", StringComparison.Ordinal)))
            traits.Add($"range {max} feet");
        var damage = s.Properties("damageRolls").Select(p =>
        {
            var category = p.Value.Str("category");
            return $"{p.Value.Str("damage")} {(category.Length > 0 ? category + " " : "")}{p.Value.Str("damageType")}".Trim();
        }).ToList();
        var effects = s.Strings("attackEffects", "value").Select(e => Html.Title(e.Replace('-', ' '))).ToList();
        var damageText = string.Join(" plus ", damage) + (effects.Count > 0 ? (damage.Count > 0 ? " plus " : "") + string.Join(" and ", effects) : "");

        var spans = new List<StatSpan>
        {
            new(Ranged(strike) ? "Ranged " : "Melee ", Bold: true),
            new(StatBlockContent.ActionGlyph(1) + " " + strike.Str("name").ToLowerInvariant() + " " + J.Signed(s.Int("bonus", "value") ?? 0) +
                (traits.Count > 0 ? $" ({string.Join(", ", traits)})" : "") + (damageText.Length > 0 ? ", " : "")),
        };
        if (damageText.Length > 0) { spans.Add(new StatSpan(damage.Count > 0 ? "Damage " : "Effect ", Bold: true)); spans.Add(new StatSpan(damageText)); }
        return new StatBodyLine(StatBodyKind.Line, Html.Merge(spans));
    }

    private static StatBodyLine Ability(JsonElement action)
    {
        var s = action.At("system")!.Value;
        var glyph = s.Str("actionType", "value") switch
        {
            "action" => StatBlockContent.ActionGlyph(s.Int("actions", "value") ?? 1),
            "reaction" => StatBlockContent.ActionGlyph(-1),
            "free" => StatBlockContent.ActionGlyph(0),
            _ => "",
        };
        var traits = s.Strings("traits", "value").Select(Trait).ToList();
        var spans = new List<StatSpan> { new(action.Str("name"), Bold: true) };
        if (glyph.Length > 0) spans.Add(new StatSpan(" " + glyph));
        if (traits.Count > 0) spans.Add(new StatSpan($" ({string.Join(", ", traits)})"));
        var text = Html.Inline(s.Str("description", "value"));
        if (text.Count > 0)
        {
            spans.Add(new StatSpan(" "));
            spans.AddRange(text);
        }
        return new StatBodyLine(StatBodyKind.Ability, Html.Merge(spans));
    }

    private static StatBodyLine Spellcasting(JsonElement entry, List<JsonElement> items)
    {
        var s = entry.At("system")!.Value;
        var id = entry.Str("_id");
        var spells = items.Where(i => i.Str("type") == "spell" && i.Str("system", "location", "value") == id).ToList();
        var dc = s.Int("spelldc", "dc");
        var attack = s.Int("spelldc", "value");
        var head = new List<string>();
        if (s.Str("prepared", "value") == "focus") head.Add("1 Focus Point");
        if (dc is { } d && d > 0) head.Add($"DC {d}");
        if (attack is { } a && a != 0) head.Add($"attack {J.Signed(a)}");

        var spans = new List<StatSpan> { new(entry.Str("name") + " ", Bold: true), new(string.Join(", ", head)) };
        var ranked = spells.Select(sp => (Spell: sp, Rank: sp.Int("system", "location", "heightenedLevel") ?? sp.Int("system", "level", "value") ?? 1,
                                         Cantrip: sp.Strings("system", "traits", "value").Contains("cantrip")))
                           .ToList();
        var highest = ranked.Where(r => !r.Cantrip).Select(r => r.Rank).DefaultIfEmpty(1).Max();
        string Ordinal(int n) => n + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
        foreach (var group in ranked.GroupBy(r => (r.Cantrip, Rank: r.Cantrip ? highest : r.Rank)).OrderBy(g => g.Key.Cantrip).ThenByDescending(g => g.Key.Rank))
        {
            spans.Add(new StatSpan("; "));
            spans.Add(new StatSpan(group.Key.Cantrip ? $"Cantrips ({Ordinal(group.Key.Rank)}) " : Ordinal(group.Key.Rank) + " ", Bold: true));
            spans.Add(new StatSpan(string.Join(", ", group.Select(g =>
            {
                var uses = g.Spell.Int("system", "location", "uses", "max");
                return g.Spell.Str("name").ToLowerInvariant() + (uses is > 1 ? $" (×{uses})" : "");
            }).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))));
        }
        return new StatBodyLine(StatBodyKind.Line, Html.Merge(spans));
    }

    // ========================================
    // SPELLS, ITEMS, CONDITIONS
    // ========================================

    private static SrdParagraph P(params StatSpan[] spans) => new(Html.Merge(spans));

    private static List<SrdParagraph> Description(JsonElement item) =>
        Html.Read(item.Str("system", "description", "value")).Select(p => new SrdParagraph(p)).ToList();

    private static SrdParagraph? TraitsLine(JsonElement item)
    {
        var traits = new List<string>();
        var rarity = item.Str("system", "traits", "rarity");
        if (rarity.Length > 0 && rarity != "common") traits.Add(Html.Title(rarity));
        traits.AddRange(item.Strings("system", "traits", "value").Select(t => Html.Title(Trait(t))));
        return traits.Count == 0 ? null : P(new StatSpan("Traits ", Bold: true), new StatSpan(string.Join(", ", traits)));
    }

    public static SrdEntry? Spell(JsonElement item)
    {
        if (item.Str("type") != "spell") return null;
        var s = item.At("system")!.Value;
        var level = s.Int("level", "value") ?? 1;
        var traits = s.Strings("traits", "value").ToList();
        var kind = traits.Contains("cantrip") ? "Cantrip" : traits.Contains("focus") ? "Focus" : s.Str("ritual") is { Length: > 0 } || s.At("ritual") is { ValueKind: JsonValueKind.Object } ? "Ritual" : "Spell";
        var paragraphs = new List<SrdParagraph>();
        if (TraitsLine(item) is { } t) paragraphs.Add(t);
        var traditions = s.Strings("traits", "traditions").ToList();
        if (traditions.Count > 0) paragraphs.Add(P(new StatSpan("Traditions ", Bold: true), new StatSpan(string.Join(", ", traditions))));

        var time = s.Str("time", "value");
        var cast = time switch
        {
            "1" or "2" or "3" => StatBlockContent.ActionGlyph(int.Parse(time, CultureInfo.InvariantCulture)),
            "reaction" => StatBlockContent.ActionGlyph(-1) + " reaction",
            "free" => StatBlockContent.ActionGlyph(0) + " free action",
            _ => time,
        };
        var components = new[] { "focus", "material", "somatic", "verbal" }.Where(c => s.Bool("components", c)).ToList();
        if (cast.Length > 0) paragraphs.Add(P(new StatSpan("Cast ", Bold: true), new StatSpan(cast + (components.Count > 0 ? $" {string.Join(", ", components)}" : ""))));

        var targeting = new List<StatSpan>();
        void Add(string label, string value)
        {
            if (value.Trim().Length == 0) return;
            if (targeting.Count > 0) targeting.Add(new StatSpan("; "));
            targeting.Add(new StatSpan(label + " ", Bold: true));
            targeting.Add(new StatSpan(value.Trim()));
        }
        Add("Range", s.Str("range", "value"));
        var area = s.Int("area", "value") is { } size ? $"{size}-foot {s.Str("area", "type")}" : s.Str("area", "details");
        Add("Area", area);
        Add("Targets", s.Str("target", "value"));
        if (targeting.Count > 0) paragraphs.Add(new SrdParagraph(Html.Merge(targeting)));

        var defense = new List<StatSpan>();
        var save = s.Str("defense", "save", "statistic");
        if (save.Length > 0) Add2(defense, "Defense", (s.Bool("defense", "save", "basic") ? "basic " : "") + Html.Title(save));
        var oldSave = s.Str("save", "value");
        if (save.Length == 0 && oldSave.Length > 0) Add2(defense, "Saving Throw", (s.Str("save", "basic").Length > 0 ? "basic " : "") + Html.Title(oldSave));
        var duration = s.Str("duration", "value");
        if (duration.Length > 0) Add2(defense, "Duration", (s.Bool("duration", "sustained") ? "sustained up to " : "") + duration);
        if (defense.Count > 0) paragraphs.Add(new SrdParagraph(Html.Merge(defense)));

        paragraphs.AddRange(Description(item));
        return new SrdEntry
        {
            Kind = SrdKind.Spell,
            Name = item.Str("name"),
            Summary = $"{kind} {level}" + (traditions.Count > 0 ? " · " + string.Join(", ", traditions) : ""),
            Paragraphs = paragraphs,
        };

        static void Add2(List<StatSpan> spans, string label, string value)
        {
            if (spans.Count > 0) spans.Add(new StatSpan("; "));
            spans.Add(new StatSpan(label + " ", Bold: true));
            spans.Add(new StatSpan(value));
        }
    }

    public static SrdEntry? Item(JsonElement item)
    {
        var type = item.Str("type");
        if (type is not ("weapon" or "armor" or "equipment" or "consumable" or "treasure" or "backpack" or "shield" or "ammo" or "kit")) return null;
        var s = item.At("system")!.Value;
        var level = s.Int("level", "value") ?? 0;
        var rarity = s.Str("traits", "rarity");
        var paragraphs = new List<SrdParagraph>();
        if (TraitsLine(item) is { } t) paragraphs.Add(t);

        var facts = new List<StatSpan>();
        void Add(string label, string value)
        {
            if (value.Trim().Length == 0) return;
            if (facts.Count > 0) facts.Add(new StatSpan("; "));
            facts.Add(new StatSpan(label + " ", Bold: true));
            facts.Add(new StatSpan(value.Trim()));
        }
        var price = string.Join(", ", new[] { "pp", "gp", "sp", "cp" }.Select(c => s.Int("price", "value", c) is { } n and > 0 ? $"{n.ToString("N0", CultureInfo.InvariantCulture)} {c}" : "").Where(x => x.Length > 0));
        Add("Price", price);
        Add("Usage", s.Str("usage", "value").Replace('-', ' '));
        var bulk = s.At("bulk", "value") is { ValueKind: JsonValueKind.Number } b ? b.GetDouble() : (double?)null;
        Add("Bulk", bulk is null ? "" : bulk < 1 && bulk > 0 ? "L" : bulk == 0 ? "—" : bulk.Value.ToString(CultureInfo.InvariantCulture));
        if (facts.Count > 0) paragraphs.Add(new SrdParagraph(Html.Merge(facts)));
        paragraphs.AddRange(Description(item));
        return new SrdEntry
        {
            Kind = SrdKind.MagicItem,
            Name = item.Str("name"),
            Summary = $"Item {level}" + (rarity.Length > 0 && rarity != "common" ? " · " + Html.Title(rarity) : "") + " · " + Html.Title(type),
            Paragraphs = paragraphs,
        };
    }

    public static SrdEntry? Condition(JsonElement item)
    {
        if (item.Str("type") != "condition") return null;
        return new SrdEntry { Kind = SrdKind.Condition, Name = item.Str("name"), Summary = "Condition", Paragraphs = Description(item) };
    }
}

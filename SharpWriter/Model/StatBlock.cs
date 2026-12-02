using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SharpWriter.Model;

/// <summary>The six abilities, in the order a stat block lists them.</summary>
public enum Ability { Str, Dex, Con, Int, Wis, Cha }

/// <summary>One named entry in a stat block's section: a trait, an action, a reaction.</summary>
public sealed record StatEntry(string Name, string Text);

/// <summary>
/// A creature's stat block, as one object in the text (14.2), in the layout
/// of the 2024 rules (SRD 5.2): name; size, type and alignment; AC with
/// initiative, HP, speed; the six abilities, each with its modifier and save;
/// the properties (skills, defences, gear, senses, languages, challenge
/// rating); then traits, actions, bonus actions, reactions and legendary
/// actions. What follows from the numbers — modifiers, saves, initiative, XP
/// and the proficiency bonus — is worked out, never stored, so it cannot go
/// stale. UI-free: <see cref="Lines"/> is what every view and format draws.
/// </summary>
public sealed record StatBlockContent
{
    /// <summary>How it is set: the 2024 box, or DCC's one-paragraph line, which uses the DCC fields below.</summary>
    public StatBlockKind Kind { get; init; } = StatBlockKind.Box;

    public string Name { get; init; } = "Creature";
    public string Size { get; init; } = "Medium";
    public string Type { get; init; } = "Humanoid";
    public string Alignment { get; init; } = "Neutral";

    public int ArmorClass { get; init; } = 10;

    /// <summary>An initiative bonus other than the Dexterity modifier; null to work it out.</summary>
    public int? Initiative { get; init; }

    public int HitPoints { get; init; } = 4;
    public string HitDice { get; init; } = "1d8";
    public string Speed { get; init; } = "30 ft.";

    public int Str { get; init; } = 10;
    public int Dex { get; init; } = 10;
    public int Con { get; init; } = 10;
    public int Int { get; init; } = 10;
    public int Wis { get; init; } = 10;
    public int Cha { get; init; } = 10;

    /// <summary>The saving throws the creature is proficient in, which add its proficiency bonus.</summary>
    public IReadOnlyList<Ability> SaveProficiencies { get; init; } = Array.Empty<Ability>();

    public string Skills { get; init; } = "";
    public string Vulnerabilities { get; init; } = "";
    public string Resistances { get; init; } = "";
    public string Immunities { get; init; } = "";
    public string Gear { get; init; } = "";
    public string Senses { get; init; } = "";
    public string Languages { get; init; } = "";

    /// <summary>The challenge rating as written: "0", "1/8", "1/4", "1/2", "1" to "30".</summary>
    public string ChallengeRating { get; init; } = "1/8";

    /// <summary>The experience it is worth in its lair, when that is more; null for none.</summary>
    public int? LairExperience { get; init; }

    public IReadOnlyList<StatEntry> Traits { get; init; } = Array.Empty<StatEntry>();
    public IReadOnlyList<StatEntry> Actions { get; init; } = Array.Empty<StatEntry>();
    public IReadOnlyList<StatEntry> BonusActions { get; init; } = Array.Empty<StatEntry>();
    public IReadOnlyList<StatEntry> Reactions { get; init; } = Array.Empty<StatEntry>();
    public IReadOnlyList<StatEntry> LegendaryActions { get; init; } = Array.Empty<StatEntry>();

    /// <summary>The paragraph before the legendary actions: how many it has, and when they are used.</summary>
    public string LegendaryIntro { get; init; } = "";

    // ---- DCC's line: with Name, Initiative (Init), ArmorClass (AC), HitDice (HD), Speed (MV), Alignment (AL) ----

    /// <summary>How many appear, as written after the name: "3", "1d6"; empty for one.</summary>
    public string Appearing { get; init; } = "";

    /// <summary>Its attacks as the line gives them: "spear +1 melee (1d8)".</summary>
    public string Attacks { get; init; } = "";

    /// <summary>Hit points as the line gives them: "4 each", "12"; empty to write <see cref="HitPoints"/>.</summary>
    public string HitPointsText { get; init; } = "";

    /// <summary>Its action dice: "1d20", "2d20".</summary>
    public string ActionDice { get; init; } = "1d20";

    /// <summary>Special qualities (SP): "infravision 60'"; empty for none.</summary>
    public string Special { get; init; } = "";

    public int Fort { get; init; }
    public int Ref { get; init; }
    public int Will { get; init; }

    // ---- Pathfinder: with Name, and ChallengeRating (first edition's CR) ----

    /// <summary>A second-edition creature's level: −1 to 25.</summary>
    public int CreatureLevel { get; init; }

    /// <summary>A second-edition creature's traits, as its block heads them: rarity (when not common), size, the rest.</summary>
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The rest of a Pathfinder block, line by line, as the book sets it: each
    /// line's labels bold ("AC 13, touch 12"), headings (first edition's
    /// Defense, Offense…), rules between parts, and abilities. The numbers are
    /// as written, not worked out: Pathfinder's derive from rules a word
    /// processor has no business re-running.
    /// </summary>
    public IReadOnlyList<StatBodyLine> Body { get; init; } = Array.Empty<StatBodyLine>();

    // ========================================
    // WHAT FOLLOWS FROM THE NUMBERS
    // ========================================

    /// <summary>The true minus sign, as the books set negative numbers.</summary>
    public const char Minus = (char)0x2212;

    public int Score(Ability ability) => ability switch
    {
        Ability.Str => Str, Ability.Dex => Dex, Ability.Con => Con,
        Ability.Int => Int, Ability.Wis => Wis, _ => Cha,
    };

    public static int Modifier(int score) => (int)Math.Floor((score - 10) / 2.0);

    public int SaveBonus(Ability ability) =>
        Modifier(Score(ability)) + (SaveProficiencies.Contains(ability) ? ProficiencyBonus : 0);

    public int InitiativeBonus => Initiative ?? Modifier(Dex);

    /// <summary>A bonus as the books write it: +2, +0, −1.</summary>
    public static string Signed(int value) =>
        value < 0 ? Minus + (-value).ToString(CultureInfo.InvariantCulture) : "+" + value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The challenge rating as a number (1/4 is 0.25); 0 when it cannot be read.</summary>
    public double ChallengeValue => ParseRating(ChallengeRating);

    public static double ParseRating(string rating)
    {
        var text = rating.Trim();
        if (text.Contains('/'))
        {
            var parts = text.Split('/');
            return parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) &&
                   double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b > 0 ? a / b : 0;
        }
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? Math.Clamp(value, 0, 30) : 0;
    }

    /// <summary>The challenge ratings there are, lowest first.</summary>
    public static readonly IReadOnlyList<string> Ratings =
        new[] { "0", "1/8", "1/4", "1/2" }.Concat(Enumerable.Range(1, 30).Select(n => n.ToString(CultureInfo.InvariantCulture))).ToList();

    /// <summary>The experience a creature of a challenge rating is worth, from the rules' table.</summary>
    public static int ExperienceFor(double rating) => rating switch
    {
        <= 0 => 10, <= 0.125 => 25, <= 0.25 => 50, <= 0.5 => 100,
        _ => new[] { 200, 450, 700, 1100, 1800, 2300, 2900, 3900, 5000, 5900, 7200, 8400, 10000, 11500, 13000,
                     15000, 18000, 20000, 22000, 25000, 33000, 41000, 50000, 62000, 75000, 90000, 105000, 120000, 135000, 155000 }
             [Math.Clamp((int)rating, 1, 30) - 1],
    };

    public int Experience => ExperienceFor(ChallengeValue);

    /// <summary>The proficiency bonus for a challenge rating: +2 to CR 4, one more every four.</summary>
    public static int ProficiencyFor(double rating) => 2 + Math.Max(0, ((int)Math.Ceiling(Math.Max(rating, 1)) - 1) / 4);

    public int ProficiencyBonus => ProficiencyFor(ChallengeValue);

    // ========================================
    // THE LINES
    // ========================================

    /// <summary>
    /// The stat block as lines, top to bottom, in the 2024 layout: what the
    /// editor, PDF, Word, RTF and LaTeX all set. Empty properties and sections
    /// are left out.
    /// </summary>
    public IReadOnlyList<StatLine> Lines()
    {
        if (Kind == StatBlockKind.Line) return new[] { DccLine() };
        if (Kind is StatBlockKind.Pathfinder1 or StatBlockKind.Pathfinder2) return PathfinderLines();

        var lines = new List<StatLine>
        {
            StatLine.Of(StatLineKind.Name, new StatSpan(Name)),
            StatLine.Of(StatLineKind.Subtitle, new StatSpan($"{Size} {Type}, {Alignment}", Italic: true)),
            StatLine.Rule(),
            StatLine.Of(StatLineKind.Property, new StatSpan("AC ", Bold: true), new StatSpan(ArmorClass.ToString(CultureInfo.InvariantCulture)),
                        new StatSpan("    Initiative ", Bold: true),
                        new StatSpan($"{Signed(InitiativeBonus)} ({10 + InitiativeBonus})")),
            StatLine.Of(StatLineKind.Property, new StatSpan("HP ", Bold: true),
                        new StatSpan(HitPoints.ToString(CultureInfo.InvariantCulture) + (HitDice.Trim().Length > 0 ? $" ({HitDice.Trim()})" : ""))),
            StatLine.Of(StatLineKind.Property, new StatSpan("Speed ", Bold: true), new StatSpan(Speed)),
            StatLine.Rule(),
            new StatLine(StatLineKind.AbilityHeader, Array.Empty<StatSpan>()),
            new StatLine(StatLineKind.Abilities, Array.Empty<StatSpan>(), AbilityRow(Ability.Str, Ability.Dex, Ability.Con)),
            new StatLine(StatLineKind.Abilities, Array.Empty<StatSpan>(), AbilityRow(Ability.Int, Ability.Wis, Ability.Cha)),
            StatLine.Rule(),
        };

        void Property(string label, string value)
        {
            if (value.Trim().Length > 0) lines.Add(StatLine.Of(StatLineKind.Property, new StatSpan(label + " ", Bold: true), new StatSpan(value.Trim())));
        }
        Property("Skills", Skills);
        Property("Vulnerabilities", Vulnerabilities);
        Property("Resistances", Resistances);
        Property("Immunities", Immunities);
        Property("Gear", Gear);
        Property("Senses", Senses);
        Property("Languages", Languages.Trim().Length > 0 ? Languages : "None");
        lines.Add(StatLine.Of(StatLineKind.Property, new StatSpan("CR ", Bold: true),
            new StatSpan($"{ChallengeRating.Trim()} (XP {Experience.ToString("N0", CultureInfo.InvariantCulture)}" +
                         (LairExperience is { } lair ? $", or {lair.ToString("N0", CultureInfo.InvariantCulture)} in lair" : "") +
                         $"; PB {Signed(ProficiencyBonus)})")));

        void Section(string heading, IReadOnlyList<StatEntry> entries, string intro = "")
        {
            if (entries.Count == 0) return;
            lines.Add(StatLine.Of(StatLineKind.SectionHeading, new StatSpan(heading)));
            if (intro.Trim().Length > 0) lines.Add(StatLine.Of(StatLineKind.Entry, new StatSpan(intro.Trim())));
            foreach (var entry in entries)
            {
                var spans = new List<StatSpan>();
                if (entry.Name.Trim().Length > 0) spans.Add(new StatSpan(entry.Name.Trim().TrimEnd('.') + ". ", Bold: true, Italic: true));
                spans.AddRange(WithLabels(entry.Text.Trim()));
                lines.Add(new StatLine(StatLineKind.Entry, spans));
            }
        }
        Section("Traits", Traits);
        Section("Actions", Actions);
        Section("Bonus Actions", BonusActions);
        Section("Reactions", Reactions);
        Section("Legendary Actions", LegendaryActions, LegendaryIntro);
        return lines;
    }

    /// <summary>A bonus as DCC's lines write it, with a plain hyphen: +1, +0, -1.</summary>
    public static string DccSigned(int value) => value < 0 ? value.ToString(CultureInfo.InvariantCulture) : "+" + value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// DCC's stat line: the name (and how many appear) in bold, then Init, Atk,
    /// AC, HD, hp, MV, Act, SP where there are any, SV and AL, as the modules
    /// set it: "Goblin (1d6): Init +1; Atk spear +1 melee (1d8); AC 10; HD 1d6;
    /// hp 4 each; MV 20'; Act 1d20; SP infravision 60'; SV Fort +0, Ref +1,
    /// Will -1; AL C."
    /// </summary>
    private StatLine DccLine()
    {
        var head = Name.Trim() + (Appearing.Trim().Length > 0 ? $" ({Appearing.Trim()})" : "") + ": ";
        var parts = new List<string>
        {
            "Init " + DccSigned(Initiative ?? 0),
            "Atk " + (Attacks.Trim().Length > 0 ? Attacks.Trim() : "none"),
            "AC " + ArmorClass.ToString(CultureInfo.InvariantCulture),
            "HD " + HitDice.Trim(),
            "hp " + (HitPointsText.Trim().Length > 0 ? HitPointsText.Trim() : HitPoints.ToString(CultureInfo.InvariantCulture)),
            "MV " + Speed.Trim(),
            "Act " + ActionDice.Trim(),
        };
        if (Special.Trim().Length > 0) parts.Add("SP " + Special.Trim());
        parts.Add($"SV Fort {DccSigned(Fort)}, Ref {DccSigned(Ref)}, Will {DccSigned(Will)}");
        parts.Add("AL " + Alignment.Trim());
        return new StatLine(StatLineKind.Entry, new[] { new StatSpan(head, Bold: true), new StatSpan(string.Join("; ", parts) + ".") });
    }

    // ========================================
    // PATHFINDER
    // ========================================

    /// <summary>
    /// A Pathfinder block's lines: the name; first edition's CR and XP, or
    /// second edition's level and traits; then the body as written.
    /// </summary>
    private IReadOnlyList<StatLine> PathfinderLines()
    {
        var lines = new List<StatLine> { StatLine.Of(StatLineKind.Name, new StatSpan(Name)) };
        if (Kind == StatBlockKind.Pathfinder1)
        {
            lines.Add(StatLine.Of(StatLineKind.Property, new StatSpan("CR ", Bold: true), new StatSpan(ChallengeRating.Trim()),
                                  new StatSpan("    XP ", Bold: true), new StatSpan(Pathfinder1Experience.ToString("N0", CultureInfo.InvariantCulture))));
        }
        else
        {
            lines.Add(StatLine.Of(StatLineKind.Property, new StatSpan("Creature " + Pf2Signed(CreatureLevel), Bold: true)));
            if (Tags.Count > 0)
                lines.Add(StatLine.Of(StatLineKind.Subtitle, new StatSpan(string.Join("   ", Tags.Select(t => t.ToUpperInvariant())), Bold: true)));
            lines.Add(StatLine.Rule());
        }

        foreach (var line in Body)
        {
            lines.Add(line.Kind switch
            {
                StatBodyKind.Heading => StatLine.Of(StatLineKind.SectionHeading, new StatSpan(line.Text)),
                StatBodyKind.Rule => StatLine.Rule(),
                StatBodyKind.Ability => new StatLine(StatLineKind.Entry, line.Spans),
                _ => new StatLine(StatLineKind.Property, line.Spans),
            });
        }
        return lines;
    }

    /// <summary>A second-edition creature's level as its block writes it: −1, 0, 3.</summary>
    public static string Pf2Signed(int value) => value < 0 ? Minus + (-value).ToString(CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture);

    /// <summary>First edition's experience for a challenge rating, from its Experience Point Awards table.</summary>
    public static int Pathfinder1ExperienceFor(string rating)
    {
        var text = rating.Trim();
        switch (text)
        {
            case "1/8": return 50;
            case "1/6": return 65;
            case "1/4": return 100;
            case "1/3": return 135;
            case "1/2": return 200;
        }
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cr) || cr < 1) return 0;
        // 400 at CR 1; then, two by two, ×1.5 and ×4/3 of it, doubling every two steps.
        var (odd, even) = (400L, 600L);
        for (var c = 3; c <= Math.Min(cr, 40); c += 2) (odd, even) = (odd * 2, even * 2);
        return (int)Math.Min(int.MaxValue, cr % 2 == 1 ? odd : even);
    }

    public int Pathfinder1Experience => Pathfinder1ExperienceFor(ChallengeRating);

    /// <summary>The body as text, a line each, as the Pathfinder editor shows it: **bold** spans, # headings, --- rules, &gt; abilities.</summary>
    public static string BodyText(IEnumerable<StatBodyLine> body) => string.Join("\n", body.Select(line => line.Kind switch
    {
        StatBodyKind.Rule => "---",
        StatBodyKind.Heading => "# " + line.Text,
        _ => (line.Kind == StatBodyKind.Ability ? "> " : "") + string.Concat(line.Spans.Select(s => s.Bold && s.Text.Trim().Length > 0 ? "**" + s.Text + "**" : s.Text)),
    }));

    /// <summary>The body from <see cref="BodyText"/>'s form: a line each, blank lines skipped.</summary>
    public static IReadOnlyList<StatBodyLine> ParseBody(string text)
    {
        var lines = new List<StatBodyLine>();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0) continue;
            if (line.Trim() == "---") { lines.Add(new StatBodyLine(StatBodyKind.Rule, Array.Empty<StatSpan>())); continue; }
            if (line.StartsWith("# ", StringComparison.Ordinal)) { lines.Add(new StatBodyLine(StatBodyKind.Heading, new[] { new StatSpan(line[2..].Trim()) })); continue; }
            var kind = line.StartsWith("> ", StringComparison.Ordinal) ? StatBodyKind.Ability : StatBodyKind.Line;
            if (kind == StatBodyKind.Ability) line = line[2..];
            var spans = new List<StatSpan>();
            var parts = line.Split("**");
            for (var k = 0; k < parts.Length; k++)
                if (parts[k].Length > 0) spans.Add(new StatSpan(parts[k], Bold: k % 2 == 1));
            lines.Add(new StatBodyLine(kind, spans));
        }
        return lines;
    }

    /// <summary>A first-edition goblin, as a starting point to write over.</summary>
    public static StatBlockContent Pathfinder1Sample => new()
    {
        Kind = StatBlockKind.Pathfinder1, Name = "[Creature]", ChallengeRating = "1/3", Size = "", Type = "",
        Body = ParseBody(
            "[NE Small humanoid (goblinoid)]\n**Init** +6; **Senses** darkvision 60 ft.; Perception −1\n# Defense\n" +
            "**AC** 16, touch 13, flat-footed 14 (+2 armor, +2 Dex, +1 shield, +1 size)\n**hp** 6 (1d10+1)\n**Fort** +3, **Ref** +2, **Will** −1\n" +
            "# Offense\n**Speed** 30 ft.\n**Melee** short sword +2 (1d4/19–20)\n**Ranged** short bow +4 (1d4/×3)\n" +
            "# Statistics\n**Str** 11, **Dex** 15, **Con** 12, **Int** 10, **Wis** 9, **Cha** 6\n**Base Atk** +1; **CMB** +0; **CMD** 12\n" +
            "**Feats** Improved Initiative\n**Skills** Ride +10, Stealth +10, Swim +4\n**Languages** Goblin"),
    };

    /// <summary>A second-edition goblin, as a starting point to write over.</summary>
    public static StatBlockContent Pathfinder2Sample => new()
    {
        Kind = StatBlockKind.Pathfinder2, Name = "[Creature]", CreatureLevel = -1, Size = "", Type = "",
        Tags = new[] { "Small", "Goblin", "Humanoid" },
        Body = ParseBody(
            "**Perception** +2; darkvision\n**Languages** Common, Goblin\n**Skills** Acrobatics +5, Athletics +2, Nature +1, Stealth +5\n" +
            "**Str** +0, **Dex** +3, **Con** +1, **Int** +0, **Wis** −1, **Cha** +1\n**Items** dogslicer, leather armor, shortbow (20 arrows)\n---\n" +
            "**AC** 16; **Fort** +5, **Ref** +7, **Will** +3\n**HP** 6\n---\n**Speed** 25 feet\n" +
            "**Melee** " + ActionGlyph(1) + " dogslicer +7 (agile, backstabber, finesse), **Damage** 1d6 slashing\n" +
            "**Ranged** " + ActionGlyph(1) + " shortbow +7 (deadly d10, range increment 60 feet, reload 0), **Damage** 1d6 piercing"),
    };

    /// <summary>
    /// Second edition's action symbols as letters every font has: ◆ for each
    /// action, ◇ for a free action, ⤾ for a reaction.
    /// </summary>
    public static string ActionGlyph(int actions) => actions switch
    {
        -1 => "⤾", 0 => "◇", 1 => "◆", 2 => "◆◆", 3 => "◆◆◆", _ => "",
    };

    /// <summary>A DCC goblin, as a starting point to write over.</summary>
    public static StatBlockContent DccSample => new()
    {
        Kind = StatBlockKind.Line, Name = "Goblin", Appearing = "1d6", Initiative = 1,
        Attacks = "bite +1 melee (1d4) or spear +1 melee (1d8)", ArmorClass = 10, HitDice = "1d6", HitPointsText = "4 each",
        Speed = "20'", ActionDice = "1d20", Special = "infravision 60'", Fort = 0, Ref = 1, Will = -1, Alignment = "C",
        Size = "", Type = "", HitPoints = 4,
    };

    /// <summary>
    /// The labels the 2024 rules set in italic inside an entry — "Melee Attack
    /// Roll:", "Hit:", "Dexterity Saving Throw:", "Failure:", "Trigger:" and the
    /// like — as italic spans, the rest plain.
    /// </summary>
    internal static IReadOnlyList<StatSpan> WithLabels(string text)
    {
        var spans = new List<StatSpan>();
        var at = 0;
        foreach (System.Text.RegularExpressions.Match match in Labels.Matches(text))
        {
            if (match.Index > at) spans.Add(new StatSpan(text[at..match.Index]));
            spans.Add(new StatSpan(match.Value, Italic: true));
            at = match.Index + match.Length;
        }
        if (at < text.Length || spans.Count == 0) spans.Add(new StatSpan(text[at..]));
        return spans;
    }

    private static readonly System.Text.RegularExpressions.Regex Labels = new(
        @"(?<![\w])(Melee or Ranged Attack Roll:|Melee Attack Roll:|Ranged Attack Roll:|Hit or Miss:|Hit:|Miss:|Failure or Success:|First Failure:|Second Failure:|Failure:|Success:|Trigger:|Response:|(Strength|Dexterity|Constitution|Intelligence|Wisdom|Charisma) Saving Throw:)",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private IReadOnlyList<StatAbility> AbilityRow(params Ability[] abilities) =>
        abilities.Select(a => new StatAbility(a.ToString(), Score(a), Signed(Modifier(Score(a))), Signed(SaveBonus(a)))).ToList();

    /// <summary>The stat block as plain text, a line each, for copying to another program.</summary>
    public string PlainText() => string.Join("\n", Lines().Where(l => l.Kind != StatLineKind.Rule).Select(l => l.Kind switch
    {
        StatLineKind.AbilityHeader => "",
        StatLineKind.Abilities => string.Join("   ", l.Abilities!.Select(a => $"{a.Label} {a.Score} {a.Modifier} {a.Save}")),
        _ => l.Text,
    }).Where(t => t.Length > 0));

    // ========================================
    // ENTRIES AS TEXT
    // ========================================

    /// <summary>
    /// A section's entries from text, an entry a line: "Name. What it does."
    /// The name is up to the first full stop; a line without one is an entry
    /// with no name. Blank lines are skipped.
    /// </summary>
    public static IReadOnlyList<StatEntry> ParseEntries(string text) =>
        text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(line =>
        {
            var stop = line.IndexOf(". ", StringComparison.Ordinal);
            return stop > 0 && stop <= 60 ? new StatEntry(line[..stop], line[(stop + 2)..]) : new StatEntry("", line);
        }).ToList();

    /// <summary>A section's entries as text, an entry a line, as <see cref="ParseEntries"/> reads them.</summary>
    public static string EntriesText(IEnumerable<StatEntry> entries) =>
        string.Join("\n", entries.Select(e => e.Name.Length > 0 ? $"{e.Name.TrimEnd('.')}. {e.Text}" : e.Text));

    // ========================================
    // AS A STRING, FOR FILES
    // ========================================

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The stat block as JSON: how DOCX, RTF and LaTeX carry it whole, beside what they show.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>A stat block from <see cref="ToJson"/>; null when the text is not one.</summary>
    public static StatBlockContent? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<StatBlockContent>(json, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>The JSON as base64, for formats whose text cannot hold JSON's characters (a LaTeX argument).</summary>
    public string ToBase64() => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(ToJson()));

    public static StatBlockContent? FromBase64(string text)
    {
        try { return FromJson(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(text.Trim()))); }
        catch (FormatException) { return null; }
    }

    /// <summary>
    /// Two stat blocks are the same when they say the same: the lists are
    /// compared by what is in them, not by which list they are.
    /// </summary>
    public bool Equals(StatBlockContent? other) => other != null && ToJson() == other.ToJson();

    public override int GetHashCode() => ToJson().GetHashCode();

    /// <summary>A goblin warrior, as a starting point to write over.</summary>
    public static StatBlockContent Sample => new()
    {
        Name = "Goblin Warrior", Size = "Small", Type = "Fey (Goblinoid)", Alignment = "Chaotic Neutral",
        ArmorClass = 15, HitPoints = 10, HitDice = "3d6", Speed = "30 ft.",
        Str = 8, Dex = 15, Con = 10, Int = 10, Wis = 8, Cha = 8,
        Skills = "Stealth +6", Gear = "Leather Armor, Scimitar, Shortbow",
        Senses = "Darkvision 60 ft.; Passive Perception 9", Languages = "Common, Goblin", ChallengeRating = "1/4",
        Actions = new[]
        {
            new StatEntry("Scimitar", "Melee Attack Roll: +4, reach 5 ft. Hit: 5 (1d6 + 2) Slashing damage, plus 2 (1d4) Slashing damage if the attack roll had Advantage."),
            new StatEntry("Shortbow", "Ranged Attack Roll: +4, range 80/320 ft. Hit: 5 (1d6 + 2) Piercing damage, plus 2 (1d4) Piercing damage if the attack roll had Advantage."),
        },
        BonusActions = new[] { new StatEntry("Nimble Escape", "The goblin takes the Disengage or Hide action.") },
    };
}

/// <summary>What a line of a stat block is, which decides how it is set.</summary>
public enum StatLineKind
{
    Name,            // the creature's name, large, in the headings' colour
    Subtitle,        // size, type and alignment, in italic
    Rule,            // a thin rule across the block
    Property,        // a bold label and its value: AC, HP, Speed, Skills, CR
    AbilityHeader,   // MOD SAVE over each of the three ability columns
    Abilities,       // three abilities: score, modifier, save
    SectionHeading,  // TRAITS, ACTIONS: small capitals over a rule
    Entry,           // a trait or action: its name in bold italic, then its text
}

public sealed record StatSpan(string Text, bool Bold = false, bool Italic = false);

/// <summary>What a line of a Pathfinder block's body is.</summary>
public enum StatBodyKind
{
    Line,      // a line of labels and values: "AC 13, touch 12, flat-footed 11"
    Heading,   // first edition's Defense, Offense, Statistics, Ecology, Special Abilities
    Rule,      // a rule between parts
    Ability,   // a named ability and what it does
}

/// <summary>A line of a Pathfinder block's body, its spans bold where the book has them.</summary>
public sealed record StatBodyLine(StatBodyKind Kind, IReadOnlyList<StatSpan> Spans)
{
    [JsonIgnore]
    public string Text => string.Concat(Spans.Select(s => s.Text));
}

public sealed record StatAbility(string Label, int Score, string Modifier, string Save);

public sealed record StatLine(StatLineKind Kind, IReadOnlyList<StatSpan> Spans, IReadOnlyList<StatAbility>? Abilities = null)
{
    public static StatLine Of(StatLineKind kind, params StatSpan[] spans) => new(kind, spans);
    public static StatLine Rule() => new(StatLineKind.Rule, Array.Empty<StatSpan>());

    /// <summary>The line's text, its spans run together.</summary>
    public string Text => string.Concat(Spans.Select(s => s.Text));

    /// <summary>A stat block's look, whatever draws it.</summary>
    public const string Background = "#F6F1E3";
    public const string Accent = "#7A200D";
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>Characters of one level in a party: four at 3rd level.</summary>
public sealed record PartyGroup(int Count, int Level);

/// <summary>How hard an encounter is for its party, by the 2024 rules' three categories.</summary>
public enum EncounterDifficulty
{
    /// <summary>No monsters yet.</summary>
    None,
    Low,
    Moderate,
    High,

    /// <summary>More XP than even a high-difficulty budget: likely deadly.</summary>
    BeyondHigh,
}

/// <summary>A monster in an encounter, and how many of it.</summary>
public sealed record EncounterMonster(StatBlockContent Monster, int Count, bool InLair = false)
{
    /// <summary>The XP of one: its lair's when it fights there and has one.</summary>
    public int ExperienceEach => InLair && Monster.LairExperience is { } lair ? lair : Monster.Experience;

    public int Experience => ExperienceEach * Count;
}

/// <summary>
/// Building a combat encounter the 2024 way (SRD 5.2.1, "Combat Encounters"):
/// the party's XP budget is each character's budget for the difficulty wanted,
/// added up, and the encounter is the monsters' XP added up — no multipliers.
/// UI-free.
/// </summary>
public static class EncounterBuilder
{
    /// <summary>The XP Budget per Character table, from SRD 5.2.1: Low, Moderate and High by character level 1–20.</summary>
    private static readonly (int Low, int Moderate, int High)[] Budget =
    {
        (50, 75, 100), (100, 150, 200), (150, 225, 400), (250, 375, 500), (500, 750, 1100),
        (600, 1000, 1400), (750, 1300, 1700), (1000, 1700, 2100), (1300, 2000, 2600), (1600, 2300, 3100),
        (1900, 2900, 4100), (2200, 3700, 4700), (2600, 4200, 5400), (2900, 4900, 6200), (3300, 5400, 7800),
        (3800, 6100, 9800), (4500, 7200, 11700), (5000, 8700, 14200), (5500, 10700, 17200), (6400, 13200, 22000),
    };

    /// <summary>One character's budget at a level (clamped to 1–20).</summary>
    public static (int Low, int Moderate, int High) PerCharacter(int level) => Budget[Math.Clamp(level, 1, 20) - 1];

    /// <summary>The party's budgets: each character's added up.</summary>
    public static (int Low, int Moderate, int High) PartyBudget(IEnumerable<PartyGroup> party)
    {
        var (low, moderate, high) = (0, 0, 0);
        foreach (var group in party.Where(g => g.Count > 0))
        {
            var each = PerCharacter(group.Level);
            low += each.Low * group.Count;
            moderate += each.Moderate * group.Count;
            high += each.High * group.Count;
        }
        return (low, moderate, high);
    }

    public static int TotalExperience(IEnumerable<EncounterMonster> monsters) => monsters.Sum(m => m.Experience);

    /// <summary>
    /// The lowest category whose budget the monsters' XP fits in: up to the Low
    /// budget is Low, up to Moderate is Moderate, up to High is High, and past
    /// that, beyond High.
    /// </summary>
    public static EncounterDifficulty Rate(int experience, (int Low, int Moderate, int High) budget) =>
        experience <= 0 ? EncounterDifficulty.None
        : experience <= budget.Low ? EncounterDifficulty.Low
        : experience <= budget.Moderate ? EncounterDifficulty.Moderate
        : experience <= budget.High ? EncounterDifficulty.High
        : EncounterDifficulty.BeyondHigh;

    public static string Name(EncounterDifficulty difficulty) => difficulty switch
    {
        EncounterDifficulty.None => "No monsters yet",
        EncounterDifficulty.BeyondHigh => "Beyond High",
        _ => difficulty.ToString(),
    };

    private static string Xp(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The party as words: "four 3rd-level characters", "three 5th-level and one 4th-level characters".</summary>
    public static string PartyText(IEnumerable<PartyGroup> party)
    {
        var groups = party.Where(g => g.Count > 0).ToList();
        if (groups.Count == 0) return "no characters";
        var parts = groups.Select(g => $"{Count(g.Count)} {Ordinal(g.Level)}-level").ToList();
        var noun = groups.Sum(g => g.Count) == 1 ? "character" : "characters";
        return (parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1]) + " " + noun;
    }

    private static string Count(int n) => n switch
    {
        1 => "one", 2 => "two", 3 => "three", 4 => "four", 5 => "five", 6 => "six", 7 => "seven", 8 => "eight", 9 => "nine", 10 => "ten",
        _ => n.ToString(CultureInfo.InvariantCulture),
    };

    public static string Ordinal(int n) => n + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    /// <summary>
    /// The encounter summed up, for a DM note: "Encounter (Moderate): 2 Bugbear
    /// Warriors (400 XP) and 1 Goblin Boss (200 XP), 600 XP in all, for four
    /// 3rd-level characters (budgets: Low 600, Moderate 900, High 1,600)."
    /// </summary>
    public static string Summary(IReadOnlyList<PartyGroup> party, IReadOnlyList<EncounterMonster> monsters)
    {
        var budget = PartyBudget(party);
        var total = TotalExperience(monsters);
        var names = monsters.Where(m => m.Count > 0).Select(m =>
            $"{m.Count} {(m.Count == 1 ? m.Monster.Name : Plural(m.Monster.Name))} ({Xp(m.Experience)} XP{(m.InLair && m.Monster.LairExperience != null ? ", in its lair" : "")})").ToList();
        var list = names.Count switch
        {
            0 => "no monsters",
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
        return $"Encounter ({Name(Rate(total, budget))}): {list}, {Xp(total)} XP in all, for {PartyText(party)} " +
               $"(budgets: Low {Xp(budget.Low)}, Moderate {Xp(budget.Moderate)}, High {Xp(budget.High)}).";
    }

    internal static string XpText(int value) => Xp(value);

    /// <summary>A creature's name in the plural, as near as English allows without a dictionary: Wolves, Ogres, Giant Rats.</summary>
    public static string Plural(string name)
    {
        // "Bugbear Warrior" -> "Bugbear Warriors"; a name with a qualifier, as "Swarm of Rats", is left alone.
        if (name.Contains(" of ", StringComparison.Ordinal)) return name;
        if (name.EndsWith("ss", StringComparison.Ordinal)) return name + "es";   // Goblin Bosses
        if (name.EndsWith("s", StringComparison.Ordinal)) return name;
        if (name.EndsWith("olf", StringComparison.Ordinal)) return name[..^1] + "ves";
        if (name.EndsWith("man", StringComparison.Ordinal)) return name[..^3] + "men";
        if (name.EndsWith("y", StringComparison.Ordinal) && name.Length > 1 && !"aeiou".Contains(name[^2])) return name[..^1] + "ies";
        if (name.EndsWith("x", StringComparison.Ordinal) || name.EndsWith("ch", StringComparison.Ordinal) || name.EndsWith("sh", StringComparison.Ordinal)) return name + "es";
        return name + "s";
    }
}

/// <summary>An encounter's difficulty categories and their XP budgets for a party, lowest first.</summary>
public sealed record EncounterBudget(string Name, int Experience);

/// <summary>
/// A game system's way of weighing an encounter against a party (Phase 37):
/// its difficulty categories, each with an XP budget, and what each creature
/// is worth. 5e's is the 2024 rules' (EncounterBuilder); Pathfinder's first
/// edition sets a budget by the party's average level, and its second weighs
/// each creature by its level against the party's. UI-free.
/// </summary>
public abstract class EncounterRules
{
    /// <summary>The budgets for a party, lowest first; none for an empty party.</summary>
    public abstract IReadOnlyList<EncounterBudget> Budgets(IReadOnlyList<PartyGroup> party);

    /// <summary>The XP one of a creature is worth against this party.</summary>
    public abstract int Experience(EncounterMonster monster, IReadOnlyList<PartyGroup> party);

    /// <summary>How a creature's strength is written beside its name: "CR 1/4", "Creature 3".</summary>
    public abstract string Strength(StatBlockContent monster);

    /// <summary>Whether a creature can be worth more in its lair (5e's legendary creatures).</summary>
    public virtual bool HasLairs => false;

    public int Experience(IEnumerable<EncounterMonster> monsters, IReadOnlyList<PartyGroup> party) =>
        monsters.Sum(m => Experience(m, party) * m.Count);

    /// <summary>The lowest category whose budget the XP fits in; past the highest, "Beyond" it; none for no XP.</summary>
    public string Rate(int experience, IReadOnlyList<EncounterBudget> budgets)
    {
        if (experience <= 0) return EncounterBuilder.Name(EncounterDifficulty.None);
        foreach (var budget in budgets) if (experience <= budget.Experience) return budget.Name;
        return budgets.Count == 0 ? "" : "Beyond " + budgets[^1].Name;
    }

    /// <summary>The budgets as one line: "Low 600 · Moderate 900 · High 1,600".</summary>
    public static string BudgetLine(IReadOnlyList<EncounterBudget> budgets) =>
        string.Join(" · ", budgets.Select(b => $"{b.Name} {EncounterBuilder.XpText(b.Experience)}"));

    /// <summary>
    /// The encounter summed up, for a note to the game master: "Encounter
    /// (Moderate): 2 Bugbear Warriors (400 XP) and 1 Goblin Boss (200 XP), 600
    /// XP in all, for four 3rd-level characters (budgets: Low 600, …)."
    /// </summary>
    public string Summary(IReadOnlyList<PartyGroup> party, IReadOnlyList<EncounterMonster> monsters)
    {
        var budgets = Budgets(party);
        var total = Experience(monsters, party);
        var names = monsters.Where(m => m.Count > 0).Select(m =>
            $"{m.Count} {(m.Count == 1 ? m.Monster.Name : EncounterBuilder.Plural(m.Monster.Name))} ({EncounterBuilder.XpText(Experience(m, party) * m.Count)} XP" +
            $"{(HasLairs && m.InLair && m.Monster.LairExperience != null ? ", in its lair" : "")})").ToList();
        var list = names.Count switch
        {
            0 => "no monsters",
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
        return $"Encounter ({Rate(total, budgets)}): {list}, {EncounterBuilder.XpText(total)} XP in all, for {EncounterBuilder.PartyText(party)} " +
               $"(budgets: {string.Join(", ", budgets.Select(b => $"{b.Name} {EncounterBuilder.XpText(b.Experience)}"))}).";
    }

    /// <summary>The rules for a system's stat blocks; null for a system without encounter budgets.</summary>
    public static EncounterRules? For(AdventureSystem system) => system.StatBlocks switch
    {
        StatBlockKind.Box => Dnd5e,
        StatBlockKind.Pathfinder1 => Pathfinder1,
        StatBlockKind.Pathfinder2 => Pathfinder2,
        _ => null,
    };

    public static readonly EncounterRules Dnd5e = new Dnd5eEncounterRules();
    public static readonly EncounterRules Pathfinder1 = new Pathfinder1EncounterRules();
    public static readonly EncounterRules Pathfinder2 = new Pathfinder2EncounterRules();
}

/// <summary>The 2024 rules: each character's budget added up; a creature its CR's XP, or its lair's.</summary>
internal sealed class Dnd5eEncounterRules : EncounterRules
{
    public override IReadOnlyList<EncounterBudget> Budgets(IReadOnlyList<PartyGroup> party)
    {
        if (party.Sum(g => g.Count) == 0) return Array.Empty<EncounterBudget>();
        var (low, moderate, high) = EncounterBuilder.PartyBudget(party);
        return new[] { new EncounterBudget("Low", low), new EncounterBudget("Moderate", moderate), new EncounterBudget("High", high) };
    }

    public override int Experience(EncounterMonster monster, IReadOnlyList<PartyGroup> party) => monster.ExperienceEach;

    public override string Strength(StatBlockContent monster) => "CR " + monster.ChallengeRating;

    public override bool HasLairs => true;
}

/// <summary>
/// Pathfinder's first edition (Core Rulebook, "Building an Adventure"): the
/// party's average level (one more for six or more characters, one fewer for
/// three or fewer) sets the CR of an Easy encounter one below it, Average at
/// it, then Challenging, Hard and Epic one, two and three above; each budget is
/// the XP of its CR, and each creature is worth its CR's XP.
/// </summary>
internal sealed class Pathfinder1EncounterRules : EncounterRules
{
    public static int AverageLevel(IReadOnlyList<PartyGroup> party)
    {
        var count = party.Sum(g => g.Count);
        if (count == 0) return 0;
        var average = (int)Math.Round(party.Sum(g => g.Count * g.Level) / (double)count, MidpointRounding.AwayFromZero);
        return average + (count >= 6 ? 1 : count <= 3 ? -1 : 0);
    }

    /// <summary>The XP of a CR given as a number: below 1, the fractions in turn (0 is 1/2, −1 is 1/3…).</summary>
    public static int ExperienceOf(int rating) => rating >= 1
        ? StatBlockContent.Pathfinder1ExperienceFor(rating.ToString(CultureInfo.InvariantCulture))
        : StatBlockContent.Pathfinder1ExperienceFor(rating switch { 0 => "1/2", -1 => "1/3", -2 => "1/4", -3 => "1/6", _ => "1/8" });

    public override IReadOnlyList<EncounterBudget> Budgets(IReadOnlyList<PartyGroup> party)
    {
        if (party.Sum(g => g.Count) == 0) return Array.Empty<EncounterBudget>();
        var apl = AverageLevel(party);
        return new[] { ("Easy", -1), ("Average", 0), ("Challenging", 1), ("Hard", 2), ("Epic", 3) }
            .Select(d => new EncounterBudget(d.Item1, ExperienceOf(apl + d.Item2))).ToList();
    }

    public override int Experience(EncounterMonster monster, IReadOnlyList<PartyGroup> party) => monster.Monster.Pathfinder1Experience;

    public override string Strength(StatBlockContent monster) => "CR " + monster.ChallengeRating;
}

/// <summary>
/// Pathfinder's second edition (GM Core, "Building Encounters"): for four
/// characters, Trivial 40 XP, Low 60, Moderate 80, Severe 120 and Extreme 160,
/// each 10, 20, 20, 30 or 40 more or less for each character more or fewer; a
/// creature is worth 10 XP four levels below the party up to 160 four above.
/// A party of mixed levels is weighed at the level most of it is.
/// </summary>
internal sealed class Pathfinder2EncounterRules : EncounterRules
{
    public static int PartyLevel(IReadOnlyList<PartyGroup> party) =>
        party.Where(g => g.Count > 0).OrderByDescending(g => g.Count).ThenByDescending(g => g.Level).Select(g => g.Level).FirstOrDefault();

    public static int ExperienceFor(int creatureLevel, int partyLevel) => (creatureLevel - partyLevel) switch
    {
        < -4 => 0, -4 => 10, -3 => 15, -2 => 20, -1 => 30, 0 => 40, 1 => 60, 2 => 80, 3 => 120, _ => 160,
    };

    public override IReadOnlyList<EncounterBudget> Budgets(IReadOnlyList<PartyGroup> party)
    {
        var count = party.Sum(g => g.Count);
        if (count == 0) return Array.Empty<EncounterBudget>();
        var more = count - 4;
        return new[] { ("Trivial", 40, 10), ("Low", 60, 20), ("Moderate", 80, 20), ("Severe", 120, 30), ("Extreme", 160, 40) }
            .Select(d => new EncounterBudget(d.Item1, Math.Max(d.Item3, d.Item2 + d.Item3 * more))).ToList();
    }

    public override int Experience(EncounterMonster monster, IReadOnlyList<PartyGroup> party) =>
        ExperienceFor(monster.Monster.CreatureLevel, PartyLevel(party));

    public override string Strength(StatBlockContent monster) => "Creature " + StatBlockContent.Pf2Signed(monster.CreatureLevel);
}

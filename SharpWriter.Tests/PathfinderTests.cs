using System.IO.Compression;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// Pathfinder's adventure systems (Phase 37): first edition, and second
/// edition before and after its remaster — their looks, stat blocks,
/// encounter budgets, and the libraries of open content bundled with them.
/// </summary>
public class PathfinderTests
{
    public static IEnumerable<object[]> Systems => new[]
    {
        new object[] { "pf1-ogl", StatBlockKind.Pathfinder1 },
        new object[] { "pf2-legacy-ogl", StatBlockKind.Pathfinder2 },
        new object[] { "pf2-remaster-orc", StatBlockKind.Pathfinder2 },
    };

    [Theory]
    [MemberData(nameof(Systems))]
    public void Each_system_has_its_stat_blocks_a_GM_note_and_encounter_budgets(string id, StatBlockKind kind)
    {
        var system = AdventureSystem.Find(id)!;
        Assert.Equal(kind, system.StatBlocks);
        Assert.Equal(AdventureStyles.GmNote, system.NoteStyle);
        Assert.True(system.HasEncounterBudgets);
        Assert.NotNull(EncounterRules.For(system));
        var styles = system.Styles(StyleSheet.CreateDefault(system.BodyFormat));
        Assert.All(system.StyleNames, name => Assert.True(styles.Contains(name), name));
        Assert.Contains(system, AdventureSystem.All);
    }

    [Theory]
    [MemberData(nameof(Systems))]
    public void Each_template_is_a_module_with_a_stat_block_of_its_kind(string id, StatBlockKind kind)
    {
        var template = AdventureSystem.Find(id)!.Template(PageSetup.Default);
        Assert.Equal(id, template.Adventure?.System);
        var blocks = template.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsStatBlock).Select(r => r.StatBlock!).ToList();
        Assert.Equal(kind, Assert.Single(blocks).Kind);
        Assert.Contains("[Adventure Title]", template.GetText());
        Assert.Equal(2, template.PageSetup.Columns);
    }

    [Theory]
    [InlineData("1/8", 50)]
    [InlineData("1/3", 135)]
    [InlineData("1", 400)]
    [InlineData("2", 600)]
    [InlineData("3", 800)]
    [InlineData("10", 9600)]
    [InlineData("20", 307200)]
    [InlineData("25", 1638400)]
    public void First_edition_experience_follows_its_table(string rating, int xp) =>
        Assert.Equal(xp, StatBlockContent.Pathfinder1ExperienceFor(rating));

    [Fact]
    public void First_edition_budgets_are_the_XP_of_CRs_around_the_average_party_level()
    {
        var rules = EncounterRules.Pathfinder1;
        var four = rules.Budgets(new[] { new PartyGroup(4, 3) });
        Assert.Equal(new[] { ("Easy", 600), ("Average", 800), ("Challenging", 1200), ("Hard", 1600), ("Epic", 2400) }, four.Select(b => (b.Name, b.Experience)));
        Assert.Equal(1200, rules.Budgets(new[] { new PartyGroup(6, 3) })[1].Experience);   // six or more: one level more
        Assert.Equal(600, rules.Budgets(new[] { new PartyGroup(3, 3) })[1].Experience);    // three or fewer: one less
        var ogres = new[] { new EncounterMonster(StatBlockContent.Pathfinder1Sample with { ChallengeRating = "3" }, 2) };
        Assert.Equal(1600, rules.Experience(ogres, new[] { new PartyGroup(4, 3) }));
        Assert.Equal("Hard", rules.Rate(1600, four));
        Assert.Equal("Beyond Epic", rules.Rate(5000, four));
    }

    [Fact]
    public void Second_edition_budgets_and_creature_XP_follow_the_party()
    {
        var rules = EncounterRules.Pathfinder2;
        Assert.Equal(new[] { 40, 60, 80, 120, 160 }, rules.Budgets(new[] { new PartyGroup(4, 3) }).Select(b => b.Experience));
        Assert.Equal(new[] { 50, 80, 100, 150, 200 }, rules.Budgets(new[] { new PartyGroup(5, 3) }).Select(b => b.Experience));
        Assert.Equal(new[] { 30, 40, 60, 90, 120 }, rules.Budgets(new[] { new PartyGroup(3, 3) }).Select(b => b.Experience));

        var party = new[] { new PartyGroup(4, 3) };
        int Xp(int level) => rules.Experience(new EncounterMonster(StatBlockContent.Pathfinder2Sample with { CreatureLevel = level }, 1), party);
        Assert.Equal(new[] { 0, 10, 20, 40, 80, 160, 160 }, new[] { -2, -1, 1, 3, 5, 7, 9 }.Select(Xp));
        Assert.Equal("Moderate", rules.Rate(80, rules.Budgets(party)));
        Assert.Equal("Creature 3", rules.Strength(StatBlockContent.Pathfinder2Sample with { CreatureLevel = 3 }));
    }

    [Fact]
    public void An_encounter_note_names_the_systems_categories()
    {
        var party = new[] { new PartyGroup(4, 1) };
        var goblins = new[] { new EncounterMonster(StatBlockContent.Pathfinder2Sample with { Name = "Goblin Warrior", CreatureLevel = -1 }, 3) };
        var note = EncounterRules.Pathfinder2.Summary(party, goblins);
        Assert.Equal("Encounter (Low): 3 Goblin Warriors (60 XP), 60 XP in all, for four 1st-level characters " +
                     "(budgets: Trivial 40, Low 60, Moderate 80, Severe 120, Extreme 160).", note);
    }

    [Fact]
    public void The_body_text_reads_back_as_it_was_written()
    {
        foreach (var sample in new[] { StatBlockContent.Pathfinder1Sample, StatBlockContent.Pathfinder2Sample })
        {
            var text = StatBlockContent.BodyText(sample.Body);
            Assert.Equal(text, StatBlockContent.BodyText(StatBlockContent.ParseBody(text)));
            Assert.Equal(sample.Body.Select(l => (l.Kind, l.Text)), StatBlockContent.ParseBody(text).Select(l => (l.Kind, l.Text)));
        }
        var parsed = StatBlockContent.ParseBody("# Defense\n**AC** 13, touch 12\n---\n> **Ferocity (Ex)** It fights on.");
        Assert.Equal(new[] { StatBodyKind.Heading, StatBodyKind.Line, StatBodyKind.Rule, StatBodyKind.Ability }, parsed.Select(l => l.Kind));
        Assert.True(parsed[1].Spans[0] is { Text: "AC", Bold: true });
    }

    [Fact]
    public void A_Pathfinder_block_is_set_as_its_book_sets_it_and_keeps_through_JSON()
    {
        var first = StatBlockContent.Pathfinder1Sample.Lines();
        Assert.Equal(StatLineKind.Name, first[0].Kind);
        Assert.Equal("CR 1/3    XP 135", first[1].Text);
        Assert.Contains(first, l => l.Kind == StatLineKind.SectionHeading && l.Text == "Defense");

        var second = StatBlockContent.Pathfinder2Sample.Lines();
        Assert.Equal("Creature −1", second[1].Text);
        Assert.Equal("SMALL   GOBLIN   HUMANOID", second[2].Text);
        Assert.Contains(second, l => l.Text.Contains("◆ dogslicer +7"));

        foreach (var block in new[] { StatBlockContent.Pathfinder1Sample, StatBlockContent.Pathfinder2Sample })
            Assert.Equal(block, StatBlockContent.FromJson(block.ToJson()));
    }

    // ---- the bundled libraries --------------------------------------------

    private static SrdLibrary Library(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SharpWriter", "Assets", file))) dir = dir.Parent;
        Assert.NotNull(dir);
        using var zip = new GZipStream(File.OpenRead(Path.Combine(dir!.FullName, "SharpWriter", "Assets", file)), CompressionMode.Decompress);
        return SrdLibrary.FromJson(new StreamReader(zip).ReadToEnd());
    }

    [Theory]
    [InlineData("pathfinder-1e.json.gz", "pf1-ogl", StatBlockKind.Pathfinder1, false)]
    [InlineData("pathfinder-2e-legacy.json.gz", "pf2-legacy-ogl", StatBlockKind.Pathfinder2, false)]
    [InlineData("pathfinder-2e-remaster.json.gz", "pf2-remaster-orc", StatBlockKind.Pathfinder2, true)]
    public void Each_library_has_every_kind_and_carries_its_licence(string file, string system, StatBlockKind kind, bool orc)
    {
        var library = Library(file);
        Assert.Equal(system, library.System);
        foreach (var k in Enum.GetValues<SrdKind>()) Assert.True(library.Entries.Count(e => e.Kind == k) >= 30, $"{k}: {library.Entries.Count(e => e.Kind == k)}");
        Assert.All(library.Entries.Where(e => e.Kind == SrdKind.Monster), e => Assert.Equal(kind, e.Monster!.Kind));
        Assert.All(library.Entries, e => Assert.False(string.IsNullOrWhiteSpace(e.Name)));

        // The OGL whole, with its section 15; the ORC's attributions where there are any.
        Assert.Contains(library.Licence, l => l == "# OPEN GAME LICENSE Version 1.0a");
        Assert.Contains(library.Licence, l => l == "# 15. COPYRIGHT NOTICE");
        Assert.Contains(library.Licence, l => l.StartsWith("Open Game License v 1.0a Copyright 2000, Wizards of the Coast", StringComparison.Ordinal));
        Assert.Equal(orc, library.Licence.Contains("# ORC License: Attribution"));
        Assert.True(library.Licence.Count(l => l.Contains("Paizo", StringComparison.Ordinal) && l.Contains('©')) >= 5);

        // In a document: the credit, then the licence, a paragraph each.
        var paragraphs = library.CreditParagraphs(StyleSheet.CreateDefault());
        Assert.Equal(1 + library.Licence.Count, paragraphs.Count);
        Assert.StartsWith(orc ? "This product is licensed under the ORC License" : "This work includes Open Game Content", paragraphs[0].Text);
    }

    [Fact]
    public void Libraries_take_no_lore_and_no_adventure_or_setting_books()
    {
        // A creature's lore (Foundry's notes) is never kept: the goblin warrior's opens "The frontline fighters".
        var remaster = Library("pathfinder-2e-remaster.json.gz");
        var goblin = remaster.Entries.Single(e => e.Name == "Goblin Warrior").Monster!;
        Assert.DoesNotContain("frontline fighters", goblin.PlainText());

        // First edition's descriptions stop at DESCRIPTION: the goblin dog's opens "Loathed by men and beasts".
        var first = Library("pathfinder-1e.json.gz");
        Assert.DoesNotContain("Loathed by", first.Entries.Single(e => e.Name == "Goblin Dog").Monster!.PlainText());

        // Nothing from an Adventure Path's, Society's or setting book's notices.
        foreach (var library in new[] { remaster, first, Library("pathfinder-2e-legacy.json.gz") })
            Assert.DoesNotContain(library.Licence, l => l.Contains("Adventure Path", StringComparison.Ordinal) || l.Contains("Lost Omens", StringComparison.Ordinal) ||
                                                      l.Contains("Society", StringComparison.Ordinal) || l.Contains("Campaign Setting", StringComparison.Ordinal));
    }
}

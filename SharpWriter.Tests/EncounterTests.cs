using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>The encounter builder's arithmetic (14.4), against the SRD 5.2.1's own worked examples.</summary>
public class EncounterTests
{
    static readonly Lazy<SrdLibrary> Library = new(() =>
        SrdLibrary.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "srd-5.2.1.json"))));

    static StatBlockContent Monster(string name) => Library.Value.Entries.Single(e => e.Name == name).Monster!;

    [Theory]
    [InlineData(1, 50, 75, 100)]
    [InlineData(3, 150, 225, 400)]
    [InlineData(5, 500, 750, 1100)]
    [InlineData(10, 1600, 2300, 3100)]
    [InlineData(15, 3300, 5400, 7800)]
    [InlineData(20, 6400, 13200, 22000)]
    public void Each_characters_budget_is_the_tables(int level, int low, int moderate, int high) =>
        Assert.Equal((low, moderate, high), EncounterBuilder.PerCharacter(level));

    [Fact]
    public void Levels_past_the_table_are_held_to_it()
    {
        Assert.Equal(EncounterBuilder.PerCharacter(1), EncounterBuilder.PerCharacter(0));
        Assert.Equal(EncounterBuilder.PerCharacter(20), EncounterBuilder.PerCharacter(25));
    }

    [Fact]
    public void Example_one_low_for_four_first_level_characters_is_200_and_each_suggestion_fits()
    {
        var party = new[] { new PartyGroup(4, 1) };
        var budget = EncounterBuilder.PartyBudget(party);
        Assert.Equal(200, budget.Low);

        foreach (var encounter in new[]
        {
            new[] { new EncounterMonster(Monster("Bugbear Warrior"), 1) },
            new[] { new EncounterMonster(Monster("Giant Wasp"), 2) },
            new[] { new EncounterMonster(Monster("Giant Rat"), 6) },
        })
            Assert.Equal(EncounterDifficulty.Low, EncounterBuilder.Rate(EncounterBuilder.TotalExperience(encounter), budget));

        Assert.Equal(200, EncounterBuilder.TotalExperience(new[] { new EncounterMonster(Monster("Bugbear Warrior"), 1) }));
        Assert.Equal(150, EncounterBuilder.TotalExperience(new[] { new EncounterMonster(Monster("Giant Rat"), 6) }));
    }

    [Fact]
    public void Example_two_moderate_for_five_third_level_characters_is_1125() =>
        Assert.Equal(1125, EncounterBuilder.PartyBudget(new[] { new PartyGroup(5, 3) }).Moderate);

    [Fact]
    public void Example_three_high_for_six_fifteenth_level_characters_is_46800() =>
        Assert.Equal(46800, EncounterBuilder.PartyBudget(new[] { new PartyGroup(6, 15) }).High);

    [Fact]
    public void A_mixed_party_adds_each_characters_budget()
    {
        var budget = EncounterBuilder.PartyBudget(new[] { new PartyGroup(3, 5), new PartyGroup(1, 4) });
        Assert.Equal((3 * 500 + 250, 3 * 750 + 375, 3 * 1100 + 500), budget);
    }

    [Theory]
    [InlineData(0, EncounterDifficulty.None)]
    [InlineData(1, EncounterDifficulty.Low)]
    [InlineData(600, EncounterDifficulty.Low)]
    [InlineData(601, EncounterDifficulty.Moderate)]
    [InlineData(900, EncounterDifficulty.Moderate)]
    [InlineData(1600, EncounterDifficulty.High)]
    [InlineData(1601, EncounterDifficulty.BeyondHigh)]
    public void An_encounter_is_rated_by_the_lowest_budget_it_fits(int xp, EncounterDifficulty expected) =>
        Assert.Equal(expected, EncounterBuilder.Rate(xp, EncounterBuilder.PartyBudget(new[] { new PartyGroup(4, 3) })));

    [Fact]
    public void A_monster_in_its_lair_is_worth_its_lair_xp()
    {
        var aboleth = Monster("Aboleth");
        Assert.Equal(5900, new EncounterMonster(aboleth, 1).Experience);
        Assert.Equal(7200, new EncounterMonster(aboleth, 1, InLair: true).Experience);
        Assert.Equal(200, new EncounterMonster(Monster("Bugbear Warrior"), 1, InLair: true).Experience);   // none of its own: its usual XP
    }

    [Fact]
    public void The_summary_says_it_all()
    {
        var party = new[] { new PartyGroup(4, 3) };
        var monsters = new[] { new EncounterMonster(Monster("Bugbear Warrior"), 2), new EncounterMonster(Monster("Goblin Boss"), 1) };
        // 600 XP is just inside the Low budget of 600.
        Assert.Equal("Encounter (Low): 2 Bugbear Warriors (400 XP) and 1 Goblin Boss (200 XP), 600 XP in all, for four 3rd-level characters " +
                     "(budgets: Low 600, Moderate 900, High 1,600).",
                     EncounterBuilder.Summary(party, monsters));
    }

    [Fact]
    public void Parties_and_plurals_read_as_English()
    {
        Assert.Equal("four 3rd-level characters", EncounterBuilder.PartyText(new[] { new PartyGroup(4, 3) }));
        Assert.Equal("three 5th-level and one 4th-level characters", EncounterBuilder.PartyText(new[] { new PartyGroup(3, 5), new PartyGroup(1, 4) }));
        Assert.Equal("one 11th-level character", EncounterBuilder.PartyText(new[] { new PartyGroup(1, 11) }));
        Assert.Equal(new[] { "1st", "2nd", "3rd", "4th", "11th", "12th", "13th", "21st" }, new[] { 1, 2, 3, 4, 11, 12, 13, 21 }.Select(EncounterBuilder.Ordinal));
        Assert.Equal("Wolves", EncounterBuilder.Plural("Wolf"));
        Assert.Equal("Giant Rats", EncounterBuilder.Plural("Giant Rat"));
        Assert.Equal("Harpies", EncounterBuilder.Plural("Harpy"));
        Assert.Equal("Goblin Bosses", EncounterBuilder.Plural("Goblin Boss"));
        Assert.Equal("Swarm of Rats", EncounterBuilder.Plural("Swarm of Rats"));
        Assert.Equal("Merfolk Skirmishers", EncounterBuilder.Plural("Merfolk Skirmisher"));
    }

    [Fact]
    public void The_party_is_kept_with_the_adventure()
    {
        var document = AdventureSystem.Dnd5e.NewDocument(PageSetup.Default);
        document.Adventure = document.Adventure! with { Party = new[] { new PartyGroup(5, 2), new PartyGroup(1, 3) } };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal(document.Adventure, back.Adventure);
        Assert.Equal(new[] { new PartyGroup(5, 2), new PartyGroup(1, 3) }, back.Adventure!.Party);
        Assert.NotEqual(document.Adventure, document.Adventure with { Party = new[] { new PartyGroup(4, 2) } });
    }
}

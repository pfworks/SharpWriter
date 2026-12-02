using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>The bundled SRD 5.2.1 library (14.3), as tools/srd made it from the PDF.</summary>
public class SrdLibraryTests
{
    static readonly Lazy<SrdLibrary> Library = new(() =>
        SrdLibrary.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "srd-5.2.1.json"))));

    static SrdEntry Entry(string name) => Library.Value.Entries.Single(e => e.Name == name);

    [Fact]
    public void Every_kind_is_there_in_full()
    {
        var counts = Library.Value.Entries.GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(330, counts[SrdKind.Monster]);
        Assert.Equal(339, counts[SrdKind.Spell]);
        Assert.Equal(258, counts[SrdKind.MagicItem]);
        Assert.Equal(15, counts[SrdKind.Condition]);
        Assert.Equal("SRD 5.2.1", Library.Value.Source);
        Assert.Contains("Creative Commons Attribution 4.0", Library.Value.Credit);
    }

    [Fact]
    public void Names_are_unique_within_a_kind()
    {
        foreach (var kind in Library.Value.Entries.GroupBy(e => e.Kind))
            Assert.Equal(kind.Count(), kind.Select(e => e.Name).Distinct().Count());
    }

    [Fact]
    public void The_conditions_are_the_rules_fifteen()
    {
        var names = Library.Value.Entries.Where(e => e.Kind == SrdKind.Condition).Select(e => e.Name).OrderBy(n => n);
        Assert.Equal(new[] { "Blinded", "Charmed", "Deafened", "Exhaustion", "Frightened", "Grappled", "Incapacitated", "Invisible",
                             "Paralyzed", "Petrified", "Poisoned", "Prone", "Restrained", "Stunned", "Unconscious" }, names);
    }

    [Fact]
    public void A_monster_is_read_field_by_field()
    {
        var aboleth = Entry("Aboleth").Monster!;
        Assert.Equal(("Large", "Aberration", "Lawful Evil"), (aboleth.Size, aboleth.Type, aboleth.Alignment));
        Assert.Equal((17, 150, "20d10 + 40", "10 ft., Swim 40 ft."), (aboleth.ArmorClass, aboleth.HitPoints, aboleth.HitDice, aboleth.Speed));
        Assert.Equal(new[] { 21, 9, 15, 18, 15, 18 }, new[] { aboleth.Str, aboleth.Dex, aboleth.Con, aboleth.Int, aboleth.Wis, aboleth.Cha });
        Assert.Equal(new[] { Ability.Dex, Ability.Con, Ability.Int, Ability.Wis }, aboleth.SaveProficiencies);
        Assert.Equal(7, aboleth.InitiativeBonus);
        Assert.Equal(("10", 7200), (aboleth.ChallengeRating, aboleth.LairExperience));
        Assert.Equal(8, aboleth.SaveBonus(Ability.Int));
        Assert.Equal(new[] { "Amphibious", "Eldritch Restoration", "Legendary Resistance (3/Day, or 4/Day in Lair)", "Mucus Cloud", "Probing Telepathy" },
                     aboleth.Traits.Select(t => t.Name));
        Assert.Equal("The aboleth makes one Tentacle attack.", aboleth.LegendaryActions[0].Text);
        Assert.StartsWith("Legendary Action Uses: 3 (4 in Lair).", aboleth.LegendaryIntro);
        Assert.Contains(aboleth.Lines(), l => l.Text == "CR 10 (XP 5,900, or 7,200 in lair; PB +4)");
    }

    [Fact]
    public void Words_broken_over_lines_are_joined_again()
    {
        var text = string.Join(" ", Library.Value.Entries.Where(e => e.Monster != null)
            .SelectMany(e => e.Monster!.Traits.Concat(e.Monster.Actions)).Select(a => a.Text));
        Assert.DoesNotContain("pro- ", text);
        Assert.Contains("aboleth learns the creature", Entry("Aboleth").Monster!.Traits.Single(t => t.Name == "Probing Telepathy").Text);
    }

    [Fact]
    public void The_goblin_warrior_is_the_sample_written_from_it()
    {
        var goblin = Entry("Goblin Warrior").Monster!;
        var sample = StatBlockContent.Sample;
        Assert.Equal((sample.ArmorClass, sample.HitPoints, sample.HitDice, sample.ChallengeRating), (goblin.ArmorClass, goblin.HitPoints, goblin.HitDice, goblin.ChallengeRating));
        Assert.Equal(new[] { sample.Str, sample.Dex, sample.Con, sample.Int, sample.Wis, sample.Cha }, new[] { goblin.Str, goblin.Dex, goblin.Con, goblin.Int, goblin.Wis, goblin.Cha });
    }

    [Fact]
    public void Every_monster_has_a_rating_and_something_to_do_and_survives_a_file()
    {
        foreach (var entry in Library.Value.Entries.Where(e => e.Kind == SrdKind.Monster))
        {
            var monster = entry.Monster!;
            Assert.Contains(monster.ChallengeRating, StatBlockContent.Ratings);
            Assert.True(monster.Actions.Count + monster.Reactions.Count + monster.BonusActions.Count > 0, entry.Name);
            Assert.True(monster.Equals(StatBlockContent.FromJson(monster.ToJson())), entry.Name);
            Assert.All(new[] { monster.Str, monster.Dex, monster.Con, monster.Int, monster.Wis, monster.Cha }, score => Assert.InRange(score, 1, 30));
        }
    }

    [Fact]
    public void A_spell_keeps_its_labels_bold_and_its_paragraphs()
    {
        var fireball = Entry("Fireball");
        Assert.Equal("Level 3 Evocation (Sorcerer, Wizard)", fireball.Summary);
        Assert.Equal("Casting Time: ", fireball.Paragraphs[0].Spans[0].Text);
        Assert.True(fireball.Paragraphs[0].Spans[0].Bold);
        Assert.Equal("Casting Time: Action", fireball.Paragraphs[0].Text);
        Assert.Equal("Duration: Instantaneous", fireball.Paragraphs[3].Text);
        Assert.StartsWith("Using a Higher-Level Spell Slot.", fireball.Paragraphs[^1].Text);
        Assert.Contains("taking 8d6 Fire damage on a failed save", fireball.Paragraphs[4].Text);
    }

    [Fact]
    public void An_item_has_its_type_and_rarity()
    {
        Assert.Equal("Wondrous Item, Rare (Requires Attunement)", Entry("Boots of Speed").Summary);
        Assert.Equal(3, Entry("Bag of Holding").Paragraphs.Count);
    }

    [Fact]
    public void Search_puts_names_that_start_with_it_first_then_names_containing_it_then_text()
    {
        var found = Library.Value.Search("fire");
        Assert.StartsWith("Fire", found[0].Name);
        var firstContaining = found.ToList().FindIndex(e => !e.Name.StartsWith("Fire", StringComparison.OrdinalIgnoreCase));
        Assert.True(found.Skip(firstContaining).TakeWhile(e => e.Name.Contains("fire", StringComparison.OrdinalIgnoreCase)).Any());
        Assert.Contains(found, e => !e.Name.Contains("fire", StringComparison.OrdinalIgnoreCase));   // found in the text

        var spells = Library.Value.Search("fire", new HashSet<SrdKind> { SrdKind.Spell });
        Assert.All(spells, e => Assert.Equal(SrdKind.Spell, e.Kind));
        Assert.Equal("Fireball", Library.Value.Search("fireball")[0].Name);
        Assert.Contains(Library.Value.Search("dragon red"), e => e.Name == "Adult Red Dragon");
        Assert.Equal(Library.Value.Entries.Count, Library.Value.Search("").Count);
    }

    [Fact]
    public void An_entry_goes_into_a_document_as_a_heading_its_summary_and_its_paragraphs()
    {
        var styles = AdventureSystem.Dnd5e.Styles(StyleSheet.CreateDefault(AdventureSystem.Dnd5e.BodyFormat));
        var paragraphs = SrdLibrary.ToParagraphs(Entry("Fireball"), styles);
        Assert.Equal("Heading 3", paragraphs[0].Format.StyleName);
        Assert.Equal("Fireball", paragraphs[0].Text);
        Assert.True(paragraphs[1].Runs[0].Format.Italic);
        Assert.True(paragraphs[2].Runs[0].Format.Bold);
        Assert.False(paragraphs[2].Runs[1].Format.Bold);
        Assert.Equal(2 + Entry("Fireball").Paragraphs.Count, paragraphs.Count);
    }

    [Fact]
    public void The_credit_is_known_once_it_is_in()
    {
        var document = new TextDocument(new[] { new Paragraph("A tale.", CharacterFormat.Default) });
        Assert.False(Library.Value.IsCredited(document));
        var credited = new TextDocument(new[] { new Paragraph("A tale.", CharacterFormat.Default), Library.Value.CreditParagraph(document.Styles) });
        Assert.True(Library.Value.IsCredited(credited));
        Assert.True(credited.Paragraphs[1].Runs[0].Format.Italic);
    }
}

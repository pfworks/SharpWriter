using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 46.1: list definitions, counted as Word counts them; plain lists as they always were.</summary>
public class ListDefinitionTests
{
    private static Paragraph Item(string text, ListDefinition definition, int level = 0, int? startAt = null) =>
        new(new[] { new Run(text) }, ListNumbering.Stamp(ParagraphFormat.Default, definition, level) with { ListStartAt = startAt });

    private static Paragraph Plain(string text, ListKind kind, int level = 0) =>
        new(new[] { new Run(text) }, ParagraphFormat.Default with { List = kind, ListLevel = level });

    private static IReadOnlyList<string> Markers(params Paragraph[] paragraphs) => ListNumbering.ComputeMarkers(paragraphs, StyleSheet.CreateDefault());

    [Fact]
    public void The_default_scheme_shows_what_plain_lists_always_have()
    {
        var plain = Markers(Plain("a", ListKind.Number), Plain("b", ListKind.Number, 1), Plain("c", ListKind.Number, 2), Plain("d", ListKind.Number),
                            Plain("e", ListKind.Bullet), Plain("f", ListKind.Bullet, 1), Plain("g", ListKind.Bullet, 2));
        Assert.Equal(new[] { "1.", "a.", "i.", "2.", "•", "◦", "▪" }, plain);
        var defined = Markers(Item("a", ListLibrary.DefaultNumbers), Item("b", ListLibrary.DefaultNumbers, 1), Item("c", ListLibrary.DefaultNumbers, 2),
                              Item("d", ListLibrary.DefaultNumbers), Item("e", ListLibrary.DefaultBullets), Item("f", ListLibrary.DefaultBullets, 1), Item("g", ListLibrary.DefaultBullets, 2));
        Assert.Equal(plain, defined);
        // And stands where plain items do: 24 points a level, the number right-aligned 6 before the text.
        var level = ListLibrary.DefaultNumbers.Level(1);
        Assert.Equal((48.0, 42.0, ListNumberAlign.Right), (level.TextAt, level.NumberAt, level.Align));
        Assert.Equal(Plain("x", ListKind.Number, 1).Format.EffectiveIndentLeft, Item("x", ListLibrary.DefaultNumbers, 1).Format.EffectiveIndentLeft);
    }

    [Fact]
    public void Legal_numbering_each_level_all_the_numbers_above_a_deeper_level_starting_again()
    {
        var d = ListLibrary.Legal;
        Assert.Equal(new[] { "1.", "1.1.", "1.2.", "1.2.1.", "2.", "2.1.", "3." },
                     Markers(Item("a", d), Item("b", d, 1), Item("c", d, 1), Item("d", d, 2), Item("e", d), Item("f", d, 1), Item("g", d)));
    }

    [Fact]
    public void A_defined_list_counts_on_across_other_paragraphs_a_plain_one_ends()
    {
        var d = ListLibrary.Outline;
        Assert.Equal(new[] { "1.", "", "2." }, Markers(Item("a", d), new Paragraph("between"), Item("b", d)));
        Assert.Equal(new[] { "1.", "", "1." }, Markers(Plain("a", ListKind.Number), new Paragraph("between"), Plain("b", ListKind.Number)));
    }

    [Fact]
    public void Restart_and_set_value_and_the_count_goes_on_from_there()
    {
        var d = ListLibrary.Outline;
        Assert.Equal(new[] { "1.", "2.", "1.", "2.", "5.", "6." },
                     Markers(Item("a", d), Item("b", d), Item("c", d, startAt: 1), Item("d", d), Item("e", d, startAt: 5), Item("f", d)));
    }

    [Fact]
    public void Articles_and_sections_legal_numbers_from_a_roman_level()
    {
        var d = ListLibrary.Articles;
        Assert.Equal(new[] { "Article I.", "Section 1.01", "(a)", "(b)", "Section 1.02", "Article II.", "Section 2.01" },
                     Markers(Item("a", d), Item("b", d, 1), Item("c", d, 2), Item("d", d, 2), Item("e", d, 1), Item("f", d), Item("g", d, 1)));
    }

    [Fact]
    public void Two_definitions_count_apart_and_a_bullet_has_its_font()
    {
        var markers = ListNumbering.Compute(new[] { Item("a", ListLibrary.Outline), Item("b", ListLibrary.WordBullets, 1), Item("c", ListLibrary.Outline) }, StyleSheet.CreateDefault());
        Assert.Equal(new[] { "1.", "o", "2." }, markers.Select(m => m.Text));
        Assert.Equal("Courier New", markers[1].Font);
        Assert.Equal(36 + 18, markers[1].NumberAt);
    }

    [Fact]
    public void Stamping_sets_kind_level_and_indent_unlisting_clears_them()
    {
        var f = ListNumbering.Stamp(ParagraphFormat.Default with { IndentLeft = 10 }, ListLibrary.WordBullets, 2);
        Assert.Equal((ListKind.Bullet, 2, "word-bullets", (double?)108), (f.List, f.ListLevel, f.ListId, f.ListTextAt));
        Assert.Equal(118, f.EffectiveIndentLeft);
        var none = ListNumbering.Unlisted(f with { ListStartAt = 3 });
        Assert.Equal((ListKind.None, (string?)null, (int?)null, (double?)null), (none.List, none.ListId, none.ListStartAt, none.ListTextAt));
        Assert.Equal(10, none.EffectiveIndentLeft);
    }

    [Fact]
    public void A_definition_of_the_document_s_own_is_kept_by_the_sheet_and_swdoc()
    {
        var own = ListLibrary.Legal with { Id = "mine", Levels = ListLibrary.Legal.Levels.Select((l, i) => i == 0 ? l with { Pattern = "Part %1:", Style = ListNumberStyle.UpperLetter } : l).ToList() };
        var sheet = StyleSheet.CreateDefault().WithList(own).With(new ParagraphStyle { Name = "Extra" });
        Assert.Same(own, sheet.List("mine"));
        Assert.Same(ListLibrary.Articles, sheet.List("word-article"));   // built in, never stored
        Assert.Null(sheet.List("nothing"));

        var document = new TextDocument(new[] { Item("a", own), Item("b", own, 1), Item("c", own, startAt: 4) }) { Styles = sheet };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal("Part %1:", back.Styles.List("mine")!.Level(0).Pattern);
        Assert.True(back.Styles.List("mine")!.Equivalent(own));
        Assert.Equal(new[] { "Part A:", "A.1.", "Part D:" }, back.ListMarkers());
        Assert.Equal(4, back.Paragraphs[2].Format.ListStartAt);
        Assert.Equal(own.Level(1).TextAt, back.Paragraphs[1].Format.ListTextAt);
    }

    [Fact]
    public void A_list_style_and_its_lists_are_kept_by_swdoc()
    {
        var style = ListLibrary.Outline with { Id = ListLibrary.StylePrefix + "Clauses", Name = "Clauses" };
        var use = style with { Id = style.Id + "~1" };
        Assert.True(ListLibrary.IsListStyle(style));
        Assert.False(ListLibrary.IsListStyle(use));
        Assert.False(ListLibrary.IsListStyle(ListLibrary.Outline));
        var document = new TextDocument(new[] { Item("a", use) }) { Styles = StyleSheet.CreateDefault().WithList(style).WithList(use) };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal("Clauses", back.Styles.List(style.Id)!.Name);
        Assert.Equal("Clauses", back.Styles.List(back.Paragraphs[0].Format.ListId)!.Name);
        Assert.Equal(new[] { "1." }, back.ListMarkers());
    }

    [Fact]
    public void An_unknown_definition_falls_back_to_the_plain_count()
    {
        var lost = new Paragraph(new[] { new Run("a") }, ParagraphFormat.Default with { List = ListKind.Number, ListId = "gone" });
        Assert.Equal(new[] { "1." }, Markers(lost));
    }
}

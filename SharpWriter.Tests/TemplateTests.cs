using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Templates (Phase 21): the built-in ones, a document made from a template file, placeholders.</summary>
public class TemplateTests
{
    static readonly PageSetup Page = PageSetup.Default;
    static readonly CharacterFormat Mine = CharacterFormat.Default with { FontFamily = "Cascadia Mono", FontSize = 13 };

    [Fact]
    public void Every_built_in_template_makes_a_document_that_saves_and_opens_again()
    {
        Assert.Equal("Blank Document", Templates.BuiltIn[0].Name);
        foreach (var template in Templates.BuiltIn)
        {
            var d = template.Make(Page, Mine);
            Assert.True(d.Paragraphs.Count > 0, template.Name);
            var back = DocumentFile.Deserialize(DocumentFile.Serialize(d));
            Assert.Equal(d.GetText(), back.GetText());
            if (template.Name != "Blank Document") Assert.NotNull(Templates.FirstPlaceholder(d));
        }
    }

    [Theory]
    [InlineData("5e Adventure", "dnd5e-srd5.2", StatBlockKind.Box, AdventureStyles.DmNote, "A1. [Area Name]")]
    [InlineData("DCC Adventure", "dcc-rpg", StatBlockKind.Line, AdventureStyles.JudgeNote, "Area 1-1—[Area Name]")]
    public void An_adventure_template_is_a_whole_module_in_its_systems_look(string name, string system, StatBlockKind kind, string note, string firstArea)
    {
        var d = Templates.BuiltIn.First(t => t.Name == name).Make(Page, Mine);
        var styles = d.Paragraphs.Select(p => p.Format.StyleName).ToList();

        Assert.Equal(system, d.Adventure?.System);
        Assert.Equal(2, d.Sections().Count);                                   // the opening across the page, then the columns
        Assert.Equal(1, d.Sections()[0].Setup.Columns);
        Assert.Equal(2, d.Sections()[1].Setup.Columns);
        Assert.Equal(SectionStart.Continuous, d.Sections()[1].Start);
        Assert.Equal("[Adventure Title]", d.GetText(Templates.FirstPlaceholder(d)!.Value.Start, Templates.FirstPlaceholder(d)!.Value.Length));
        Assert.Equal(AdventureSystem.Find(system)!.BodyFormat.FontFamily, d.Styles.Get(StyleSheet.NormalStyle).Character.FontFamily);

        // Its parts: areas, boxed text, the system's note, a sidebar, and a creature in the system's form.
        Assert.Equal(firstArea, d.Paragraphs.First(p => p.Format.StyleName == AdventureStyles.Area).Text);
        Assert.True(styles.Count(s => s == AdventureStyles.Area) >= 2);
        Assert.Contains(AdventureStyles.ReadAloud, styles);
        Assert.Contains(note, styles);
        Assert.Contains(AdventureStyles.SidebarHeading, styles);
        Assert.Contains(AdventureStyles.Sidebar, styles);
        Assert.Equal(kind, d.Paragraphs.SelectMany(p => p.Runs).Single(r => r.IsStatBlock).StatBlock!.Kind);

        // Nothing in it but placeholders and headings: no game's reference text.
        foreach (var p in d.Paragraphs.Where(p => p.Text.Length > 0 && !p.Runs.Any(r => r.IsObject) && !p.Format.StyleName.StartsWith("Heading")))
            Assert.Contains("[", p.Text);
    }

    [Fact]
    public void Blank_is_in_the_users_font_and_the_others_in_their_own()
    {
        Assert.Equal("Cascadia Mono", Templates.BuiltIn[0].Make(Page, Mine).Styles.Get(StyleSheet.NormalStyle).Character.FontFamily);
        Assert.Equal("Georgia", Templates.BuiltIn.First(t => t.Name == "Letter").Make(Page, Mine).Styles.Get(StyleSheet.NormalStyle).Character.FontFamily);
    }

    [Fact]
    public void The_templates_carry_what_they_promise()
    {
        TextDocument Make(string name) => Templates.BuiltIn.First(t => t.Name == name).Make(Page, Mine);

        var report = Make("Report");
        Assert.Single(report.Paragraphs.SelectMany(p => p.Runs), r => r.Toc != null);
        Assert.Contains(report.Paragraphs, p => p.Format.StyleName == "Heading 2");

        var essay = Make("Essay");
        Assert.Equal("[Surname] " + PageFields.Page, essay.FinalSection.Header.Right);
        Assert.All(essay.Paragraphs, p => Assert.Equal(2.0, p.Format.LineSpacing));

        var meeting = Make("Meeting Notes");
        var table = Assert.Single(meeting.Tables());
        Assert.Equal("Action", meeting.Paragraphs[table.Cell(0, 0)[0]].Text);
        Assert.Equal("By when", meeting.Paragraphs[table.Cell(0, 2)[0]].Text);
        Assert.Contains(meeting.Paragraphs, p => p.Format.List == ListKind.Number);
    }

    [Fact]
    public void A_document_from_a_template_file_keeps_everything_but_its_history()
    {
        var template = TextDocument.FromText("Text");
        template.Properties = new DocumentProperties { Title = "Kept", Author = "Gone", Created = DateTime.Now, Modified = DateTime.Now, LastModifiedBy = "Gone" };
        var made = Templates.FromTemplate(template);
        Assert.Equal(new DocumentProperties { Title = "Kept" }, made.Properties);
    }

    [Theory]
    [InlineData("Dear [name],", 5, 6)]
    [InlineData("No placeholder here.", -1, 0)]
    [InlineData("A [ split\nacross ] lines, then [this]", 31, 6)]   // a bracket across paragraphs is no placeholder
    public void The_first_placeholder_is_found(string text, int start, int length)
    {
        var found = Templates.FirstPlaceholder(TextDocument.FromText(text));
        Assert.Equal(start < 0 ? null : (start, length), found);
    }

    [Theory]
    [InlineData("My letter", "My letter.swdot")]
    [InlineData("a/b:c", "a-b-c.swdot")]
    [InlineData("  ", "Template.swdot")]
    public void A_template_is_named_for_a_file(string name, string file) => Assert.Equal(file, Templates.FileName(name));
}

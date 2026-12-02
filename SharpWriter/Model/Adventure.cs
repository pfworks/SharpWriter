using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// What makes a document an adventure: the game system it is written for.
/// The document keeps it (in .swdoc, and as a document variable in DOCX and
/// RTF), and with it gets the system's styles, its page, and the Adventure menu.
/// </summary>
public sealed record AdventureSettings
{
    /// <summary>The document variable naming an adventure's system in DOCX and RTF, which Word keeps and shows nowhere.</summary>
    public const string DocumentVariable = "SharpWriter.Adventure";

    /// <summary>The <see cref="AdventureSystem.Id"/> the adventure is written for.</summary>
    public string System { get; init; } = AdventureSystem.Dnd5e.Id;

    /// <summary>The party the adventure is for, as the encounter builder last had it; null until it is set.</summary>
    public IReadOnlyList<PartyGroup>? Party { get; init; }

    /// <summary>Equal when the system and the party are: the party compared by what is in it.</summary>
    public bool Equals(AdventureSettings? other) =>
        other != null && System == other.System &&
        (Party == null ? other.Party == null : other.Party != null && Party.SequenceEqual(other.Party));

    public override int GetHashCode() => HashCode.Combine(System, Party?.Count ?? -1);

    /// <summary>The system itself; an unknown id (a newer #Writer's) is read as 5e.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public AdventureSystem Definition => AdventureSystem.Find(System) ?? AdventureSystem.Dnd5e;
}

/// <summary>The paragraph styles an adventure adds, by name, whatever its system.</summary>
public static class AdventureStyles
{
    /// <summary>Boxed text the game master reads out to the players.</summary>
    public const string ReadAloud = "Read-Aloud";

    /// <summary>A shaded panel set apart from the text: background, a variant rule.</summary>
    public const string Sidebar = "Sidebar";
    public const string SidebarHeading = "Sidebar Heading";

    /// <summary>Advice to the game master, marked by a bar in the margin: 5e's name for it.</summary>
    public const string DmNote = "DM Note";

    /// <summary>The same, as DCC calls its game master the judge.</summary>
    public const string JudgeNote = "Judge Note";

    /// <summary>The same, as Pathfinder calls its game master the GM.</summary>
    public const string GmNote = "GM Note";

    /// <summary>A keyed area of a map: "A1. Guard Room".</summary>
    public const string Area = "Area";

    /// <summary>5e's adventure styles; a system's own are <see cref="AdventureSystem.StyleNames"/>.</summary>
    public static readonly IReadOnlyList<string> All = new[] { ReadAloud, Sidebar, SidebarHeading, DmNote, Area };
}

/// <summary>How a system sets a creature's statistics.</summary>
public enum StatBlockKind
{
    /// <summary>The 2024 rules' shaded box: name, type, AC and HP, the ability table, the sections.</summary>
    Box,

    /// <summary>DCC's run-on paragraph: "Goblin (3): Init +1; Atk spear +1 melee (1d8); AC 10; … AL C."</summary>
    Line,

    /// <summary>Pathfinder's first edition: CR and XP, then Defense, Offense, Statistics and the rest, each under its heading.</summary>
    Pathfinder1,

    /// <summary>Pathfinder's second edition: the creature's level, its traits, then its lines in three parts between rules.</summary>
    Pathfinder2,
}

/// <summary>
/// A game system adventures can be written for: its look (styles, page) and
/// the credit its open licence asks for. D&amp;D 5e (SRD 5.2) is the first;
/// others (DCC) are added as further instances, so nothing outside this
/// class may assume there is only one.
/// </summary>
public sealed class AdventureSystem
{
    public string Id { get; }

    /// <summary>The name shown to the user: "D&amp;D 5e (SRD 5.2)".</summary>
    public string Name { get; }

    /// <summary>The attribution the system's licence requires wherever its reference content is used.</summary>
    public string Credit { get; }

    private readonly Func<StyleSheet, CharacterFormat, StyleSheet> _styles;
    private readonly Func<PageSetup, PageSetup> _page;

    private AdventureSystem(string id, string name, string credit,
                            Func<StyleSheet, CharacterFormat, StyleSheet> styles, Func<PageSetup, PageSetup> page)
    {
        Id = id;
        Name = name;
        Credit = credit;
        _styles = styles;
        _page = page;
    }

    /// <summary>The body text a new adventure is written in.</summary>
    public CharacterFormat BodyFormat { get; private init; } = CharacterFormat.Default;

    /// <summary>What the system calls the style for notes to the game master.</summary>
    public string NoteStyle { get; private init; } = AdventureStyles.DmNote;

    /// <summary>The adventure styles this system adds, in the order its menu lists them.</summary>
    public IReadOnlyList<string> StyleNames => new[] { AdventureStyles.ReadAloud, AdventureStyles.Area, AdventureStyles.Sidebar, AdventureStyles.SidebarHeading, NoteStyle };

    /// <summary>Whether the rules give encounter budgets for the encounter builder to weigh against.</summary>
    public bool HasEncounterBudgets { get; private init; }

    /// <summary>How the system sets a creature's statistics.</summary>
    public StatBlockKind StatBlocks { get; private init; } = StatBlockKind.Box;

    /// <summary>A new adventure's placeholder text: who it is for, its first area, its boxed text, the note under it.</summary>
    public (string ForWhom, string Area, string ReadAloud, string Note) Skeleton { get; private init; } =
        ("An adventure for four to five characters of 3rd level.", "A1. Entrance",
         "Read this aloud when the characters arrive.", "What the Dungeon Master needs to know about this area.");

    /// <summary>A style sheet with the system's look: its headings restyled and the adventure styles added.</summary>
    public StyleSheet Styles(StyleSheet basis) => _styles(basis, BodyFormat);

    /// <summary>A new adventure's page: the system's columns and margins on the user's paper.</summary>
    public PageSetup Page(PageSetup basis) => _page(basis);

    /// <summary>
    /// A document's paragraphs as they become an adventure in this system, and
    /// its new style sheet. Every paragraph follows its style's new look by
    /// delta: text and paragraph formatting the user set themselves stays.
    /// </summary>
    public (List<Paragraph> Paragraphs, StyleSheet Styles) Restyle(TextDocument document)
    {
        var styles = Styles(document.Styles);
        var paragraphs = document.Paragraphs.Select(p => Restyled(p, document.Styles, styles)).ToList();
        return (paragraphs, styles);
    }

    private static Paragraph Restyled(Paragraph paragraph, StyleSheet before, StyleSheet after)
    {
        var name = paragraph.Format.StyleName;
        var (old, now) = (before.Get(name), after.Get(name));
        var runs = paragraph.Runs.Select(r => r.WithFormat(StyleSheet.Restamp(r.Format, old.Character, now.Character))).ToList();
        return new Paragraph(runs, StyleSheet.RestampParagraph(paragraph.Format, old.Paragraph, now.Paragraph));
    }

    /// <summary>
    /// A new adventure: the system's styles and page, and
    /// a skeleton to write over — a title, the line saying who it is for, an
    /// introduction, and a first keyed area with its boxed text.
    /// </summary>
    public TextDocument NewDocument(PageSetup page)
    {
        var styles = Styles(StyleSheet.CreateDefault(BodyFormat));
        Paragraph Styled(string style, string text)
        {
            var definition = styles.Get(style);
            return new Paragraph(text.Length == 0 ? new List<Run>() : new List<Run> { new(text, definition.Character) },
                                 StyleSheet.ApplyTo(ParagraphFormat.Default, definition));
        }

        // The title and the line under it across the page, in a section of one
        // column; the adventure itself in the system's columns, continuing on
        // the same page.
        var columns = Page(page);
        var opening = new SectionFormat { Setup = columns with { Columns = 1 }, Break = SectionStart.Continuous };
        var forWhom = Styled(StyleSheet.NormalStyle, Skeleton.ForWhom);

        var document = new TextDocument(new[]
        {
            Styled("Title", "Untitled Adventure"),
            forWhom.WithFormat(forWhom.Format with { SectionEnd = opening, Alignment = ParagraphAlignment.Center }),
            Styled("Heading 1", "Introduction"),
            Styled(StyleSheet.NormalStyle, "What the adventure is about, and how the characters become involved."),
            Styled("Heading 1", "Chapter 1"),
            Styled(AdventureStyles.Area, Skeleton.Area),
            Styled(AdventureStyles.ReadAloud, Skeleton.ReadAloud),
            Styled(StyleSheet.NormalStyle, Skeleton.Note),
            Styled(StyleSheet.NormalStyle, ""),
        })
        {
            Styles = styles,
            Adventure = new AdventureSettings { System = Id },
        };
        document.PageSetup = columns;
        return document;
    }

    /// <summary>
    /// The system's template (File ▸ New from Template): a whole module's
    /// outline to write over, in the system's look — an opening across the
    /// page, then the adventure in its columns, each part as its modules set
    /// it out, with boxed text, notes, a sidebar and a creature's statistics
    /// in the system's own form. Every word of it is a [placeholder]: no
    /// game's reference text is in it.
    /// </summary>
    public TextDocument Template(PageSetup page)
    {
        var styles = Styles(StyleSheet.CreateDefault(BodyFormat));
        var paragraphs = new List<Paragraph>();
        void Add(string style, string text, Func<ParagraphFormat, ParagraphFormat>? format = null)
        {
            var definition = styles.Get(style);
            var paragraphFormat = StyleSheet.ApplyTo(ParagraphFormat.Default, definition);
            paragraphs.Add(new Paragraph(text.Length == 0 ? new List<Run>() : new List<Run> { new(text, definition.Character) },
                                         format == null ? paragraphFormat : format(paragraphFormat)));
        }
        void Text(string text) => Add(StyleSheet.NormalStyle, text);
        void Bullet(string text) => Add(StyleSheet.NormalStyle, text, f => f with { List = ListKind.Bullet });
        void Numbered(string text) => Add(StyleSheet.NormalStyle, text, f => f with { List = ListKind.Number });
        void Creature(StatBlockContent block) =>
            paragraphs.Add(new Paragraph(new[] { Run.ForStatBlock(block, styles.Get(StyleSheet.NormalStyle).Character) },
                                         StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(StyleSheet.NormalStyle))));

        // The opening, across the page.
        var columns = Page(page);
        var opening = new SectionFormat { Setup = columns with { Columns = 1 }, Break = SectionStart.Continuous };
        Add("Title", "[Adventure Title]");
        Add(StyleSheet.NormalStyle, StatBlocks == StatBlockKind.Line
                ? "[A Level 0 adventure for 15" + (char)0x2013 + "20 0-level characters]"
                : StatBlocks is StatBlockKind.Pathfinder1 or StatBlockKind.Pathfinder2
                    ? "[An adventure for four 1st-level characters]"
                    : "[An adventure for four to five characters of 3rd level]",
            f => f with { Alignment = ParagraphAlignment.Center, SectionEnd = opening });

        if (StatBlocks is StatBlockKind.Pathfinder1 or StatBlockKind.Pathfinder2)
        {
            // A Pathfinder module: background and summary, getting started, then parts with keyed areas, creatures, and rewards.
            var second = StatBlocks == StatBlockKind.Pathfinder2;
            Add("Heading 1", "Adventure Background");
            Text("[What happened before the characters arrive, and who is behind it.]");
            Add("Heading 1", "Adventure Summary");
            Text("[The adventure in a paragraph: where it begins, what the characters face, and how it ends.]");
            Add("Heading 1", "Getting Started");
            Text("[How the characters become involved.]");
            Add(AdventureStyles.ReadAloud, "[Read or paraphrase this to begin.]");
            Add(AdventureStyles.SidebarHeading, "[Running This Adventure]");
            Add(AdventureStyles.Sidebar, "[Advice for the GM: what to read first, and how to adjust for a stronger or weaker party.]");
            Add("Heading 1", "Part 1: [Name]");
            Text("[Where the characters are, and what they find there.]");
            Add(AdventureStyles.Area, "A1. [Area Name]");
            Add(AdventureStyles.ReadAloud, "[Read this aloud when the characters arrive.]");
            Text("[What the GM needs to know about this area.]");
            Add(AdventureStyles.Area, "A2. [Area Name]" + (second ? "    [Moderate 1]" : ""));
            Add(AdventureStyles.ReadAloud, "[Read this aloud when the characters enter.]");
            Text(second ? "[Creatures: what is here, and what it does when the characters arrive.]" : "[Creature: what is here, and its tactics.]");
            Creature(second ? StatBlockContent.Pathfinder2Sample : StatBlockContent.Pathfinder1Sample);
            Add(NoteStyle, "[A tip for running this fight.]");
            Text(second ? "[Treasure: what the characters find, and where.]" : "[Treasure: what the characters find, and where.]");
            Text(second ? "[XP Award: the experience for overcoming this area.]" : "[Development: what happens next.]");
            Add("Heading 1", "Concluding the Adventure");
            Text("[How it ends, what the characters' choices change, and what may follow.]");
            Add("Heading 1", "Appendix");
            Text("[New creatures, items, spells and handouts.]");
        }
        else if (StatBlocks == StatBlockKind.Line)
        {
            // A DCC module: the judge's introduction, the start read to the players, keyed areas level by level.
            Add("Heading 1", "Introduction");
            Text("[What this adventure is: where it happens, what the characters face, and how long it runs.]");
            Add(NoteStyle, "[A word to the judge: what makes this adventure deadly, and how to run it at the table.]");
            Add("Heading 2", "Background");
            Text("[What happened here long ago, and what stirs now.]");
            Add("Heading 2", "Player Start");
            Add(AdventureStyles.ReadAloud, "[Read or paraphrase this to the players to begin: where they are, and why.]");
            Add("Heading 1", "[Level 1: Name of the Place]");
            Text("[What the characters find when they arrive: the lie of the land, the light, the sounds.]");
            Add(AdventureStyles.Area, "Area 1-1" + (char)0x2014 + "[Area Name]");
            Add(AdventureStyles.ReadAloud, "[What the characters see, hear and smell as they enter.]");
            Text("[What the judge needs to know: what is hidden here, and what happens if the characters search, touch or open things.]");
            Add(AdventureStyles.Area, "Area 1-2" + (char)0x2014 + "[Area Name]");
            Add(AdventureStyles.ReadAloud, "[What the characters see as they enter.]");
            Text("[The creatures here, and what they do when the characters arrive:]");
            Creature(new StatBlockContent
            {
                Kind = StatBlockKind.Line, Name = "[Creature]", Appearing = "[3]", Initiative = 0, Attacks = "[weapon] +0 melee (1d6)",
                ArmorClass = 10, HitDice = "1d6", HitPointsText = "[4 each]", Speed = "30'", ActionDice = "1d20",
                Special = "[special qualities]", Fort = 0, Ref = 0, Will = 0, Alignment = "[C]",
            });
            Add(AdventureStyles.SidebarHeading, "[A Sidebar]");
            Add(AdventureStyles.Sidebar, "[Something the judge will want close by: a table of random results, a trap's workings, or a patron's bargain.]");
            Add("Heading 2", "Treasure");
            Text("[What the characters can carry away, and what it is worth.]");
            Add("Heading 1", "Concluding the Adventure");
            Text("[How it ends, what becomes of the survivors, and what may follow.]");
            Add("Heading 1", "Appendix");
            Text("[New creatures, magic items, spells and handouts.]");
        }
        else
        {
            // A 5e module: the Dungeon Master's introduction, then parts with keyed areas, and the end.
            Add("Heading 1", "Introduction");
            Text("[What this adventure is about, in a paragraph: where it happens, the threat, and what the characters can gain.]");
            Add("Heading 2", "Adventure Background");
            Text("[What happened before the characters arrive, and who is behind it.]");
            Add("Heading 2", "Adventure Synopsis");
            Numbered("[Part 1: what the characters do first.]");
            Numbered("[Part 2: what they discover.]");
            Numbered("[Part 3: how it comes to a head.]");
            Add("Heading 2", "Adventure Hooks");
            Bullet("[A reason for the characters to become involved.]");
            Bullet("[Another, for a different kind of party.]");
            Add(AdventureStyles.SidebarHeading, "[Running This Adventure]");
            Add(AdventureStyles.Sidebar, "[Advice for the Dungeon Master: what to read first, and how to adjust for a stronger or weaker party.]");
            Add("Heading 1", "Part 1: [Name]");
            Text("[Where the characters are, and what they find there.]");
            Add("Heading 2", "General Features");
            Text("[What holds throughout: light, ceilings, doors, sounds and smells.]");
            Add(AdventureStyles.Area, "A1. [Area Name]");
            Add(AdventureStyles.ReadAloud, "[Read this aloud when the characters arrive.]");
            Text("[What the Dungeon Master needs to know about this area.]");
            Add(NoteStyle, "[A tip for running this area.]");
            Add(AdventureStyles.Area, "A2. [Area Name]");
            Add(AdventureStyles.ReadAloud, "[Read this aloud when the characters enter.]");
            Text("[The creatures here, and what they do:]");
            Creature(new StatBlockContent
            {
                Name = "[Creature Name]", Size = "[Medium]", Type = "[Humanoid]", Alignment = "[Neutral]",
                ArmorClass = 12, HitPoints = 11, HitDice = "2d8 + 2", Speed = "30 ft.",
                Str = 12, Dex = 14, Con = 12, Int = 10, Wis = 10, Cha = 10,
                Senses = "[Passive Perception 10]", Languages = "[Common]", ChallengeRating = "1/2",
                Traits = new[] { new StatEntry("[Trait]", "[What the creature can always do.]") },
                Actions = new[] { new StatEntry("[Attack]", "[Melee Attack Roll: +4, reach 5 ft. Hit: 5 (1d6 + 2) Slashing damage.]") },
            });
            Add("Heading 2", "Treasure");
            Text("[What the characters find, and where.]");
            Add("Heading 1", "Conclusion");
            Text("[How the adventure ends, what the characters' choices change, and the experience, treasure and favours they earn.]");
        }

        var document = new TextDocument(paragraphs)
        {
            Styles = styles,
            Adventure = new AdventureSettings { System = Id },
        };
        document.PageSetup = columns;
        return document;
    }

    public static IReadOnlyList<AdventureSystem> All => new[] { Dnd5e, Dcc, Pathfinder1, Pathfinder2Legacy, Pathfinder2Remaster };

    public static AdventureSystem? Find(string? id) => All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    // ========================================
    // D&D 5E, SRD 5.2
    // ========================================

    private const string Serif = "Palatino Linotype";
    private const string Sans = "Segoe UI";
    private const string Rust = "#58180D";   // the headings' dark red, as the books have it

    /// <summary>Dungeons &amp; Dragons fifth edition, from the System Reference Document 5.2.1 (the 2024 rules).</summary>
    public static readonly AdventureSystem Dnd5e = new(
        "dnd5e-srd5.2",
        "D&D 5e (SRD 5.2)",
        "This work includes material from the System Reference Document 5.2.1 (\"SRD 5.2.1\") by Wizards of the Coast LLC, " +
        "available at https://www.dndbeyond.com/srd. The SRD 5.2.1 is licensed under the Creative Commons Attribution 4.0 " +
        "International License, available at https://creativecommons.org/licenses/by/4.0/legalcode.",
        Dnd5eStyles,
        page => page with { MarginLeft = 54, MarginRight = 54, MarginTop = 54, MarginBottom = 54, Columns = 2, ColumnSpacing = 18 })
    {
        BodyFormat = CharacterFormat.Default with { FontFamily = Serif, FontSize = 10.5 },
        HasEncounterBudgets = true,
    };

    private static StyleSheet Dnd5eStyles(StyleSheet basis, CharacterFormat body)
    {
        CharacterFormat Heading(double size) => body with { FontFamily = Serif, FontSize = size, Bold = true, Foreground = Rust };
        var sans = body with { FontFamily = Sans, FontSize = 9.5 };
        ParagraphFormat Spaced(double before, double after) => ParagraphFormat.Default with { SpaceBefore = before, SpaceAfter = after };

        var readAloud = new ParagraphBox { Fill = "#EEE5CE", Border = "#9C2B1B", BorderWidth = 2.25, Edges = BoxEdges.Left };
        var sidebar = new ParagraphBox { Fill = "#E0E5C1", Border = Rust, BorderWidth = 1.5, Edges = BoxEdges.TopBottom };
        var note = new ParagraphBox { Border = Rust, BorderWidth = 2, Edges = BoxEdges.Left };

        var styles = new[]
        {
            new ParagraphStyle { Name = StyleSheet.NormalStyle, Character = body, Paragraph = Spaced(0, 6) },
            new ParagraphStyle { Name = "Title", Character = Heading(28), OutlineLevel = 1, NextStyle = StyleSheet.NormalStyle,
                                 Paragraph = Spaced(0, 14) with { Alignment = ParagraphAlignment.Center } },
            new ParagraphStyle { Name = "Heading 1", Character = Heading(20), Paragraph = Spaced(14, 6) with { KeepWithNext = true, KeepTogether = true }, OutlineLevel = 1, NextStyle = StyleSheet.NormalStyle },
            new ParagraphStyle { Name = "Heading 2", Character = Heading(15), Paragraph = Spaced(12, 4) with { KeepWithNext = true, KeepTogether = true }, OutlineLevel = 2, NextStyle = StyleSheet.NormalStyle },
            new ParagraphStyle { Name = "Heading 3", Character = Heading(12.5), Paragraph = Spaced(10, 3) with { KeepWithNext = true, KeepTogether = true }, OutlineLevel = 3, NextStyle = StyleSheet.NormalStyle },
            new ParagraphStyle
            {
                Name = AdventureStyles.ReadAloud, Character = body, NextStyle = AdventureStyles.ReadAloud,
                Paragraph = Spaced(9, 9) with { IndentLeft = 12, IndentRight = 10, Box = readAloud },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.SidebarHeading, Character = sans with { FontSize = 11, Bold = true }, NextStyle = AdventureStyles.Sidebar,
                Paragraph = Spaced(9, 9) with { IndentLeft = 10, IndentRight = 10, Box = sidebar },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.Sidebar, Character = sans, NextStyle = AdventureStyles.Sidebar,
                Paragraph = Spaced(9, 9) with { IndentLeft = 10, IndentRight = 10, Box = sidebar },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.DmNote, Character = sans, NextStyle = StyleSheet.NormalStyle,
                Paragraph = Spaced(8, 8) with { IndentLeft = 12, Box = note },
            },
            // An area's key, then the boxed text that most often follows it.
            new ParagraphStyle
            {
                Name = AdventureStyles.Area, Character = Heading(12), OutlineLevel = 3, NextStyle = AdventureStyles.ReadAloud,
                Paragraph = Spaced(10, 3) with { KeepWithNext = true, KeepTogether = true },
            },
        };

        // The user's own styles (Quote, and any added) stay as they are.
        return styles.Aggregate(basis, (sheet, style) => sheet.With(style));
    }

    // ========================================
    // DCC RPG
    // ========================================

    private const string DccSerif = "Book Antiqua";
    private const string DccHeading = "Georgia";

    /// <summary>
    /// Dungeon Crawl Classics: the look of Goodman Games' modules, in black and
    /// white — boxed read-aloud text, keyed areas ("Area 1-1"), notes for the
    /// judge — and its one-paragraph stat lines. No reference content is
    /// bundled, so there is no credit to give and no library.
    /// </summary>
    public static readonly AdventureSystem Dcc = new(
        "dcc-rpg",
        "DCC RPG",
        "",
        DccStyles,
        page => page with { MarginLeft = 54, MarginRight = 54, MarginTop = 54, MarginBottom = 54, Columns = 2, ColumnSpacing = 18 })
    {
        BodyFormat = CharacterFormat.Default with { FontFamily = DccSerif, FontSize = 10 },
        NoteStyle = AdventureStyles.JudgeNote,
        StatBlocks = StatBlockKind.Line,
        Skeleton = ("A Level 0 adventure for 15" + (char)0x2013 + "20 0-level characters.", "Area 1-1" + (char)0x2014 + "The Entrance",
                    "Read this aloud when the characters arrive.", "What the judge needs to know about this area."),
    };

    private static StyleSheet DccStyles(StyleSheet basis, CharacterFormat body)
    {
        CharacterFormat Heading(double size) => body with { FontFamily = DccHeading, FontSize = size, Bold = true, Foreground = "" };
        ParagraphFormat Spaced(double before, double after) => ParagraphFormat.Default with { SpaceBefore = before, SpaceAfter = after };

        // The modules' boxed text: grey, ruled all round; a sidebar grey, ruled above and below; the judge's notes barred.
        var readAloud = new ParagraphBox { Fill = "#E3E3E3", Border = "#000000", BorderWidth = 1, Edges = BoxEdges.All };
        var sidebar = new ParagraphBox { Fill = "#D4D4D4", Border = "#000000", BorderWidth = 1.5, Edges = BoxEdges.TopBottom };
        var note = new ParagraphBox { Border = "#000000", BorderWidth = 2, Edges = BoxEdges.Left };

        var styles = new[]
        {
            new ParagraphStyle { Name = StyleSheet.NormalStyle, Character = body, Paragraph = Spaced(0, 6) },
            new ParagraphStyle { Name = "Title", Character = Heading(26), OutlineLevel = 1, NextStyle = StyleSheet.NormalStyle,
                                 Paragraph = Spaced(0, 12) with { Alignment = ParagraphAlignment.Center } },
            new ParagraphStyle { Name = "Heading 1", Character = Heading(18), Paragraph = Spaced(14, 6) with { KeepWithNext = true, KeepTogether = true }, OutlineLevel = 1, NextStyle = StyleSheet.NormalStyle },
            new ParagraphStyle { Name = "Heading 2", Character = Heading(14), Paragraph = Spaced(12, 4) with { KeepWithNext = true, KeepTogether = true }, OutlineLevel = 2, NextStyle = StyleSheet.NormalStyle },
            new ParagraphStyle { Name = "Heading 3", Character = Heading(11.5), Paragraph = Spaced(10, 3) with { KeepWithNext = true, KeepTogether = true }, OutlineLevel = 3, NextStyle = StyleSheet.NormalStyle },
            new ParagraphStyle
            {
                Name = AdventureStyles.ReadAloud, Character = body, NextStyle = AdventureStyles.ReadAloud,
                Paragraph = Spaced(9, 9) with { IndentLeft = 10, IndentRight = 10, Box = readAloud },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.SidebarHeading, Character = Heading(11), NextStyle = AdventureStyles.Sidebar,
                Paragraph = Spaced(9, 9) with { IndentLeft = 10, IndentRight = 10, Box = sidebar },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.Sidebar, Character = body with { FontSize = 9.5 }, NextStyle = AdventureStyles.Sidebar,
                Paragraph = Spaced(9, 9) with { IndentLeft = 10, IndentRight = 10, Box = sidebar },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.JudgeNote, Character = body with { Italic = true }, NextStyle = StyleSheet.NormalStyle,
                Paragraph = Spaced(8, 8) with { IndentLeft = 12, Box = note },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.Area, Character = Heading(11.5), OutlineLevel = 3, NextStyle = AdventureStyles.ReadAloud,
                Paragraph = Spaced(10, 3) with { KeepWithNext = true, KeepTogether = true },
            },
        };
        return styles.Aggregate(basis, (sheet, style) => sheet.With(style));
    }

    // ========================================
    // PATHFINDER
    // ========================================

    /// <summary>
    /// The credit a Pathfinder library's content carries in a document: the
    /// licence's own notice. Under the Open Game License the licence text and
    /// its copyright notices follow it (SrdLibrary.Licence).
    /// </summary>
    private const string OglCredit =
        "This work includes Open Game Content from the Pathfinder Roleplaying Game by Paizo Inc., used under the Open Game License " +
        "Version 1.0a, whose text and copyright notices follow. Only game mechanics are used; names, places, lore and art that are " +
        "Paizo's Product Identity are not.";

    private const string OrcCredit =
        "This product is licensed under the ORC License held in the Library of Congress at TX 9-307-067 and available online at various " +
        "locations including paizo.com/orclicense, azoralaw.com/orclicense, and others. All warranties are disclaimed as set forth therein. " +
        "The attribution notices of the Licensed Material it is based on follow. Reserved Material (names, places, lore and art) is not used.";

    private static readonly Func<PageSetup, PageSetup> TwoColumns =
        page => page with { MarginLeft = 54, MarginRight = 54, MarginTop = 54, MarginBottom = 54, Columns = 2, ColumnSpacing = 18 };

    /// <summary>Pathfinder's first edition: the Core Rulebook's game, from its open content (OGL 1.0a).</summary>
    public static readonly AdventureSystem Pathfinder1 = new(
        "pf1-ogl", "Pathfinder 1e (OGL)", OglCredit,
        (basis, body) => PathfinderStyles(basis, body, heading: "Georgia", ink: "#6B1F0E", readFill: "#F2E8D2", sideFill: "#E6D8B8", edges: BoxEdges.TopBottom),
        TwoColumns)
    {
        BodyFormat = CharacterFormat.Default with { FontFamily = "Book Antiqua", FontSize = 10 },
        NoteStyle = AdventureStyles.GmNote,
        StatBlocks = StatBlockKind.Pathfinder1,
        HasEncounterBudgets = true,
        Skeleton = ("An adventure for four 1st-level characters.", "A1. The Entrance",
                    "Read this aloud when the characters arrive.", "What the GM needs to know about this area."),
    };

    /// <summary>Pathfinder's second edition before the 2023 remaster: the Core Rulebook and Bestiaries' open content (OGL 1.0a).</summary>
    public static readonly AdventureSystem Pathfinder2Legacy = new(
        "pf2-legacy-ogl", "Pathfinder 2e Legacy (OGL)", OglCredit,
        (basis, body) => PathfinderStyles(basis, body, heading: "Segoe UI", ink: "#5D0000", readFill: "#EFE4CC", sideFill: "#DCD3BC", edges: BoxEdges.Left),
        TwoColumns)
    {
        BodyFormat = CharacterFormat.Default with { FontFamily = "Cambria", FontSize = 10 },
        NoteStyle = AdventureStyles.GmNote,
        StatBlocks = StatBlockKind.Pathfinder2,
        HasEncounterBudgets = true,
        Skeleton = ("An adventure for four 1st-level characters.", "A1. The Entrance",
                    "Read this aloud when the characters arrive.", "What the GM needs to know about this area."),
    };

    /// <summary>Pathfinder's second edition, remastered: Player Core, GM Core and Monster Core's Licensed Material (ORC).</summary>
    public static readonly AdventureSystem Pathfinder2Remaster = new(
        "pf2-remaster-orc", "Pathfinder 2e Remaster (ORC)", OrcCredit,
        (basis, body) => PathfinderStyles(basis, body, heading: "Segoe UI", ink: "#7A1712", readFill: "#F1E6CE", sideFill: "#E2D6BA", edges: BoxEdges.Left),
        TwoColumns)
    {
        BodyFormat = CharacterFormat.Default with { FontFamily = "Cambria", FontSize = 10 },
        NoteStyle = AdventureStyles.GmNote,
        StatBlocks = StatBlockKind.Pathfinder2,
        HasEncounterBudgets = true,
        Skeleton = ("An adventure for four 1st-level characters.", "A1. The Entrance",
                    "Read this aloud when the characters arrive.", "What the GM needs to know about this area."),
    };

    /// <summary>
    /// A Pathfinder book's look: headings in the books' dark red, boxed text
    /// shaded parchment, sidebars a shade darker, notes to the GM barred.
    /// </summary>
    private static StyleSheet PathfinderStyles(StyleSheet basis, CharacterFormat body, string heading, string ink, string readFill, string sideFill, BoxEdges edges)
    {
        CharacterFormat Heading(double size) => body with { FontFamily = heading, FontSize = size, Bold = true, Foreground = ink };
        ParagraphFormat Spaced(double before, double after) => ParagraphFormat.Default with { SpaceBefore = before, SpaceAfter = after };

        var readAloud = new ParagraphBox { Fill = readFill, Border = ink, BorderWidth = edges == BoxEdges.Left ? 2.25 : 1, Edges = edges };
        var sidebar = new ParagraphBox { Fill = sideFill, Border = ink, BorderWidth = 1.5, Edges = BoxEdges.TopBottom };
        var note = new ParagraphBox { Border = ink, BorderWidth = 2, Edges = BoxEdges.Left };

        var styles = new[]
        {
            new ParagraphStyle { Name = StyleSheet.NormalStyle, Character = body, Paragraph = Spaced(0, 6) },
            new ParagraphStyle { Name = "Title", Character = Heading(26), OutlineLevel = 1, NextStyle = StyleSheet.NormalStyle,
                                 Paragraph = Spaced(0, 12) with { Alignment = ParagraphAlignment.Center } },
            new ParagraphStyle { Name = "Heading 1", Character = Heading(18), Paragraph = Spaced(14, 6) with { KeepWithNext = true, KeepTogether = true }, OutlineLevel = 1, NextStyle = StyleSheet.NormalStyle },
            new ParagraphStyle { Name = "Heading 2", Character = Heading(14), Paragraph = Spaced(12, 4) with { KeepWithNext = true, KeepTogether = true }, OutlineLevel = 2, NextStyle = StyleSheet.NormalStyle },
            new ParagraphStyle { Name = "Heading 3", Character = Heading(11.5), Paragraph = Spaced(10, 3) with { KeepWithNext = true, KeepTogether = true }, OutlineLevel = 3, NextStyle = StyleSheet.NormalStyle },
            new ParagraphStyle
            {
                Name = AdventureStyles.ReadAloud, Character = body with { Italic = true }, NextStyle = AdventureStyles.ReadAloud,
                Paragraph = Spaced(9, 9) with { IndentLeft = 10, IndentRight = 10, Box = readAloud },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.SidebarHeading, Character = Heading(11), NextStyle = AdventureStyles.Sidebar,
                Paragraph = Spaced(9, 9) with { IndentLeft = 10, IndentRight = 10, Box = sidebar },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.Sidebar, Character = body with { FontSize = 9.5 }, NextStyle = AdventureStyles.Sidebar,
                Paragraph = Spaced(9, 9) with { IndentLeft = 10, IndentRight = 10, Box = sidebar },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.GmNote, Character = body with { FontSize = 9.5 }, NextStyle = StyleSheet.NormalStyle,
                Paragraph = Spaced(8, 8) with { IndentLeft = 12, Box = note },
            },
            new ParagraphStyle
            {
                Name = AdventureStyles.Area, Character = Heading(12), OutlineLevel = 3, NextStyle = AdventureStyles.ReadAloud,
                Paragraph = Spaced(10, 3) with { KeepWithNext = true, KeepTogether = true },
            },
        };
        return styles.Aggregate(basis, (sheet, style) => sheet.With(style));
    }
}

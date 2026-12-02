using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SharpWriter.Model;

/// <summary>A document to start from: a name, what it is for, and how to make one on a page.</summary>
public sealed record DocumentTemplate(string Name, string Description, Func<PageSetup, CharacterFormat, TextDocument> Make)
{
    /// <summary>A file of the user's own (.swdot or a Word .dotx); null for one #Writer has built in.</summary>
    public string? Path { get; init; }
}

/// <summary>
/// Templates (File ▸ New from Template): the ones #Writer has built in, each a
/// short document with [bracketed] text to type over, and what a document
/// made from a template file keeps. A template file is a .swdoc by another
/// name (.swdot), or Word's .dotx.
/// </summary>
public static class Templates
{
    public const string Extension = ".swdot";

    /// <summary>The built-in templates, Blank first: it is File ▸ New, in the user's own font.</summary>
    public static readonly IReadOnlyList<DocumentTemplate> BuiltIn = new DocumentTemplate[]
    {
        new("Blank Document", "An empty page in your own font and paper, as File ▸ New makes.", Blank),
        new("Letter", "A block-style letter: your address, the date, theirs, and the greeting and closing.", Letter),
        new("Memo", "A memo with To, From, Date and Subject lines.", Memo),
        new("Report", "A titled report with a table of contents and sections to fill in.", Report),
        new("Essay", "A double-spaced essay with your name and the page in the header.", Essay),
        new("Résumé", "A one-page résumé: experience, education and skills.", Resume),
        new("Meeting Notes", "An agenda, notes, and a table of actions with who and by when.", MeetingNotes),
        new("5e Adventure", "A D&D 5e module: introduction, hooks, keyed areas with boxed text, a stat block and the ending, in two columns.",
            (page, _) => AdventureSystem.Dnd5e.Template(page)),
        new("DCC Adventure", "A DCC RPG module: the player start, keyed areas, judge's notes, a stat line and an appendix, in two columns.",
            (page, _) => AdventureSystem.Dcc.Template(page)),
        new("Pathfinder 1e Adventure", "A Pathfinder first-edition module: background, getting started, keyed areas with boxed text, a stat block and the ending, in two columns.",
            (page, _) => AdventureSystem.Pathfinder1.Template(page)),
        new("Pathfinder 2e Adventure (Legacy)", "A Pathfinder second-edition module, pre-remaster rules: keyed areas, encounters, a stat block and XP awards, in two columns.",
            (page, _) => AdventureSystem.Pathfinder2Legacy.Template(page)),
        new("Pathfinder 2e Adventure (Remaster)", "A Pathfinder second-edition module, remastered rules: keyed areas, encounters, a stat block and XP awards, in two columns.",
            (page, _) => AdventureSystem.Pathfinder2Remaster.Template(page)),
    };

    /// <summary>
    /// A new document from a template's file: everything it holds, but none of
    /// the template's history — no author, no dates — as Word makes one.
    /// </summary>
    public static TextDocument FromTemplate(TextDocument template)
    {
        template.Properties = template.Properties with { Author = "", Created = null, Modified = null, LastModifiedBy = "" };
        template.History = Array.Empty<DocumentVersion>();   // nor the template's versions: a new document starts its own
        template.HistoryPictures = new Dictionary<string, string>();
        return template;
    }

    /// <summary>The first [bracketed placeholder] in the document, to select for typing over; null when there is none.</summary>
    public static (int Start, int Length)? FirstPlaceholder(TextDocument document)
    {
        var match = Regex.Match(document.GetText(), @"\[[^\[\]\n]{1,80}\]");
        return match.Success ? (match.Index, match.Length) : null;
    }

    /// <summary>A template's file name from what the user calls it: no characters a file name cannot have.</summary>
    public static string FileName(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var clean = new string(name.Trim().Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim('.', ' ');
        return (clean.Length == 0 ? "Template" : clean) + Extension;
    }

    // ========================================
    // THE BUILT-IN TEMPLATES
    // ========================================

    /// <summary>Paragraphs in a document's styles, built up in order.</summary>
    private sealed class Builder
    {
        public readonly StyleSheet Styles;
        public readonly List<Paragraph> Paragraphs = new();

        public Builder(CharacterFormat body, Func<StyleSheet, StyleSheet>? restyle = null)
        {
            Styles = StyleSheet.CreateDefault(body);
            if (restyle != null) Styles = restyle(Styles);
        }

        public CharacterFormat Letters(string style) => Styles.Get(style).Character;

        /// <summary>A paragraph in a style, of runs given as (text, bold).</summary>
        public Builder Add(string style, params (string Text, bool Bold)[] runs) => Add(style, f => f, runs);

        public Builder Add(string style, Func<ParagraphFormat, ParagraphFormat> format, params (string Text, bool Bold)[] runs)
        {
            var definition = Styles.Get(style);
            var list = runs.Where(r => r.Text.Length > 0).Select(r => new Run(r.Text, r.Bold ? definition.Character with { Bold = true } : definition.Character)).ToList();
            Paragraphs.Add(new Paragraph(list, format(StyleSheet.ApplyTo(ParagraphFormat.Default, definition))));
            return this;
        }

        public Builder Text(string style, string text) => Add(style, (text, false));
        public Builder Bullet(string text) => Add(StyleSheet.NormalStyle, f => f with { List = ListKind.Bullet }, (text, false));
        public Builder Numbered(string text) => Add(StyleSheet.NormalStyle, f => f with { List = ListKind.Number }, (text, false));
        public Builder Empty() => Text(StyleSheet.NormalStyle, "");

        public TextDocument Document(PageSetup page, PageFurniture? header = null)
        {
            var document = new TextDocument(Paragraphs) { Styles = Styles };
            document.FinalSection = document.FinalSection with { Setup = page, Header = header ?? PageFurniture.Empty };
            return document;
        }
    }

    private static CharacterFormat Font(string family, double size) => CharacterFormat.Default with { FontFamily = family, FontSize = size };

    private static TextDocument Blank(PageSetup page, CharacterFormat body) =>
        new Builder(body).Empty().Document(page);

    private static TextDocument Letter(PageSetup page, CharacterFormat _) =>
        new Builder(Font("Georgia", 12))
            .Add(StyleSheet.NormalStyle, ("[Your name]", true))
            .Text(StyleSheet.NormalStyle, "[Street address]")
            .Text(StyleSheet.NormalStyle, "[Town and postcode]")
            .Empty()
            .Text(StyleSheet.NormalStyle, "[Date]")
            .Empty()
            .Text(StyleSheet.NormalStyle, "[Recipient's name]")
            .Text(StyleSheet.NormalStyle, "[Their address]")
            .Empty()
            .Text(StyleSheet.NormalStyle, "Dear [name],")
            .Empty()
            .Text(StyleSheet.NormalStyle, "[Begin your letter here. Leave a line between paragraphs.]")
            .Empty()
            .Text(StyleSheet.NormalStyle, "Yours sincerely,")
            .Empty()
            .Empty()
            .Text(StyleSheet.NormalStyle, "[Your name]")
            .Document(page);

    private static TextDocument Memo(PageSetup page, CharacterFormat _) =>
        new Builder(Font("Segoe UI", 11))
            .Text("Title", "Memo")
            .Add(StyleSheet.NormalStyle, ("To:\t", true), ("[Names]", false))
            .Add(StyleSheet.NormalStyle, ("From:\t", true), ("[Your name]", false))
            .Add(StyleSheet.NormalStyle, ("Date:\t", true), ("[Date]", false))
            .Add(StyleSheet.NormalStyle, ("Subject:\t", true), ("[What it is about]", false))
            .Empty()
            .Text(StyleSheet.NormalStyle, "[Write the memo here: what has happened, what it means, and what you need from its readers.]")
            .Document(page);

    private static TextDocument Report(PageSetup page, CharacterFormat _)
    {
        var b = new Builder(Font("Georgia", 12), s => s.With(s.Get("Heading 1") with { Character = s.Get("Heading 1").Character with { FontFamily = "Segoe UI" } })
                                                     .With(s.Get("Heading 2") with { Character = s.Get("Heading 2").Character with { FontFamily = "Segoe UI" } })
                                                     .With(s.Get("Title") with { Character = s.Get("Title").Character with { FontFamily = "Segoe UI" } }));
        b.Text("Title", "[Report Title]")
         .Text(StyleSheet.NormalStyle, "[Subtitle, author and date]");
        b.Paragraphs.Add(new Paragraph(new List<Run> { Run.ForToc(new TocContent(), b.Letters(StyleSheet.NormalStyle)) }, ParagraphFormat.Default));
        return b.Text("Heading 1", "Summary")
                .Text(StyleSheet.NormalStyle, "[The report in a paragraph: what was looked at, what was found, and what is recommended.]")
                .Text("Heading 1", "Introduction")
                .Text(StyleSheet.NormalStyle, "[Why this report was written, and for whom.]")
                .Text("Heading 2", "Background")
                .Text(StyleSheet.NormalStyle, "[What the reader needs to know first.]")
                .Text("Heading 1", "Findings")
                .Bullet("[A finding]")
                .Bullet("[Another finding]")
                .Text("Heading 1", "Recommendations")
                .Numbered("[The first thing to do]")
                .Numbered("[The next]")
                .Text("Heading 1", "Conclusion")
                .Text(StyleSheet.NormalStyle, "[What it comes to.]")
                .Document(page);
    }

    private static TextDocument Essay(PageSetup page, CharacterFormat _)
    {
        var b = new Builder(Font("Times New Roman", 12), s => s.With(s.Get(StyleSheet.NormalStyle) with { Paragraph = s.Get(StyleSheet.NormalStyle).Paragraph with { LineSpacing = 2.0 } }));
        Func<ParagraphFormat, ParagraphFormat> doubled = f => f with { LineSpacing = 2.0, SpaceAfter = 0 };
        Func<ParagraphFormat, ParagraphFormat> indented = f => f with { LineSpacing = 2.0, SpaceAfter = 0, FirstLineIndent = 36 };
        return b.Add(StyleSheet.NormalStyle, doubled, ("[Your name]", false))
                .Add(StyleSheet.NormalStyle, doubled, ("[Teacher's name]", false))
                .Add(StyleSheet.NormalStyle, doubled, ("[Course]", false))
                .Add(StyleSheet.NormalStyle, doubled, ("[Date]", false))
                .Add(StyleSheet.NormalStyle, f => doubled(f) with { Alignment = ParagraphAlignment.Center }, ("[Title of the Essay]", false))
                .Add(StyleSheet.NormalStyle, indented, ("[Begin with what the essay argues. Each paragraph starts indented, and the whole is double-spaced.]", false))
                .Add(StyleSheet.NormalStyle, indented, ("[Go on to the evidence, a paragraph to each point.]", false))
                .Add(StyleSheet.NormalStyle, indented, ("[End by saying what it all shows.]", false))
                .Document(page, new PageFurniture { Right = "[Surname] " + PageFields.Page });
    }

    private static TextDocument Resume(PageSetup page, CharacterFormat _) =>
        new Builder(Font("Segoe UI", 11))
            .Text("Title", "[Your Name]")
            .Add(StyleSheet.NormalStyle, f => f with { Alignment = ParagraphAlignment.Center }, ("[Email]  ·  [Phone]  ·  [Town]", false))
            .Text("Heading 1", "Experience")
            .Add("Heading 2", ("[Job title], ", false), ("[Company]", false))
            .Text(StyleSheet.NormalStyle, "[Start] – [End]")
            .Bullet("[Something you did, and what came of it]")
            .Bullet("[Another]")
            .Add("Heading 2", ("[Job title], ", false), ("[Company]", false))
            .Text(StyleSheet.NormalStyle, "[Start] – [End]")
            .Bullet("[Something you did, and what came of it]")
            .Text("Heading 1", "Education")
            .Add("Heading 2", ("[Qualification], ", false), ("[School or university]", false))
            .Text(StyleSheet.NormalStyle, "[Year]")
            .Text("Heading 1", "Skills")
            .Bullet("[A skill]")
            .Bullet("[Another skill]")
            .Document(page);

    private static TextDocument MeetingNotes(PageSetup page, CharacterFormat _)
    {
        var b = new Builder(Font("Segoe UI", 11))
            .Text("Title", "Meeting Notes")
            .Add(StyleSheet.NormalStyle, ("Date: ", true), ("[Date]", false))
            .Add(StyleSheet.NormalStyle, ("Attendees: ", true), ("[Names]", false))
            .Text("Heading 1", "Agenda")
            .Numbered("[First item]")
            .Numbered("[Second item]")
            .Text("Heading 1", "Notes")
            .Text(StyleSheet.NormalStyle, "[What was said and decided.]")
            .Text("Heading 1", "Actions");
        var document = b.Document(page);

        // The actions: a table, its first row the headings.
        var body = b.Letters(StyleSheet.NormalStyle);
        document.Insert(document.Length, TableOperations.BuildTable(TableOperations.NextTableId(document), 3, 3, body));
        var table = document.Tables()[0];
        string[,] cells = { { "Action", "Who", "By when" }, { "[What is to be done]", "[Name]", "[Date]" }, { "", "", "" } };
        for (var r = 0; r < 3; r++)
            for (var c = 0; c < 3; c++)
            {
                if (cells[r, c].Length == 0) continue;
                var paragraph = table.Cell(r, c)[0];
                document.Replace(document.StartOfParagraph(paragraph), 0, DocumentFragment.FromText(cells[r, c], r == 0 ? body with { Bold = true } : body));
            }
        return document;
    }
}

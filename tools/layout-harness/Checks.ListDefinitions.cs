using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 46.1: list definitions laid out: each level's number and text
    /// where the definition says, Tab taking the next level's, Enter counting
    /// on after a restart, and the default scheme exactly where plain lists stand.
    /// </summary>
    static void ListDefinitionChecks()
    {
        Console.WriteLine("Multilevel list definitions (46.1)");
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 12 });
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        Paragraph P(string text) => new(new[] { new Run(text, body) });
        TextDocument Doc(params Paragraph[] paragraphs) => new(paragraphs) { Styles = sheet };

        // Three paragraphs made a 1. 1.1. 1.1.1. list, one level each: at 10pt, so each number fits its room, as at Word's 11pt Calibri.
        var small = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 10 });
        var (editor, _) = Laid(new TextDocument(new[] { "Scope", "Parties", "Notices" }.Select(t => new Paragraph(new[] { new Run(t, small.Get(StyleSheet.NormalStyle).Character) })).ToList()) { Styles = small },
                               EditorViewMode.Page, 900, 600);
        editor.SelectAll();
        editor.ApplyListDefinition(ListLibrary.Legal);
        string Markers() => string.Join(" ", editor.ListMarkersLaid().Select(m => m.Marker));
        Check("Apply makes them items: 1. 2. 3.", Markers() == "1. 2. 3.", Markers());
        editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1));
        editor.ChangeListLevel(+1);
        editor.SetSelection(editor.Document.StartOfParagraph(2), editor.Document.StartOfParagraph(2));
        editor.ChangeListLevel(+2);
        Check("Tab nests by the definition: 1. 1.1. 1.1.1.", Markers() == "1. 1.1. 1.1.1.", Markers());

        var laid = editor.ListMarkersLaid();
        var level = Enumerable.Range(0, 3).Select(ListLibrary.Legal.Level).ToList();
        bool Near(double a, double b) => Math.Abs(a - b) < 0.6;
        var s = editor.Zoom * PageSetup.PointsToDips;   // the definition is in points, the layout in DIPs
        Check("each number at its level's position, left-aligned", laid.All(m => Near(m.TextX - m.X, (level[editor.Document.Paragraphs[m.Paragraph].Format.ListLevel].TextAt - level[editor.Document.Paragraphs[m.Paragraph].Format.ListLevel].NumberAt) * s)),
              string.Join(", ", laid.Select(m => $"{m.TextX - m.X:F1}")));
        Check("each text at its level's indent", Near(laid[1].TextX - laid[0].TextX, (level[1].TextAt - level[0].TextAt) * s) && Near(laid[2].TextX - laid[0].TextX, (level[2].TextAt - level[0].TextAt) * s),
              $"{laid[1].TextX - laid[0].TextX:F1}, {laid[2].TextX - laid[0].TextX:F1}");
        editor.PerformUndo();
        editor.PerformUndo();
        editor.PerformUndo();
        Check("three undos: no list at all (Apply was one step)", editor.ListMarkersLaid().Count == 0);

        // The default scheme as a definition stands exactly where plain items do.
        var (plain, _) = Laid(Doc(P("one"), P("two")), EditorViewMode.Page, 900, 600);
        plain.SelectAll();
        plain.SetListKind(ListKind.Number);
        plain.SetSelection(plain.Document.StartOfParagraph(1), plain.Document.StartOfParagraph(1));
        plain.ChangeListLevel(+1);
        var (defined, _) = Laid(Doc(P("one"), P("two")), EditorViewMode.Page, 900, 600);
        defined.SelectAll();
        defined.ApplyListDefinition(ListLibrary.DefaultNumbers);
        defined.SetSelection(defined.Document.StartOfParagraph(1), defined.Document.StartOfParagraph(1));
        defined.ChangeListLevel(+1);
        var a = plain.ListMarkersLaid();
        var b = defined.ListMarkersLaid();
        Check("the default scheme as a definition: the same markers in the same places as a plain list",
              a.Count == 2 && b.Count == 2 && a.Zip(b).All(p => p.First.Marker == p.Second.Marker && Near(p.First.X, p.Second.X) && Near(p.First.TextX, p.Second.TextX)),
              string.Join(" ", b.Select(m => $"{m.Marker}@{m.X:F1}/{m.TextX:F1}")) + " vs " + string.Join(" ", a.Select(m => $"{m.Marker}@{m.X:F1}/{m.TextX:F1}")));

        // A restart: the item after it counts on from it.
        var (restart, _) = Laid(Doc(P("a"), P("b"), P("c")), EditorViewMode.Page, 900, 600);
        restart.SelectAll();
        restart.ApplyListDefinition(ListLibrary.Outline);
        var paragraphs = restart.Document.Paragraphs.Select((p, i) => i == 2 ? p.WithFormat(p.Format with { ListStartAt = 7 }) : p).ToList();
        restart.RestyleDocument(paragraphs, new DocumentState(restart.Document.Styles, null, restart.Document.Comments, restart.Document.FinalSection));
        restart.SetSelection(restart.Document.Length, restart.Document.Length);
        restart.InsertParagraphBreak();
        Check("Enter after the item set to 7: the new one is 8", string.Join(" ", restart.ListMarkersLaid().Select(m => m.Marker)) == "1. 2. 7. 8.",
              string.Join(" ", restart.ListMarkersLaid().Select(m => m.Marker)));
        Check("and the restart stays with the 7", restart.Document.Paragraphs[2].Format.ListStartAt == 7 && restart.Document.Paragraphs[3].Format.ListStartAt == null);

        // Articles: wide numbers, the roman level right-aligned.
        var (articles, _) = Laid(Doc(P("Definitions"), P("Interpretation"), P("Terms"), P("Notes")), EditorViewMode.Page, 900, 600);
        articles.SelectAll();
        articles.ApplyListDefinition(ListLibrary.Articles);
        foreach (var (at, to) in new[] { (1, 1), (2, 2), (3, 3) })
        {
            articles.SetSelection(articles.Document.StartOfParagraph(at), articles.Document.StartOfParagraph(at));
            articles.ChangeListLevel(to);
        }
        Check("Article I. / Section 1.01 / (a) / (i)", string.Join(" / ", articles.ListMarkersLaid().Select(m => m.Marker)) == "Article I. / Section 1.01 / (a) / (i)",
              string.Join(" / ", articles.ListMarkersLaid().Select(m => m.Marker)));
        using (var bmp = new RenderTargetBitmap(new PixelSize(900, 600), new Vector(96, 96)))
        {
            articles.SetSelection(0, 0);
            bmp.Render(articles);
            bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "list-articles.png"));
        }

        // The text screen: markers on cell edges, a cell clear of the text.
        var (screen, _) = Laid(Doc(P("Scope"), P("Parties")), EditorViewMode.Text, 900, 600);
        screen.SelectAll();
        screen.ApplyListDefinition(ListLibrary.Legal);
        screen.SetSelection(screen.Document.StartOfParagraph(1), screen.Document.StartOfParagraph(1));
        screen.ChangeListLevel(+1);
        var cells = screen.ListMarkersLaid();
        var cell = cells.Count > 0 ? (cells[0].TextX - cells[0].X) : 0;
        Check("the text screen draws them, a whole number of cells before the text", cells.Count == 2 &&
              cells.All(m => m.TextX - m.X >= 2), string.Join(", ", cells.Select(m => $"{m.Marker} {m.TextX - m.X:F1}")));
        ListOperationChecks();
        NumberedHeadingChecks();
        ListStyleChecks();
    }

    /// <summary>Phase 46.4: named list styles: used in two places, changed in both, deleted.</summary>
    static void ListStyleChecks()
    {
        Console.WriteLine("List styles (46.4)");
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 });
        Paragraph P(string text) => new(new[] { new Run(text, sheet.Get(StyleSheet.NormalStyle).Character) });
        var (editor, _) = Laid(new TextDocument(new[] { P("a"), P("b"), P("between"), P("c") }) { Styles = sheet }, EditorViewMode.Page, 900, 600);
        string Markers() => string.Join(" ", editor.ListMarkersLaid().Select(m => m.Marker));
        void Select(int first, int last) => editor.SetSelection(editor.Document.StartOfParagraph(first), editor.Document.StartOfParagraph(last) + editor.Document.Paragraphs[last].Length);

        var clauses = ListLibrary.Outline with { Name = "Clauses", Levels = ListLibrary.Outline.Levels.Select((l, i) => i == 0 ? l with { Pattern = "Clause %1." } : l).ToList() };
        Select(0, 1); editor.ApplyListDefinition(clauses);
        Select(3, 3); editor.ApplyListDefinition(editor.ListStyles.Single());
        Check("a list style in two places: two lists, each from 1", Markers() == "Clause 1. Clause 2. Clause 1.", Markers());
        Check("kept by name, once, in the document", editor.ListStyles.Select(l => l.Name).SequenceEqual(new[] { "Clauses" }) &&
              editor.Document.Paragraphs[0].Format.ListId != editor.Document.Paragraphs[3].Format.ListId);

        // Changed: every list of it follows.
        var changed = clauses with { Levels = clauses.Levels.Select((l, i) => i == 0 ? l with { Pattern = "§%1", Style = ListNumberStyle.UpperRoman } : l).ToList() };
        Select(2, 2); editor.ApplyListDefinition(changed);
        Check("the style changed: both its lists change, and the paragraph it was applied to joins", Markers() == "§I §II §III §I", Markers());
        editor.PerformUndo();
        Check("one undo puts it back", Markers() == "Clause 1. Clause 2. Clause 1.", Markers());

        Check("deleted: gone from the gallery, its lists numbered as they were", editor.DeleteListStyle("Clauses") && editor.ListStyles.Count == 0 && Markers() == "Clause 1. Clause 2. Clause 1.", Markers());
        editor.PerformUndo();
        Check("and undo brings the style back", editor.ListStyles.Count == 1);
    }

    /// <summary>Phase 46.3: numbered headings, through the editor: applied, typed, demoted, listed, referred to, taken away.</summary>
    static void NumberedHeadingChecks()
    {
        Console.WriteLine("Numbered headings (46.3)");
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 });
        Paragraph H(string style, string text) => new(new[] { new Run(text, sheet.Get(style).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, sheet.Get(style)));
        var document = new TextDocument(new[]
        {
            new Paragraph(new[] { Run.ForToc(new TocContent { Levels = 2 }, sheet.Get(StyleSheet.NormalStyle).Character) }),
            H("Heading 1", "Scope"), H(StyleSheet.NormalStyle, "Words."), H("Heading 2", "Parties"),
            H("Heading 1", "Notices"), H(StyleSheet.NormalStyle, "More words."),
        }) { Styles = sheet };
        var (editor, _) = Laid(document, EditorViewMode.Page, 900, 900);
        string Markers() => string.Join(" ", editor.ListMarkersLaid().Select(m => m.Marker));

        editor.SetSelection(editor.Document.StartOfParagraph(2), editor.Document.StartOfParagraph(2));   // anywhere: it is the document's headings
        editor.ApplyListDefinition(ListLibrary.NumberedHeadings);
        Check("1 Heading 1: every heading numbered, the body text not", Markers() == "1 1.1 2", Markers());
        Check("the Heading styles carry the list now", editor.Document.Styles.Get("Heading 1").Paragraph.ListFromStyle && editor.Document.Styles.Get("Heading 2").Paragraph.ListLevel == 1);
        var contents = editor.ContentsLinks();
        var tocText = string.Join(" | ", DocumentOutline.Of(editor.Document).Select(e => e.Shown));
        Check("the contents list the numbers", tocText == "1 Scope | 1.1 Parties | 2 Notices", tocText);

        // A new heading: Heading 2 applied to the body text numbers itself.
        editor.SetSelection(editor.Document.StartOfParagraph(5), editor.Document.StartOfParagraph(5));
        editor.ApplyStyle("Heading 2");
        Check("a paragraph given Heading 2 numbers itself: 2.1", Markers() == "1 1.1 2 2.1", Markers());
        // Enter at a heading's end: the next is Normal, unnumbered.
        editor.SetSelection(editor.Document.StartOfParagraph(4) + editor.Document.Paragraphs[4].Length, editor.Document.StartOfParagraph(4) + editor.Document.Paragraphs[4].Length);
        editor.InsertParagraphBreak();
        Check("Enter after a heading: Normal text, no number", !editor.Document.Paragraphs[5].Format.IsList && editor.Document.Paragraphs[5].Format.StyleName == StyleSheet.NormalStyle && Markers() == "1 1.1 2 2.1",
              $"{editor.Document.Paragraphs[5].Format.StyleName} / {Markers()}");
        editor.PerformUndo();
        // Tab at a heading's start demotes it.
        editor.SetSelection(editor.Document.StartOfParagraph(4), editor.Document.StartOfParagraph(4));
        editor.ChangeListLevel(+1);
        Check("Tab on a numbered heading demotes it: Heading 2, 1.2", editor.Document.Paragraphs[4].Format.StyleName == "Heading 2" && Markers() == "1 1.1 1.2 1.3", Markers());
        editor.PerformUndo();

        // A cross-reference to a heading's number.
        var shown = CrossReferences.Shown(editor.Document, 2, new CrossRefContent("Parties", CrossRefKind.Number), null);
        Check("a cross-reference to Parties' number: 1.1", shown == "1.1", shown);

        using (var bmp = new RenderTargetBitmap(new PixelSize(900, 700), new Vector(96, 96)))
        {
            editor.SetSelection(0, 0);
            bmp.Render(editor);
            bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "numbered-headings.png"));
        }

        // Another heading scheme takes its place; None takes it away, styles and all; undo brings it back.
        editor.ApplyListDefinition(ListLibrary.ChapterHeadings);
        Check("Chapter 1 Heading 1 in its place, one heading list", Markers().StartsWith("Chapter 1 1.1 Chapter 2") && editor.Document.Styles.Lists.Count(ListLibrary.NumbersHeadings) == 1, Markers());
        editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1));
        editor.ApplyListDefinition(ListLibrary.None);
        Check("None on a heading: no numbers, the styles plain again", editor.ListMarkersLaid().Count == 0 && !editor.Document.Styles.Get("Heading 1").Paragraph.IsList);
        editor.PerformUndo();
        Check("one undo puts the chapters back", Markers().StartsWith("Chapter 1"), Markers());
    }

    /// <summary>Phase 46.2: lists apart count apart; joining, changing a list's scheme; Restart, Set Value and Continue.</summary>
    static void ListOperationChecks()
    {
        Console.WriteLine("List numbering: restart, continue, set value (46.2)");
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 12 });
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        Paragraph P(string text) => new(new[] { new Run(text, body) });
        var (editor, _) = Laid(new TextDocument(new[] { P("a"), P("b"), P("between"), P("c"), P("d") }) { Styles = sheet }, EditorViewMode.Page, 900, 600);
        string Markers() => string.Join(" ", editor.ListMarkersLaid().Select(m => m.Marker));
        void Select(int first, int last) => editor.SetSelection(editor.Document.StartOfParagraph(first), editor.Document.StartOfParagraph(last) + editor.Document.Paragraphs[last].Length);
        void Caret(int paragraph) => editor.SetSelection(editor.Document.StartOfParagraph(paragraph), editor.Document.StartOfParagraph(paragraph));

        Select(0, 1); editor.ApplyListDefinition(ListLibrary.Legal);
        Select(3, 4); editor.ApplyListDefinition(ListLibrary.Legal);
        Check("one scheme in two places: two lists, each from 1", Markers() == "1. 2. 1. 2.", Markers());
        Check("each a list of its own in the sheet", editor.Document.Styles.Lists.Count == 2 && editor.Document.Paragraphs[0].Format.ListId != editor.Document.Paragraphs[3].Format.ListId,
              string.Join(",", editor.Document.Styles.Lists.Select(l => l.Id)));

        Caret(3);
        Check("Continue Numbering: the second goes on from the first", editor.ContinueListNumbering() && Markers() == "1. 2. 3. 4.", Markers());
        Check("and is one list now, the other gone from the sheet", editor.Document.Paragraphs[3].Format.ListId == editor.Document.Paragraphs[0].Format.ListId && editor.Document.Styles.Lists.Count == 1);
        Check("Restart Numbering: 1 again, the next counting on", editor.SetListNumber() && Markers() == "1. 2. 1. 2.", Markers());
        Check("Continue on a restarted item takes the restart away", editor.ContinueListNumbering() && Markers() == "1. 2. 3. 4.", Markers());
        Caret(1);
        Check("Set Numbering Value 7: 7, and on from it", editor.SetListNumber(7) && Markers() == "1. 7. 8. 9.", Markers());
        editor.PerformUndo();
        Check("one undo takes the value back", Markers() == "1. 2. 3. 4.", Markers());

        Caret(0);
        editor.ApplyListDefinition(ListLibrary.Articles);
        Check("on a list, a scheme is the whole list's", Markers() == "Article I. Article II. Article III. Article IV.", Markers());
        editor.PerformUndo();

        // Right after a list of the same scheme, a new item joins it.
        var (joined, _) = Laid(new TextDocument(new[] { P("a"), P("b") }) { Styles = sheet }, EditorViewMode.Page, 900, 600);
        joined.SetSelection(0, 0); joined.ApplyListDefinition(ListLibrary.Outline);
        joined.SetSelection(joined.Document.StartOfParagraph(1), joined.Document.StartOfParagraph(1)); joined.ApplyListDefinition(ListLibrary.Outline);
        Check("applied right after a list of its scheme, it joins it: 1. 2.", string.Join(" ", joined.ListMarkersLaid().Select(m => m.Marker)) == "1. 2.");

        // Plain lists: restart and continue make them lists of the default scheme, looking the same.
        var (plain, _) = Laid(new TextDocument(new[] { P("a"), P("b"), P("c"), P("between"), P("d") }) { Styles = sheet }, EditorViewMode.Page, 900, 600);
        plain.SelectAll(); plain.SetListKind(ListKind.Number);
        plain.SetSelection(plain.Document.StartOfParagraph(3), plain.Document.StartOfParagraph(3)); plain.SetListKind(ListKind.None);
        var before = plain.ListMarkersLaid();
        string PlainMarkers() => string.Join(" ", plain.ListMarkersLaid().Select(m => m.Marker));
        Check("plain lists: 1. 2. 3. then 1. after the text", PlainMarkers() == "1. 2. 3. 1.", PlainMarkers());
        plain.SetSelection(plain.Document.StartOfParagraph(4), plain.Document.StartOfParagraph(4));
        Check("Continue on a plain list: 4.", plain.ContinueListNumbering() && PlainMarkers() == "1. 2. 3. 4.", PlainMarkers());
        Check("in the places plain items stand", plain.ListMarkersLaid().Zip(before).All(p => Math.Abs(p.First.X - p.Second.X) < 0.6 && Math.Abs(p.First.TextX - p.Second.TextX) < 0.6));
        plain.SetSelection(plain.Document.StartOfParagraph(1), plain.Document.StartOfParagraph(1));
        Check("Restart in the middle of a plain list: 1. 1. 2. 3.", plain.SetListNumber() && PlainMarkers() == "1. 1. 2. 3.", PlainMarkers());
        plain.SetSelection(plain.Document.StartOfParagraph(3), plain.Document.StartOfParagraph(3));
        Check("not on an item: nothing", !plain.SetListNumber() && !plain.ContinueListNumbering());

        // A number wider than its room: the text goes on to the next half-inch stop, as Word's tab does; the number stays.
        var wide = ListLibrary.Outline with { Id = "wide", Levels = ListLibrary.Outline.Levels.Select((l, i) => i == 0 ? l with { Pattern = "Part %1:", Style = ListNumberStyle.UpperLetter } : l).ToList() };
        var (pushed, _) = Laid(new TextDocument(new[] { P("Plants") }) { Styles = sheet }, EditorViewMode.Page, 900, 600);
        pushed.SelectAll(); pushed.ApplyListDefinition(ListLibrary.Outline);
        var normal = pushed.ListMarkersLaid()[0];
        pushed.SelectAll(); pushed.ApplyListDefinition(wide);
        var part = pushed.ListMarkersLaid()[0];
        var s = pushed.Zoom * PageSetup.PointsToDips;
        Check("a number too wide for its room: the text at the next half-inch stop (1\"), the number where it was",
              part.Marker == "Part A:" && Math.Abs(part.TextX - normal.TextX - (72 - 18) * s) < 0.6 && Math.Abs(part.X - normal.X) < 0.6,
              $"text {(part.TextX - normal.TextX) / s:F1}pt on, number {part.X - normal.X:F1} DIPs");
    }
}

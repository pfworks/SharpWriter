using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>Each placed line: its paragraph, top, height, page and left edge.</summary>
    static List<(int Para, double Y, double Height, int Page, double X)> PlacedLines(DocumentEditor editor)
    {
        var lines = (System.Collections.IEnumerable)typeof(DocumentEditor).GetField("_lines", Hidden)!.GetValue(editor)!;
        var list = new List<(int, double, double, int, double)>();
        foreach (var line in lines)
        {
            var t = line.GetType();
            list.Add(((int)t.GetField("Para")!.GetValue(line)!, (double)t.GetField("Y")!.GetValue(line)!,
                      (double)t.GetField("Height")!.GetValue(line)!, (int)t.GetField("Page")!.GetValue(line)!, (double)t.GetField("X")!.GetValue(line)!));
        }
        return list;
    }

    static Paragraph StyledParagraph(StyleSheet styles, string style, string text) =>
        new(text.Length == 0 ? new List<Run>() : new List<Run> { new(text, styles.Get(style).Character) },
            StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(style)));

    static void Adventure()
    {
        Console.WriteLine("Adventure documents and paragraph boxes (14.1)");
        var system = AdventureSystem.Dnd5e;

        // ---- a new adventure ----
        var fresh = system.NewDocument(PageSetup.Default);
        Check("a new adventure is one, for 5e, with every adventure style",
              fresh.Adventure?.System == system.Id && AdventureStyles.All.All(fresh.Styles.Contains),
              string.Join(",", fresh.Styles.Names));
        Check("its page is two columns, its body Palatino",
              fresh.PageSetup.Columns == 2 && fresh.Styles.Get(StyleSheet.NormalStyle).Character.FontFamily == "Palatino Linotype");
        var sections = fresh.Sections();
        Check("its title runs across the page, in a one-column section the columns continue on from",
              sections.Count == 2 && sections[0].LastParagraph == 1 && sections[0].Setup.Columns == 1 &&
              sections[1].Start == SectionStart.Continuous && sections[1].Setup.Columns == 2);
        Check("its skeleton: title, the line saying who it is for, and a keyed area with boxed text after it",
              fresh.Paragraphs[0].Format.StyleName == "Title" && fresh.Paragraphs.Any(p => p.Format.StyleName == AdventureStyles.Area) &&
              fresh.Paragraphs.SkipWhile(p => p.Format.StyleName != AdventureStyles.Area).Skip(1).First().Format.Box != null);
        Check("an area heading is followed by read-aloud text, and is in the outline at level 3",
              fresh.Styles.Get(AdventureStyles.Area).NextStyle == AdventureStyles.ReadAloud &&
              DocumentOutline.Of(fresh).Any(e => e.Text == "A1. Entrance" && e.Level == 3));

        // ---- DCC (15.1) ----
        var dcc = AdventureSystem.Dcc.NewDocument(PageSetup.Default);
        Check("a DCC adventure: its own system, its styles with a Judge Note in place of the DM Note",
              dcc.Adventure?.Definition == AdventureSystem.Dcc && AdventureSystem.Dcc.StyleNames.All(dcc.Styles.Contains) &&
              dcc.Styles.Contains(AdventureStyles.JudgeNote) && !dcc.Styles.Contains(AdventureStyles.DmNote),
              string.Join(",", dcc.Styles.Names));
        Check("in black and white: headings black, read-aloud text grey and ruled all round, the judge's notes in italic",
              dcc.Styles.Get("Heading 1").Character.Foreground == "" && dcc.Styles.Get(AdventureStyles.ReadAloud).Paragraph.Box is { Edges: BoxEdges.All, Fill: "#E3E3E3" } &&
              dcc.Styles.Get(AdventureStyles.JudgeNote).Character.Italic);
        Check("its skeleton for a funnel, its areas keyed as the modules key them",
              dcc.Paragraphs[1].Text.Contains("0-level characters") && dcc.Paragraphs.Any(p => p.Format.StyleName == AdventureStyles.Area && p.Text.StartsWith("Area 1-1")));
        Check("no encounter budgets, its stat blocks one-paragraph lines, and no credit to give",
              !AdventureSystem.Dcc.HasEncounterBudgets && AdventureSystem.Dcc.StatBlocks == StatBlockKind.Line && AdventureSystem.Dcc.Credit == "" &&
              AdventureSystem.Dnd5e.HasEncounterBudgets && AdventureSystem.Find("dcc-rpg") == AdventureSystem.Dcc);
        var dccBack = DocumentFile.Deserialize(DocumentFile.Serialize(dcc));
        Check(".swdoc keeps that it is a DCC adventure", dccBack.Adventure?.Definition == AdventureSystem.Dcc && dccBack.Styles.Contains(AdventureStyles.JudgeNote));

        // ---- boxes laid out ----
        var styles = fresh.Styles;
        var words = string.Concat(Enumerable.Repeat("The torchlight flickers across the damp stones of the hall. ", 3));
        var paragraphs = new List<Paragraph>
        {
            StyledParagraph(styles, StyleSheet.NormalStyle, "Before the box."),
            StyledParagraph(styles, AdventureStyles.ReadAloud, words),
            StyledParagraph(styles, AdventureStyles.ReadAloud, "A second paragraph of boxed text."),
            StyledParagraph(styles, StyleSheet.NormalStyle, "Between."),
            StyledParagraph(styles, AdventureStyles.SidebarHeading, "Variant: Darkness"),
            StyledParagraph(styles, AdventureStyles.Sidebar, "The sidebar's text."),
            StyledParagraph(styles, StyleSheet.NormalStyle, ""),
        };
        var oneColumn = new TextDocument(paragraphs) { Styles = styles, Adventure = fresh.Adventure };
        oneColumn.PageSetup = PageSetup.Default;
        var (editor, _) = Laid(oneColumn, EditorViewMode.Page);
        var boxes = editor.BoxesForTesting();
        var lines = PlacedLines(editor);
        Check("two read-aloud paragraphs share one box; the sidebar and its heading another",
              boxes.Count == 2 && boxes[0].Fill == "#EEE5CE" && boxes[1].Fill == "#E0E5C1",
              string.Join(" | ", boxes.Select(b => $"{b.Fill} {b.Bounds}")));
        if (boxes.Count == 2)
        {
            var scale = editor.Zoom * PageSetup.PointsToDips;
            var readLines = lines.Where(l => l.Para is 1 or 2).ToList();
            var box = boxes[0].Bounds;
            Check("the box takes in its paragraphs' lines, with its padding above and below",
                  readLines.All(l => l.Y >= box.Y && l.Y + l.Height <= box.Bottom + 0.5) &&
                  Math.Abs(box.Y - (readLines[0].Y - ParagraphBox.Padding * scale)) < 0.6 &&
                  Math.Abs(box.Bottom - (readLines[^1].Y + readLines[^1].Height + ParagraphBox.Padding * scale)) < 0.6,
                  $"box {box}, first line at {readLines[0].Y}");
            var lastOfFirst = readLines.Last(l => l.Para == 1);
            var firstOfSecond = readLines.First(l => l.Para == 2);
            Check("paragraphs within one box are the box's gap apart, their own spacing set aside",
                  Math.Abs(firstOfSecond.Y - (lastOfFirst.Y + lastOfFirst.Height) - ParagraphBox.Gap * scale) < 0.6,
                  $"{firstOfSecond.Y - (lastOfFirst.Y + lastOfFirst.Height)}");
            var intro = lines.First(l => l.Para == 0);
            Check("the text either side keeps clear of it",
                  intro.Y + intro.Height < box.Y - 1 && lines.First(l => l.Para == 3).Y > box.Bottom + 1);
            Check("and stands Inset outside the text on the left",
                  Math.Abs(readLines[0].X - box.X - ParagraphBox.Inset * scale) < 1.5, $"text at {readLines[0].X}, box at {box.X}");
        }

        // ---- across a column ----
        var twoColumns = new TextDocument(new[]
        {
            StyledParagraph(styles, AdventureStyles.ReadAloud, string.Concat(Enumerable.Repeat(words, 30))),
            StyledParagraph(styles, StyleSheet.NormalStyle, ""),
        }) { Styles = styles, Adventure = fresh.Adventure };
        twoColumns.PageSetup = system.Page(PageSetup.Default);
        var (split, _) = Laid(twoColumns, EditorViewMode.Page);
        var splitBoxes = split.BoxesForTesting();
        Check("boxed text running on into the next column is boxed in each, closed at the break",
              splitBoxes.Count >= 2 && splitBoxes[1].Bounds.X > splitBoxes[0].Bounds.Right &&
              Math.Abs(splitBoxes[0].Bounds.Y - splitBoxes[1].Bounds.Y) < 0.5,
              string.Join(" | ", splitBoxes.Select(b => b.Bounds.ToString())));

        // ---- draft view and the text screen ----
        var (draft, _) = Laid(oneColumn, EditorViewMode.Draft);
        Check("draft view boxes it too", draft.BoxesForTesting().Count == 2);
        var (text, _) = Laid(oneColumn, EditorViewMode.Text);
        Check("and the text screen", text.BoxesForTesting().Count == 2);

        // ---- an ordinary document made an adventure ----
        var defaults = StyleSheet.CreateDefault();
        var ordinary = new TextDocument(new[]
        {
            StyledParagraph(defaults, "Heading 1", "A Heading"),
            new Paragraph(new[] { new Run("Plain and ", defaults.Get(StyleSheet.NormalStyle).Character),
                                  new Run("italic", defaults.Get(StyleSheet.NormalStyle).Character with { Italic = true }) },
                          StyleSheet.ApplyTo(ParagraphFormat.Default, defaults.Get(StyleSheet.NormalStyle)) with { IndentLeft = 30 }),
            StyledParagraph(defaults, StyleSheet.NormalStyle, ""),
        }) { Styles = defaults };
        Check("an ordinary document's file says nothing of adventures", !DocumentFile.Serialize(ordinary).Contains("Adventure"));
        var (restyled, restyledStyles) = system.Restyle(ordinary);
        Check("made an adventure, a heading takes the system's look",
              restyled[0].Runs[0].Format.FontFamily == "Palatino Linotype" && restyled[0].Runs[0].Format.Foreground == "#58180D");
        Check("text keeps what the user set: the italic word, and the indent",
              restyled[1].Runs[1].Format.Italic && !restyled[1].Runs[0].Format.Italic && restyled[1].Format.IndentLeft == 30 &&
              restyled[1].Runs[0].Format.FontFamily == "Palatino Linotype");

        var (making, _) = Laid(ordinary, EditorViewMode.Page);
        making.RestyleDocument(restyled, new DocumentState(restyledStyles, new AdventureSettings()));
        var madeOk = making.Document.Adventure != null && making.Document.Styles.Contains(AdventureStyles.ReadAloud);
        making.PerformUndo();
        Check("as one undo step, which takes back the styles and the adventure too",
              madeOk && making.Document.Adventure == null && !making.Document.Styles.Contains(AdventureStyles.ReadAloud) &&
              making.Document.Paragraphs[0].Runs[0].Format.FontFamily == defaults.Get("Heading 1").Character.FontFamily);
        making.PerformRedo();
        Check("and redo puts them back", making.Document.Adventure != null && making.Document.Styles.Contains(AdventureStyles.ReadAloud));

        // ---- saved ----
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(oneColumn));
        Check(".swdoc keeps that it is an adventure, and the boxes",
              back.Adventure?.System == system.Id && back.Paragraphs[1].Format.Box == oneColumn.Paragraphs[1].Format.Box &&
              back.Styles.Get(AdventureStyles.Sidebar).Paragraph.Box?.Edges == BoxEdges.TopBottom);
    }
}

using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    static void StatBlocks()
    {
        Console.WriteLine("Stat blocks (14.2)");
        var minus = StatBlockContent.Minus;

        // ---- what follows from the numbers ----
        var goblin = StatBlockContent.Sample;
        Check("modifiers from scores: 8 is -1, 15 is +2, 10 is +0, 1 is -5, 30 is +10",
              StatBlockContent.Modifier(8) == -1 && StatBlockContent.Modifier(15) == 2 && StatBlockContent.Modifier(10) == 0 &&
              StatBlockContent.Modifier(1) == -5 && StatBlockContent.Modifier(30) == 10);
        Check("signed as the books write them, with a true minus", StatBlockContent.Signed(-1) == minus + "1" && StatBlockContent.Signed(0) == "+0" && StatBlockContent.Signed(3) == "+3");
        Check("XP and proficiency by challenge rating: 1/4 is 50 and +2; 5 is 1,800 and +3; 17 is 18,000 and +6; 30 is 155,000 and +9",
              StatBlockContent.ExperienceFor(0.25) == 50 && StatBlockContent.ProficiencyFor(0.25) == 2 &&
              StatBlockContent.ExperienceFor(5) == 1800 && StatBlockContent.ProficiencyFor(5) == 3 &&
              StatBlockContent.ExperienceFor(17) == 18000 && StatBlockContent.ProficiencyFor(17) == 6 &&
              StatBlockContent.ExperienceFor(30) == 155000 && StatBlockContent.ProficiencyFor(30) == 9 &&
              StatBlockContent.ProficiencyFor(4) == 2 && StatBlockContent.ProficiencyFor(9) == 4);
        var saving = goblin with { ChallengeRating = "5", SaveProficiencies = new[] { Ability.Dex, Ability.Wis } };
        Check("a proficient save adds the proficiency bonus", saving.SaveBonus(Ability.Dex) == 5 && saving.SaveBonus(Ability.Wis) == 2 && saving.SaveBonus(Ability.Str) == -1);
        Check("initiative is the Dexterity modifier unless set", goblin.InitiativeBonus == 2 && (goblin with { Initiative = 5 }).InitiativeBonus == 5);

        var lines = goblin.Lines();
        var text = string.Join(" | ", lines.Select(l => l.Kind == StatLineKind.Abilities ? string.Join(",", l.Abilities!.Select(a => $"{a.Label} {a.Score} {a.Modifier} {a.Save}")) : l.Text));
        Check("the 2024 lines: name, type, AC with initiative, HP with dice, the abilities, CR with XP and PB, then the sections",
              lines[0].Text == "Goblin Warrior" && lines[1].Text == "Small Fey (Goblinoid), Chaotic Neutral" &&
              text.Contains("AC 15    Initiative +2 (12)") && text.Contains("HP 10 (3d6)") &&
              text.Contains($"Str 8 {minus}1 {minus}1,Dex 15 +2 +2,Con 10 +0 +0") && text.Contains("CR 1/4 (XP 50; PB +2)") &&
              lines.Count(l => l.Kind == StatLineKind.SectionHeading) == 2 && lines[^1].Text.StartsWith("Nimble Escape. "), text);
        Check("empty properties are left out, and Languages says None when there are none",
              !text.Contains("Resistances") && (goblin with { Languages = "" }).Lines().Any(l => l.Text == "Languages None"));

        var parsed = StatBlockContent.ParseEntries("Bite. Melee Attack Roll: +4.\n\nPack Tactics. Advantage when an ally is near.\nJust some text without a name");
        Check("entries read from text, a line each: the name up to the first full stop",
              parsed.Count == 3 && parsed[0] == new StatEntry("Bite", "Melee Attack Roll: +4.") && parsed[2].Name == "" &&
              StatBlockContent.ParseEntries(StatBlockContent.EntriesText(parsed)).SequenceEqual(parsed));
        Check("equal when they say the same, lists and all; JSON and base64 round trip",
              goblin.Equals(StatBlockContent.FromJson(goblin.ToJson())) && goblin.Equals(StatBlockContent.FromBase64(goblin.ToBase64())) &&
              !goblin.Equals(goblin with { Name = "Other" }));

        // ---- laid out ----
        var styles = AdventureSystem.Dnd5e.Styles(StyleSheet.CreateDefault(AdventureSystem.Dnd5e.BodyFormat));
        var body = styles.Get(StyleSheet.NormalStyle);
        var document = new TextDocument(new[]
        {
            new Paragraph("Before the goblin.", body.Character),
            new Paragraph(new[] { Run.ForStatBlock(goblin, body.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, body)),
            new Paragraph("After the goblin.", body.Character),
        }) { Styles = styles };
        var (editor, _) = Laid(document, EditorViewMode.Page);
        var rows = editor.StatRowsForTesting();
        var placed = PlacedLines(editor);
        Check("its rows: the top, a row a line, the bottom", rows.Count == lines.Count + 2 && rows[0].Text == "<top>" && rows[^1].Text == "<bottom>" &&
              rows[1].Text == "Goblin Warrior", $"{rows.Count} rows for {lines.Count} lines");
        Check("stacked one under the next, the text after it below the last",
              rows.Zip(rows.Skip(1)).All(p => Math.Abs(p.First.Bounds.Bottom - p.Second.Bounds.Y) < 0.5) &&
              placed.First(l => l.Para == 2).Y >= rows[^1].Bounds.Bottom - 0.5);
        Check("an entry's text wraps within the block, taller than one line",
              rows.First(r => r.Text.StartsWith("Scimitar")).Bounds.Height > rows.First(r => r.Text.StartsWith("Speed")).Bounds.Height * 1.5);

        // In two columns, a long block runs on into the next.
        var many = goblin with { Traits = Enumerable.Range(1, 30).Select(n => new StatEntry($"Trait {n}", "A long trait that goes on for a while, so that the block needs more than one column to hold it all.")).ToList() };
        var columns = new TextDocument(new[]
        {
            new Paragraph(new[] { Run.ForStatBlock(many, body.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, body)),
            new Paragraph("", body.Character),
        }) { Styles = styles };
        columns.PageSetup = AdventureSystem.Dnd5e.Page(PageSetup.Default);
        var (twoColumns, _) = Laid(columns, EditorViewMode.Page);
        var columnRows = twoColumns.StatRowsForTesting();
        var lefts = columnRows.Select(r => Math.Round(r.Bounds.X)).Distinct().Count();
        Check("a long block runs on into the next column, no row past the page's foot", lefts >= 2 &&
              columnRows.All(r => r.Bounds.Bottom <= columnRows.Where(o => o.Page == r.Page).Max(o => o.Bounds.Bottom) + 0.5), $"{lefts} columns");

        // Draft view and the text screen.
        var (draft, _) = Laid(document, EditorViewMode.Draft);
        Check("draft view lays it out too", draft.StatRowsForTesting().Count == rows.Count);
        var (screen, _) = Laid(document, EditorViewMode.Text);
        var screenRows = screen.StatRowsForTesting();
        Check("the text screen: whole cells a row", screenRows.Count == rows.Count &&
              screenRows.All(r => Math.Abs(r.Bounds.Height / screen.TextCell.Height - Math.Round(r.Bounds.Height / screen.TextCell.Height)) < 0.01));

        // ---- using it ----
        editor.SetSelection(document.StartOfParagraph(1), document.StartOfParagraph(1) + 1);
        Check("selected, it is the current stat block", editor.CurrentStatBlock?.Name == "Goblin Warrior");
        editor.ReplaceStatBlock(goblin with { Name = "Goblin Boss", ArmorClass = 17 });
        Check("replaced in place, as one undo step", editor.Document.Paragraphs.Count == 3 && editor.Document.StatBlockAt(document.StartOfParagraph(1))?.Name == "Goblin Boss");
        editor.PerformUndo();
        Check("which undo takes back", editor.Document.StatBlockAt(document.StartOfParagraph(1))?.Name == "Goblin Warrior");

        var inserting = new TextDocument(new[] { new Paragraph("Before after", body.Character) }) { Styles = styles };
        var (insert, _) = Laid(inserting, EditorViewMode.Page);
        insert.SetSelection(7, 7);
        insert.InsertStatBlock(goblin);
        Check("inserted in a paragraph of its own, splitting the one it was in",
              string.Join("|", insert.Document.Paragraphs.Select(p => p.Text.Replace(Run.ObjectReplacement, '#'))) == "Before |#|after");

        var saved = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Check(".swdoc keeps the whole creature", saved.StatBlockAt(saved.StartOfParagraph(1))?.Equals(document.StatBlockAt(document.StartOfParagraph(1))) == true);

        // ---- DCC's line (15.2) ----
        var dcc = StatBlockContent.DccSample;
        var dccLines = dcc.Lines();
        Check("DCC's line: one paragraph, the name and number in bold, the rest as the modules write it",
              dccLines.Count == 1 && dccLines[0].Spans[0] is { Text: "Goblin (1d6): ", Bold: true } &&
              dccLines[0].Spans[1].Text == "Init +1; Atk bite +1 melee (1d4) or spear +1 melee (1d8); AC 10; HD 1d6; hp 4 each; MV 20'; Act 1d20; " +
                                          "SP infravision 60'; SV Fort +0, Ref +1, Will -1; AL C.", dccLines[0].Text);
        Check("no SP when it has none, hp from the number when there is no text, and one alone has no number",
              (dcc with { Special = "", HitPointsText = "", HitPoints = 7, Appearing = "" }).Lines()[0].Text ==
              "Goblin: Init +1; Atk bite +1 melee (1d4) or spear +1 melee (1d8); AC 10; HD 1d6; hp 7; MV 20'; Act 1d20; SV Fort +0, Ref +1, Will -1; AL C.");
        var dccDocument = new TextDocument(new[]
        {
            new Paragraph("Before the goblins.", body.Character),
            new Paragraph(new[] { Run.ForStatBlock(dcc, body.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, body)),
            new Paragraph("After them.", body.Character),
        }) { Styles = styles };
        var (dccEditor, _) = Laid(dccDocument, EditorViewMode.Page);
        var dccRows = dccEditor.StatRowsForTesting();
        var dccPlaced = PlacedLines(dccEditor);
        Check("laid out as a paragraph: a row for the line, wrapped, between thin top and foot rows, the text after below it",
              dccRows.Count == 3 && dccRows[1].Text.StartsWith("Goblin (1d6): ") && dccRows[1].Bounds.Height > body.Character.FontSize * 2 &&
              dccRows[0].Bounds.Height < dccRows[1].Bounds.Height && dccRows[2].Bounds.Height < body.Character.FontSize &&
              dccPlaced.First(l => l.Para == 2).Y >= dccRows[^1].Bounds.Bottom - 0.5,
              string.Join(" | ", dccRows.Select(r => $"{r.Text[..Math.Min(12, r.Text.Length)]} {r.Bounds.Height:0.#}")));
        var (dccScreen, _) = Laid(dccDocument, EditorViewMode.Text);
        var dccScreenRows = dccScreen.StatRowsForTesting();
        Check("and on the text screen, whole cells, its top and foot taking none",
              dccScreenRows.Count == 3 && dccScreenRows[2].Bounds.Height == 0 && dccScreenRows[1].Bounds.Height >= dccScreen.TextCell.Height * 2);
        Check("kept whole in .swdoc, a line still",
              DocumentFile.Deserialize(DocumentFile.Serialize(dccDocument)).StatBlockAt(dccDocument.StartOfParagraph(1)) is { Kind: StatBlockKind.Line } back && back.Equals(dcc));
    }
}

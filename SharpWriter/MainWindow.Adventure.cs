using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Adventure documents (Phase 14): File ▸ New Adventure, Format ▸ Make This an
// Adventure, and the Adventure menu, shown only while an adventure is in front.
public partial class MainWindow
{
    /// <summary>
    /// The Adventure menu for an adventure, as its system has it — its note
    /// style's name, the library and the encounter builder only where the
    /// system has them — and the way to make one for anything else.
    /// </summary>
    private void UpdateAdventureMenu()
    {
        var system = Editor.Document.Adventure?.Definition;
        var adventure = system != null;
        var changed = MenuAdventure.IsVisible != adventure;
        MenuAdventure.IsVisible = adventure;
        MenuMakeAdventure.IsVisible = !adventure;

        if (system != null && MenuNoteStyle.Tag as string != system.NoteStyle)
        {
            MenuNoteStyle.Tag = system.NoteStyle;
            MenuNoteStyle.Header = "_" + system.NoteStyle;
            MenuSrdLibrary.IsVisible = SrdData.For(system) != null;
            MenuSrdLibrary.Header = system == AdventureSystem.Dnd5e ? "SRD _Library..." : "Reference _Library...";   // "SRD" is 5e's name for it
            MenuEncounter.IsVisible = system.HasEncounterBudgets;
            MenuInsertStatBlock.Header = system.StatBlocks == StatBlockKind.Line ? "Insert S_tat Line..." : "Insert Stat _Block...";
            MenuEditStatBlock.Header = system.StatBlocks == StatBlockKind.Line ? "_Edit Stat Line..." : "_Edit Stat Block...";
            changed = true;
        }

        // The text screen's bar shows the menus as they are.
        if (changed && InTextScreen) RedrawTextScreen();
    }

    /// <summary>The system a menu item names in its tag; 5e when it names none.</summary>
    private static AdventureSystem SystemOf(object? sender) =>
        AdventureSystem.Find((sender as MenuItem)?.Tag as string) ?? AdventureSystem.Dnd5e;

    private void OnNewAdventure(object? sender, RoutedEventArgs e)
    {
        var system = SystemOf(sender);
        var tab = new DocumentTab();
        AddTab(tab, copyViewFrom: _tab);
        SwitchTo(tab);
        LoadDocument(system.NewDocument(DefaultPageSetup()), null);
        Editor.SelectRange(0, Editor.Document.Paragraphs[0].Length);   // the title, to type over
        SetStatus(WithColumnsHint($"New {system.Name} adventure: the Adventure menu has its styles"));
    }

    /// <summary>The document in front becomes an adventure: its styles restyled to the system's look, as one undo step.</summary>
    private void OnMakeAdventure(object? sender, RoutedEventArgs e)
    {
        if (Editor.Document.Adventure != null) return;
        var system = SystemOf(sender);
        var (paragraphs, styles) = system.Restyle(Editor.Document);
        Editor.RestyleDocument(paragraphs, new DocumentState(styles, new AdventureSettings { System = system.Id }));
        SyncToolbarToCaret();
        SetStatus($"Now a {system.Name} adventure: its styles are in the Adventure menu. Page Setup changes the columns.");
    }

    /// <summary>An adventure goes back to being an ordinary document; its styles stay, as one undo step.</summary>
    private void OnMakeOrdinary(object? sender, RoutedEventArgs e)
    {
        if (Editor.Document.Adventure == null) return;
        Editor.RestyleDocument(Editor.Document.Paragraphs.ToList(), new DocumentState(Editor.Document.Styles, null));
        SyncToolbarToCaret();
        SetStatus("Now an ordinary document: its styles are kept");
    }

    /// <summary>Adventure ▸ Insert Stat Block: the dialog, starting from a sample to write over; the block in a paragraph of its own.</summary>
    private async void OnInsertStatBlock(object? sender, RoutedEventArgs e)
    {
        if (Editor.Document.Paragraphs[Editor.CaretParagraph].Format.InTable)
        {
            SetStatus("A stat block goes in the body of the document, not in a table");
            return;
        }
        var format = Editor.Document.Styles.Get(StyleSheet.NormalStyle).Character;
        var kind = Editor.Document.Adventure?.Definition.StatBlocks ?? StatBlockKind.Box;
        var block = await StatDialog(kind, null, format);
        if (block == null) { Editor.Focus(); return; }
        Editor.InsertStatBlock(block);
        Editor.Focus();
        SetStatus($"Stat block inserted: {block.Name}. Double-click it to edit it");
    }

    /// <summary>The dialog for a kind of stat block: the 2024 box's, or DCC's line's.</summary>
    private Task<StatBlockContent?> StatDialog(StatBlockKind kind, StatBlockContent? existing, CharacterFormat format) => kind switch
    {
        StatBlockKind.Line => DccStatWindow.ShowAsync(this, existing, Editor, format),
        StatBlockKind.Pathfinder1 or StatBlockKind.Pathfinder2 => PathfinderStatWindow.ShowAsync(this, kind, existing, Editor, format),
        _ => StatBlockWindow.ShowAsync(this, existing, Editor, format),
    };

    /// <summary>Adventure ▸ Edit Stat Block, or a double-click on one: the dialog on the stat block at the caret.</summary>
    private async void OnEditStatBlock(object? sender, RoutedEventArgs e)
    {
        if (Editor.CurrentStatBlock is not { } existing)
        {
            SetStatus("Put the caret on a stat block, or click one, to edit it");
            return;
        }
        var format = Editor.Document.Styles.Get(StyleSheet.NormalStyle).Character;
        var block = await StatDialog(existing.Kind, existing, format);
        if (block != null && !block.Equals(existing))
        {
            Editor.ReplaceStatBlock(block);
            SetStatus($"Stat block changed: {block.Name}");
        }
        Editor.Focus();
    }

    /// <summary>
    /// Adventure ▸ SRD Library: an entry from the system's reference content
    /// at the caret — a monster as a stat block, anything else as paragraphs —
    /// and, the first time, the credit its licence asks for at the document's end.
    /// </summary>
    private async void OnSrdLibrary(object? sender, RoutedEventArgs e)
    {
        var system = Editor.Document.Adventure?.Definition ?? AdventureSystem.Dnd5e;
        if (SrdData.For(system) is not { } library)
        {
            SetStatus($"There is no reference library for {system.Name}");
            return;
        }
        if (Editor.Document.Paragraphs[Editor.CaretParagraph].Format.InTable)
        {
            SetStatus("SRD entries go in the body of the document, not in a table");
            return;
        }

        var entry = await SrdLibraryWindow.ShowAsync(this, library, Editor, Editor.Document.Styles);
        if (entry == null) { Editor.Focus(); return; }

        if (entry.Monster is { } monster) Editor.InsertStatBlock(monster);
        else Editor.InsertParagraphs(SrdLibrary.ToParagraphs(entry, Editor.Document.Styles));

        var credited = !library.IsCredited(Editor.Document);
        if (credited) Editor.AppendParagraphs(library.CreditParagraphs(Editor.Document.Styles));
        Editor.Focus();
        SetStatus(credited
            ? $"Inserted {entry.Name} from the {library.Source}. Its licence's credit is now at the end of the document."
            : $"Inserted {entry.Name} from the {library.Source}");
    }

    /// <summary>
    /// Adventure ▸ Encounter Builder: the party and monsters, weighed against
    /// the XP budgets. What it inserts at the caret is a DM note summing the
    /// encounter up, and, if asked, the stat blocks of monsters the document
    /// does not have yet — with the SRD's credit, the first time one of its
    /// monsters goes in. The party is kept with the adventure for next time.
    /// </summary>
    private async void OnEncounterBuilder(object? sender, RoutedEventArgs e)
    {
        var adventure = Editor.Document.Adventure;
        var system = adventure?.Definition ?? AdventureSystem.Dnd5e;
        if (Editor.Document.Paragraphs[Editor.CaretParagraph].Format.InTable)
        {
            SetStatus("An encounter goes in the body of the document, not in a table");
            return;
        }

        var inDocument = Editor.Document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsStatBlock).Select(r => r.StatBlock!).ToList();
        var library = SrdData.For(system);
        var rules = EncounterRules.For(system) ?? EncounterRules.Dnd5e;
        var result = await EncounterWindow.ShowAsync(this, inDocument, library, adventure?.Party, rules);
        if (result == null) { Editor.Focus(); return; }

        if (adventure != null) Editor.Document.Adventure = adventure with { Party = result.Party };

        var styles = Editor.Document.Styles;
        var note = styles.Get(styles.Contains(system.NoteStyle) ? system.NoteStyle : StyleSheet.NormalStyle);
        var paragraphs = new List<Paragraph>
        {
            new(new List<Run> { new(rules.Summary(result.Party, result.Monsters), note.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, note)),
        };
        var names = inDocument.Select(b => b.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = result.InsertStatBlocks ? result.Monsters.Where(m => !names.Contains(m.Monster.Name)).Select(m => m.Monster).ToList() : new List<StatBlockContent>();
        var normal = styles.Get(StyleSheet.NormalStyle);
        foreach (var block in added)
            paragraphs.Add(new Paragraph(new[] { Run.ForStatBlock(block, normal.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, normal)));
        Editor.InsertParagraphs(paragraphs);

        // The SRD's monsters among those put in: its credit, once.
        var credited = false;
        if (library != null && added.Any(b => library.Entries.Any(entry => entry.Monster?.Equals(b) == true)) && !library.IsCredited(Editor.Document))
        {
            Editor.AppendParagraphs(library.CreditParagraphs(styles));
            credited = true;
        }
        Editor.Focus();
        var rating = rules.Rate(rules.Experience(result.Monsters, result.Party), rules.Budgets(result.Party));
        SetStatus($"{rating} encounter inserted" + (added.Count > 0 ? $", with {added.Count} stat block{(added.Count == 1 ? "" : "s")}" : "") +
                  (credited ? ". The SRD's credit is now at the end of the document." : ""));
    }

    private void OnAdventureStyle(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string style }) ApplyStyle(style);
    }
}

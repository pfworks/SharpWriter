using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

// The navigation pane (13.1) and rearranging by outline (13.2): the window
// shows the front document's outline in the pane, takes the caret to a
// heading chosen there, and carries out the moves and re-levelling the pane
// asks for — each one undo step. On the text screen a Navigation box does the
// same; Alt+Shift with an arrow does it from the document, as in Word.
public partial class MainWindow
{
    /// <summary>The pane is wanted; it shows unless the text screen is up.</summary>
    private bool _navigationWanted;

    private void SetUpNavigation()
    {
        NavPane.HeadingChosen += entry =>
        {
            Editor.GoToParagraph(entry.Paragraph);
            Editor.Focus();
            SetStatus($"Went to “{entry.Text}”");
        };
        NavPane.SectionMoveRequested += (entry, before) => MoveSection(entry, before);
        NavPane.SectionStepRequested += (entry, step) => StepSection(entry, step);
        NavPane.LevelChangeRequested += (entry, delta) => ChangeHeadingLevel(entry, delta);
        NavPane.CloseRequested += () => SetNavigationPane(false);

        NavPane.Width = Math.Clamp(_prefs.NavigationPaneWidth, 140, 600);
        SetNavigationPane(_prefs.NavigationPaneVisible, announce: false);
    }

    private void OnToggleNavigation(object? sender, RoutedEventArgs e)
    {
        if (InTextScreen) _ = ShowTextNavigationAsync();
        else SetNavigationPane(!_navigationWanted);
    }

    private void SetNavigationPane(bool wanted, bool announce = true)
    {
        _navigationWanted = wanted;
        MenuNavigation.Header = (wanted ? "✓ " : "  ") + "_Navigation Pane";
        UpdateNavigationVisibility();
        RefreshNavigation();
        if (announce) SetStatus(wanted ? "Navigation pane: click a heading to go to it, drag one to move its section" : "Navigation pane closed");
        if (!wanted) Editor.Focus();
    }

    /// <summary>Shown when wanted, and never on the text screen.</summary>
    private void UpdateNavigationVisibility()
    {
        var shown = _navigationWanted && !InTextScreen;
        NavPane.IsVisible = shown;
        NavSplitter.IsVisible = shown;
    }

    /// <summary>The front document's outline, afresh: after edits, a switch of document, a load.</summary>
    private void RefreshNavigation()
    {
        if (!NavPane.IsVisible) return;
        NavPane.Show(DocumentOutline.Of(Editor.Document), Editor.CaretParagraph, Editor.Document.Paragraphs.Count);
    }

    /// <summary>The caret moved: the pane's highlight follows it.</summary>
    private void FollowInNavigation()
    {
        if (NavPane.IsVisible) NavPane.Follow(Editor.CaretParagraph);
    }

    // ========================================
    // REARRANGING
    // ========================================

    /// <summary>A heading's section moved to stand before a paragraph, as one undo step.</summary>
    private bool MoveSection(OutlineEntry entry, int before)
    {
        var paragraphs = Editor.Document.Paragraphs;
        var moved = DocumentOutline.MoveSection(paragraphs, entry, before);
        if (moved == null) return false;

        // Where the heading has gone: the same paragraph object, now elsewhere.
        var heading = paragraphs[entry.Paragraph];
        var landed = moved.FindIndex(p => ReferenceEquals(p, heading));
        Editor.RearrangeParagraphs(moved, landed);
        RefreshNavigation();
        NavPane.Select(landed);

        var target = before < paragraphs.Count ? DocumentOutline.Display(paragraphs[before]) : null;
        SetStatus(target != null ? $"Moved “{entry.Text}” above “{target}”" : $"Moved “{entry.Text}” to the end");
        return true;
    }

    /// <summary>A section stepped past its neighbour at the same level, up or down.</summary>
    private void StepSection(OutlineEntry entry, int step)
    {
        var outline = DocumentOutline.Of(Editor.Document);
        entry = outline.FirstOrDefault(e => e.Paragraph == entry.Paragraph) ?? entry;
        var before = step < 0 ? DocumentOutline.PlaceAbove(outline, entry) : DocumentOutline.PlaceBelow(outline, entry);
        if (before == null || !MoveSection(entry, before.Value))
            SetStatus(step < 0 ? $"“{entry.Text}” is already first at its level" : $"“{entry.Text}” is already last at its level");
    }

    /// <summary>A heading promoted or demoted with the headings under it, as one undo step.</summary>
    private void ChangeHeadingLevel(OutlineEntry entry, int delta)
    {
        var document = Editor.Document;
        var outline = DocumentOutline.Of(document);
        entry = outline.FirstOrDefault(e => e.Paragraph == entry.Paragraph) ?? entry;
        var changed = DocumentOutline.ChangeLevel(document, entry, delta);
        if (changed == null)
        {
            var style = document.Paragraphs[entry.Paragraph].Format.StyleName;
            SetStatus(!style.StartsWith("Heading ", StringComparison.Ordinal)
                ? $"Only Heading 1–3 can be promoted or demoted; “{entry.Text}” is a {style}"
                : delta < 0 ? $"“{entry.Text}” is as high as headings go"
                            : $"Demoting “{entry.Text}” would take a heading under it below Heading 3");
            return;
        }
        Editor.RearrangeParagraphs(changed, entry.Paragraph);
        RefreshNavigation();
        NavPane.Select(entry.Paragraph);
        SetStatus($"{(delta < 0 ? "Promoted" : "Demoted")} “{entry.Text}” to {changed[entry.Paragraph].Format.StyleName}");
    }

    /// <summary>
    /// Alt+Shift with an arrow in the document: the heading the caret is in is
    /// promoted, demoted, or moved with its section, as in Word. True if the key was used.
    /// </summary>
    private bool OutlineKey(Key key)
    {
        if (key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return false;
        var outline = DocumentOutline.Of(Editor.Document);
        var heading = outline.FirstOrDefault(e => e.Paragraph == Editor.CaretParagraph);
        if (heading == null)
        {
            SetStatus("Put the caret in a heading to promote, demote or move it (Alt+Shift with an arrow)");
            return true;
        }
        switch (key)
        {
            case Key.Left: ChangeHeadingLevel(heading, -1); break;
            case Key.Right: ChangeHeadingLevel(heading, +1); break;
            case Key.Up: StepSection(heading, -1); break;
            case Key.Down: StepSection(heading, +1); break;
        }
        return true;
    }

    // ========================================
    // THE TABLE OF CONTENTS (13.3)
    // ========================================

    /// <summary>Insert > Table of Contents: one at the caret, in a paragraph of its own, always up to date.</summary>
    private void OnInsertContents(object? sender, RoutedEventArgs e)
    {
        if (Editor.Document.Paragraphs[Editor.CaretParagraph].Format.InTable)
        {
            SetStatus("A table of contents goes in the body of the document, not in a table");
            return;
        }
        var toc = new TocContent();
        Editor.InsertContents(toc);
        var headings = DocumentOutline.Of(Editor.Document).Count(entry => DocumentEditor.ListedInContents(Editor.Document, entry, toc));
        SetStatus(headings == 0
            ? "Table of contents inserted: give paragraphs Heading styles and they appear in it"
            : $"Table of contents inserted, listing {headings} heading{(headings == 1 ? "" : "s")}: Ctrl+click an entry to go to it");
        Editor.Focus();
    }

    // ========================================
    // THE WIDTH HANDLE
    // ========================================

    private bool _resizingNavigation;

    private void OnNavSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        _resizingNavigation = true;
        e.Pointer.Capture(NavSplitter);
        e.Handled = true;
    }

    private void OnNavSplitterMoved(object? sender, PointerEventArgs e)
    {
        if (!_resizingNavigation) return;
        var x = e.GetPosition(NavPane).X;
        NavPane.Width = Math.Clamp(x, 140, Math.Max(160, Bounds.Width / 2));
    }

    private void OnNavSplitterReleased(object? sender, PointerReleasedEventArgs e)
    {
        _resizingNavigation = false;
        e.Pointer.Capture(null);
    }

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    /// <summary>
    /// The navigation pane on the text screen: the headings as an indented
    /// list, Enter to go to one, and buttons to move and re-level, which keep
    /// the box open so several moves can be made.
    /// </summary>
    private async Task ShowTextNavigationAsync()
    {
        var outline = DocumentOutline.Of(Editor.Document);
        static string Line(OutlineEntry e) => new string(' ', (e.Level - 1) * 2) + e.Text;

        var box = new TextDialog("Navigation", 66, 20);
        if (outline.Count == 0)
            box.Add(TextLabel.Literal("No headings yet: give a paragraph a Heading style (Ctrl+Alt+1).", 2, 1));
        var list = box.Add(new TextList(outline.Select(Line).ToList(),
            Math.Max(0, outline.ToList().FindIndex(e => e == DocumentOutline.Containing(outline, Editor.CaretParagraph))))
            { Column = 2, Row = outline.Count == 0 ? 3 : 1, Width = 60, Height = 13 });
        box.Buttons(("_Go To", "go", true, false), ("_Up", "up", false, false), ("_Down", "down", false, false),
                    ("_Promote", "promote", false, false), ("D_emote", "demote", false, false), ("Close", "close", false, true));
        box.Add(TextLabel.Literal("Up/Down move a section; Promote/Demote change its level.", 2, 15));
        box.Focus(list);

        OutlineEntry? Chosen() => list.Selected >= 0 && list.Selected < outline.Count ? outline[list.Selected] : null;
        void Relist(int keepParagraph)
        {
            outline = DocumentOutline.Of(Editor.Document);
            list.Items = outline.Select(Line).ToList();
            var at = outline.ToList().FindIndex(e => e.Paragraph == keepParagraph);
            if (at >= 0) list.Select(at);
        }

        var goTo = (OutlineEntry?)null;
        list.Chosen += _ => { goTo = Chosen(); box.Close("go"); };
        box.OnButton = id =>
        {
            var entry = Chosen();
            if (entry == null) return id is "close" or "go";
            switch (id)
            {
                case "go": goTo = entry; return true;
                case "up":
                case "down":
                {
                    var heading = Editor.Document.Paragraphs[entry.Paragraph];
                    StepSection(entry, id == "up" ? -1 : +1);
                    var landed = Editor.Document.Paragraphs.ToList().FindIndex(p => ReferenceEquals(p, heading));
                    Relist(landed >= 0 ? landed : entry.Paragraph);
                    return false;
                }
                case "promote":
                case "demote":
                    ChangeHeadingLevel(entry, id == "promote" ? -1 : +1);
                    Relist(entry.Paragraph);
                    return false;
            }
            return true;
        };

        await ShowTextDialogAsync(box);
        if (goTo != null)
        {
            Editor.GoToParagraph(goTo.Paragraph);
            SetStatus($"Went to “{goTo.Text}”");
        }
    }
}

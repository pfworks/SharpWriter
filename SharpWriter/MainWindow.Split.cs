using System;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace SharpWriter;

// View ▸ Split Window (Phase 51), as Word's View ▸ Split: the document in two
// panes, one above the other, each with its own place, caret, view and zoom;
// an edit in either is in both. The window's menus, toolbar, ruler and status
// bar act on the pane being worked in.
public partial class MainWindow
{
    /// <summary>View ▸ Split Window (Ctrl+Alt+S): splits the front document at half its height, or removes the split.</summary>
    private void OnToggleSplit(object? sender, RoutedEventArgs e)
    {
        if (_tab.IsSplit)
        {
            RemoveSplit(_tab);
            SetStatus("Split removed");
            Editor.Focus();
            return;
        }
        if (InTextScreen)
        {
            SetStatus("Text mode shows one pane: switch to Draft or Page Layout to split the window");
            return;
        }
        SplitTab(_tab);
        SetStatus("Window split: each pane scrolls on its own; drag the bar between to resize, Ctrl+Alt+S to remove it");
    }

    /// <summary>Splits a document's window, the lower pane heard as the upper one is.</summary>
    internal void SplitTab(DocumentTab tab, double at = 0.5)
    {
        if (tab.IsSplit) return;
        var second = tab.Split(at);
        tab.UnwireSecond = WireEditor(tab, second);
        ApplyKeyboardMode(tab);
        SyncPanes(tab);
        if (tab == _tab) PaneChanged();
    }

    private void RemoveSplit(DocumentTab tab)
    {
        tab.RemoveSplit();
        if (tab == _tab) PaneChanged();
    }

    /// <summary>
    /// The pane worked in has changed, or the split has come or gone: the menus,
    /// toolbar, ruler and status bar are brought into step with it.
    /// </summary>
    private void PaneChanged()
    {
        SyncPanes(_tab);
        MenuSplit.Header = (_tab.IsSplit ? "✓ " : "  ") + "Sp_lit Window";
        var mode = Editor.ViewMode;
        MenuViewDraft.Header = mode == EditorViewMode.Draft ? "● _Draft" : "  _Draft";
        MenuViewPage.Header = mode == EditorViewMode.Page ? "● _Page Layout" : "  _Page Layout";
        MenuViewText.Header = mode == EditorViewMode.Text ? "● Te_xt Mode" : "  Te_xt Mode";
        UpdateCaretStatus();
        UpdatePageStatus();
        UpdateOvertypeStatus();
        SyncToolbarToCaret();
        RedrawRuler();
        FollowInNavigation();
        FollowInComments();
    }

    /// <summary>The pane not being worked in takes the other's look (theme, guides, spelling), keeping its own view and zoom.</summary>
    private void SyncPanes(DocumentTab tab)
    {
        if (!tab.IsSplit) return;
        var other = tab.Editor == tab.FirstEditor ? tab.SecondEditor! : tab.FirstEditor;
        var otherScroller = tab.Editor == tab.FirstEditor ? tab.SecondScroller! : null;
        other.CopyLookFrom(tab.Editor);
        var palette = PagePalette;
        IBrush Behind(EditorViewMode mode) => MakeBrush(mode == EditorViewMode.Page ? palette.Desk : palette.EditorBg);
        if (otherScroller != null) otherScroller.Background = Behind(other.ViewMode);
        else
        {
            // The first pane's scroller is not the tab's Scroller while the second is worked in.
            if (other.Parent is Avalonia.Controls.ScrollViewer first) first.Background = Behind(other.ViewMode);
        }
    }

    /// <summary>For the harnesses: the front document's panes, the upper first.</summary>
    public (DocumentEditor Upper, DocumentEditor? Lower) Panes => (_tab.FirstEditor, _tab.SecondEditor);
}

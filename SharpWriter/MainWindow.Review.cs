using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// The Review menu (16.2): tracking changes, going from one to the next,
// accepting and rejecting them, and how they are shown. Tracking belongs to
// the document; the view belongs to the window, so every tab shows the same.
public partial class MainWindow
{
    private MarkupView _markupView = MarkupView.All;

    /// <summary>Whose changes and comments are made here: the User Name preference, or the Windows account's name.</summary>
    private string AuthorName => string.IsNullOrWhiteSpace(_prefs.UserName) ? Environment.UserName : _prefs.UserName.Trim();

    /// <summary>Tools > User Name: the name every document's changes and comments are marked with from now on.</summary>
    private async void OnUserName(object? sender, RoutedEventArgs e)
    {
        var chosen = await UserNameWindow.ShowAsync(this, _prefs.UserName);
        if (chosen == null) return;
        _prefs.UserName = chosen;
        foreach (var tab in _tabs) foreach (var pane in tab.Editors) pane.Author = AuthorName;
        SetStatus($"Changes and comments are marked as {AuthorName}'s");
        Editor.Focus();
    }

    private void UpdateReviewMenu()
    {
        MenuTrackChanges.Header = (Editor.TrackChanges ? "✓ " : "  ") + "_Track Changes";
        MenuMarkupAll.Header = (_markupView == MarkupView.All ? "● " : "  ") + "_All Markup";
        MenuMarkupFinal.Header = (_markupView == MarkupView.Final ? "● " : "  ") + "_Final";
        MenuMarkupOriginal.Header = (_markupView == MarkupView.Original ? "● " : "  ") + "_Original";
    }

    private void OnToggleTrackChanges(object? sender, RoutedEventArgs e)
    {
        Editor.TrackChanges = !Editor.TrackChanges;
        UpdateOvertypeStatus();
        SetStatus(Editor.TrackChanges
            ? $"Track Changes on: edits are marked as {Editor.Author}'s"
            : "Track Changes off: the changes already marked stay until accepted or rejected");
        Editor.Focus();
    }

    private void OnNextChange(object? sender, RoutedEventArgs e) => GoToChange(+1);
    private void OnPreviousChange(object? sender, RoutedEventArgs e) => GoToChange(-1);

    private void GoToChange(int direction)
    {
        if (Editor.GoToChange(direction)) DescribeChange();
        else SetStatus(direction > 0 ? "No more changes after this" : "No more changes before this");
        Editor.Focus();
    }

    /// <summary>The status line says what the selected change is and whose.</summary>
    private void DescribeChange()
    {
        if (Editor.CurrentChange is not { } change) return;
        var what = (change.Revision.Kind, change.IsParagraphMark) switch
        {
            (RevisionKind.Insert, true) => "Inserted paragraph",
            (RevisionKind.Delete, true) => "Deleted paragraph mark",
            (RevisionKind.Insert, _) => "Inserted",
            _ => "Deleted",
        };
        SetStatus($"{what}: {change.Revision.Author}, {change.Revision.Date:d MMM yyyy HH:mm}");
    }

    private void OnAcceptChange(object? sender, RoutedEventArgs e) => Resolve(accept: true, all: false);
    private void OnRejectChange(object? sender, RoutedEventArgs e) => Resolve(accept: false, all: false);
    private void OnAcceptAllChanges(object? sender, RoutedEventArgs e) => Resolve(accept: true, all: true);
    private void OnRejectAllChanges(object? sender, RoutedEventArgs e) => Resolve(accept: false, all: true);

    private void Resolve(bool accept, bool all)
    {
        var verb = accept ? "Accepted" : "Rejected";
        var count = all ? Editor.Changes.Count : 0;
        if (!Editor.ResolveChanges(accept, all))
            SetStatus(all ? "There are no tracked changes" : "No change here: Next Change finds one");
        else if (all)
            SetStatus($"{verb} all {count} change{(count == 1 ? "" : "s")}");
        else SetStatus(Editor.HasSelection ? $"{verb}; the next change is selected" : $"{verb}. No more changes after this");
        Editor.Focus();
    }

    private void OnMarkupView(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse<MarkupView>(tag, out var view)) return;
        _markupView = view;
        foreach (var tab in _tabs) foreach (var pane in tab.Editors) pane.MarkupView = view;
        UpdateReviewMenu();
        SetStatus(view switch
        {
            MarkupView.Final => "Showing the document as if every change were accepted",
            MarkupView.Original => "Showing the document as it was before the changes",
            _ => "Showing every change, in its author's colour",
        });
        Editor.Focus();
    }
}

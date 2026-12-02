using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What the version history window was asked to do.</summary>
public enum VersionAction { View, Compare, Restore, Delete, SaveNow }

/// <summary>The choice: what to do, to which versions (by number), and the comment to save with.</summary>
public sealed record VersionChoice(VersionAction Action, IReadOnlyList<int> Numbers, string Comment = "");

/// <summary>
/// File ▸ Version History (Phase 38): the document's saved versions, newest
/// first, each with when, who and its comment; one to view, compare with the
/// document now, or restore; several to delete; and a comment to save with
/// now. On a text screen, the same in a list and buttons.
/// </summary>
public partial class VersionsWindow : DialogWindowBase
{
    private IReadOnlyList<DocumentVersion> _versions = Array.Empty<DocumentVersion>();

    public VersionsWindow() => InitializeComponent();

    protected override void CancelDialog() => Close(null);

    public static Task<VersionChoice?> ShowAsync(Window owner, IReadOnlyList<DocumentVersion> history, string documentName, bool saved)
    {
        var newestFirst = history.Reverse().ToList();
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, newestFirst, documentName, saved);
        var dialog = new VersionsWindow();
        dialog.Load(newestFirst, documentName, saved);
        return dialog.ShowDialog<VersionChoice?>(owner);
    }

    /// <summary>A version as its line in the list: "3   5 Nov 2026 10:30   A. Gardener   first draft".</summary>
    internal static string LineOf(DocumentVersion v) =>
        $"{v.Number,3}   {v.Saved:d MMM yyyy HH:mm}   {(v.Author.Length > 0 ? v.Author : "(no name)")}{(v.Comment.Length > 0 ? "   " + v.Comment : "")}";

    internal static string Summary(int count, string documentName, bool saved) => count == 0
        ? $"{documentName} has no saved versions yet. Each time it is saved as a #Writer document (.swdoc), a version is kept in it."
        : $"{count} version{(count == 1 ? "" : "s")} of {documentName}, kept in the file. Each save as a #Writer document adds one." +
          (saved ? "" : " Save the document as .swdoc to keep its history.");

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    private static async Task<VersionChoice?> ShowTextAsync(ITextScreenHost host, IReadOnlyList<DocumentVersion> versions, string documentName, bool saved)
    {
        var box = new TextDialog("Version History", 76, 22);
        box.Add(TextLabel.Literal(Summary(versions.Count, documentName, saved).Length > 70 ? $"{versions.Count} versions of {documentName}" : Summary(versions.Count, documentName, saved), 2, 1));
        var list = box.Add(new TextList(versions.Select(LineOf).ToList()) { Column = 2, Row = 3, Width = 72, Height = 11 });
        box.Add(new TextLabel("_Comment:") { Column = 2, Row = 15 });
        var comment = box.Add(new TextField("") { Column = 12, Row = 15, Width = 62 });
        var any = versions.Count > 0;
        box.Add(new TextButton("_View", "view") { Column = 2, Row = 17, Enabled = any });
        box.Add(new TextButton("Co_mpare", "compare") { Column = 12, Row = 17, Enabled = any });
        box.Add(new TextButton("_Restore", "restore") { Column = 25, Row = 17, Enabled = any });
        box.Add(new TextButton("_Delete", "delete") { Column = 38, Row = 17, Enabled = any });
        box.Add(new TextButton("_Save Now", "save") { Column = 50, Row = 17 });
        box.Buttons(("Close", "cancel", false, true));
        list.Chosen += _ => box.Press(box.Controls.OfType<TextButton>().First(b => b.Id == "view"));

        var result = await host.ShowTextDialogAsync(box);
        var number = versions.Count > 0 ? versions[Math.Clamp(list.Selected, 0, versions.Count - 1)].Number : 0;
        return result switch
        {
            "view" => new VersionChoice(VersionAction.View, new[] { number }),
            "compare" => new VersionChoice(VersionAction.Compare, new[] { number }),
            "restore" => new VersionChoice(VersionAction.Restore, new[] { number }),
            "delete" => new VersionChoice(VersionAction.Delete, new[] { number }),
            "save" => new VersionChoice(VersionAction.SaveNow, Array.Empty<int>(), comment.Text),
            _ => null,
        };
    }

    // ========================================
    // THE WINDOW
    // ========================================

    private void Load(IReadOnlyList<DocumentVersion> versions, string documentName, bool saved)
    {
        _versions = versions;
        TitleText.Text = Title = "Version History: " + documentName;
        SummaryText.Text = Summary(versions.Count, documentName, saved);
        VersionList.ItemsSource = versions.Select(LineOf).ToList();
        VersionList.FontFamily = new Avalonia.Media.FontFamily("Consolas");
        if (versions.Count > 0) VersionList.SelectedIndex = 0;
        VersionList.SelectionChanged += (_, _) => Enable();
        VersionList.DoubleTapped += (_, _) => OnView(this, new RoutedEventArgs());
        Enable();
        Opened += (_, _) => VersionList.Focus();
    }

    private IReadOnlyList<int> Selected => VersionList.Selection.SelectedIndexes.Where(i => i >= 0 && i < _versions.Count).Select(i => _versions[i].Number).ToList();

    private void Enable()
    {
        var count = Selected.Count;
        ViewButton.IsEnabled = CompareButton.IsEnabled = RestoreButton.IsEnabled = count == 1;
        DeleteButton.IsEnabled = count > 0;
        DeleteButton.Content = count > 1 ? $"Delete {count}" : "Delete";
    }

    private void Choose(VersionAction action, bool one)
    {
        var numbers = Selected;
        if (numbers.Count == 0 || (one && numbers.Count != 1)) return;
        Close(new VersionChoice(action, numbers));
    }

    private void OnView(object? sender, RoutedEventArgs e) => Choose(VersionAction.View, one: true);
    private void OnCompare(object? sender, RoutedEventArgs e) => Choose(VersionAction.Compare, one: true);
    private void OnRestore(object? sender, RoutedEventArgs e) => Choose(VersionAction.Restore, one: true);
    private void OnDelete(object? sender, RoutedEventArgs e) => Choose(VersionAction.Delete, one: false);
    private void OnSaveNow(object? sender, RoutedEventArgs e) => Close(new VersionChoice(VersionAction.SaveNow, Array.Empty<int>(), CommentBox.Text ?? ""));
}

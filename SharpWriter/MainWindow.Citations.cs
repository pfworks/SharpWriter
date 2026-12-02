using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Insert ▸ Citations and Bibliography (Phase 58): Word's References tab's
// Insert Citation, Manage Sources, Style and Bibliography.
public partial class MainWindow
{
    /// <summary>Insert Citation: a source of the document's (or a new one) cited at the caret, with its pages.</summary>
    private async void OnInsertCitation(object? sender, RoutedEventArgs e)
    {
        var editor = Editor;
        var result = await SourcesWindow.ShowAsync(this, editor.Sources, editor.CitationStyle, Citations.CitedInOrder(editor.Document).ToList(), cite: true);
        if (result == null) return;
        Keep(editor, result);
        if (result.Insert is { } citation)
        {
            editor.InsertCitation(citation);
            SetStatus($"Cited {citation.Tag}: {Citations.Shown(editor.Document, citation)}");
        }
        editor.Focus();
    }

    /// <summary>Manage Sources: the document's sources added to, changed or deleted, and its style.</summary>
    private async void OnManageSources(object? sender, RoutedEventArgs e)
    {
        var editor = Editor;
        var result = await SourcesWindow.ShowAsync(this, editor.Sources, editor.CitationStyle, Citations.CitedInOrder(editor.Document).ToList(), cite: false);
        if (result == null) return;
        Keep(editor, result);
        var count = result.Sources.Count;
        SetStatus($"{count} source{(count == 1 ? "" : "s")}, in {Citations.NameOf(result.Style)}");
        editor.Focus();
    }

    private static void Keep(DocumentEditor editor, SourcesResult result)
    {
        if (!result.Sources.SequenceEqual(editor.Sources)) editor.SetSources(result.Sources);
        editor.SetCitationStyle(result.Style);
    }

    /// <summary>Style: the style every citation and the bibliography are in.</summary>
    private void OnCitationStyle(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string name } || !Enum.TryParse<CitationStyle>(name, out var style)) return;
        Editor.SetCitationStyle(style);
        SetStatus($"Citations and bibliography in {Citations.NameOf(style)}");
        Editor.Focus();
    }

    /// <summary>The style menu ticks the document's style.</summary>
    private void OnCitationStyleMenuOpened(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem menu) return;
        foreach (var item in menu.Items.OfType<MenuItem>())
            item.IsChecked = item.Tag is string name && name == Editor.CitationStyle.ToString();
    }

    /// <summary>Bibliography: a heading and the bibliography, every source of the document in its style.</summary>
    private void OnInsertBibliography(object? sender, RoutedEventArgs e)
    {
        if (Editor.Document.Paragraphs[Editor.CaretParagraph].Format.InTable)
        {
            SetStatus("A bibliography goes in the body of the document, not in a table");
            return;
        }
        Editor.InsertBibliography();
        var count = Editor.Sources.Count;
        SetStatus(count == 0 ? "Bibliography inserted: Insert Citation or Manage Sources adds sources to it"
                             : $"Bibliography inserted, listing {count} source{(count == 1 ? "" : "s")} in {Citations.NameOf(Editor.CitationStyle)}");
        Editor.Focus();
    }

    /// <summary>Edit Citation: the pages a citation at the caret cites.</summary>
    private async void OnEditCitation(object? sender, RoutedEventArgs e)
    {
        var editor = Editor;
        if (editor.CurrentCitation is not { } current)
        {
            SetStatus("Put the caret just after a citation to edit it");
            return;
        }
        var pages = await NameWindow.ShowAsync(this, "Edit Citation", "_Pages:", current.Citation.Pages,
                                               $"Citing {current.Citation.Tag}; leave it empty to cite no pages.");
        if (pages == null) return;
        editor.ReplaceCitation(current.Offset, current.Citation with { Pages = pages.Trim() });
        SetStatus($"Citation now {Citations.Shown(editor.Document, current.Citation with { Pages = pages.Trim() })}");
        editor.Focus();
    }
}

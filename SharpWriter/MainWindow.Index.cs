using System.Linq;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Insert ▸ Mark Index Entry and Insert ▸ Index (Phase 45).
public partial class MainWindow
{
    /// <summary>Insert ▸ Mark Index Entry (Alt+Shift+X): a mark after the selection, or one in every paragraph using the words.</summary>
    private async void OnMarkIndexEntry(object? sender, RoutedEventArgs e)
    {
        var (start, length) = Editor.Selection;
        var words = length > 0 ? Editor.Document.GetText(start, length) : "";
        var choice = await MarkIndexWindow.ShowAsync(this, words);
        if (choice == null) return;

        var entry = string.Join(" ▸ ", choice.Mark.Levels);
        int marked;
        if (choice.All)
        {
            marked = Editor.MarkAllIndexEntries(words, choice.Mark);
            if (marked == 0)
            {
                SetStatus($"\"{words.Trim()}\" is already marked as \"{entry}\" wherever it stands");
                Editor.Focus();
                return;
            }
        }
        else
        {
            Editor.MarkIndexEntry(choice.Mark);
            marked = 1;
        }

        // As Word does, the marks are shown, so the new one can be seen.
        var shown = "";
        if (!Editor.ShowMarks)
        {
            OnToggleMarks(this, new RoutedEventArgs());
            shown = "; formatting marks are on to show it (Ctrl+Shift+8 hides them)";
        }
        SetStatus((marked == 1 ? $"Index entry \"{entry}\" marked" : $"Index entry \"{entry}\" marked in {marked} paragraphs") + shown);
        Editor.Focus();
    }

    /// <summary>Insert ▸ Index: an index at the caret, live, or, with the caret on one, that one changed.</summary>
    private async void OnInsertIndex(object? sender, RoutedEventArgs e)
    {
        var current = Editor.CurrentIndex;
        if (current == null && Editor.Document.Paragraphs[Editor.CaretParagraph].Format.InTable)
        {
            SetStatus("An index goes in the body of the document, not in a table");
            return;
        }
        var entries = Indexing.Build(Editor.Document.Paragraphs).Count;
        var index = await IndexWindow.ShowAsync(this, current ?? new IndexContent(), entries, current != null);
        if (index == null) return;
        Editor.InsertIndex(index);
        SetStatus(current != null ? "Index changed"
            : entries == 0 ? "Index inserted: Insert ▸ Mark Index Entry (Alt+Shift+X) marks entries for it"
            : $"Index inserted, listing {entries} entr{(entries == 1 ? "y" : "ies")}: Ctrl+click an entry to go to where it is marked");
        Editor.Focus();
    }
}

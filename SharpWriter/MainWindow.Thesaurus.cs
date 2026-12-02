using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Tools ▸ Thesaurus (Shift+F7; Phase 59).
public partial class MainWindow
{
    /// <summary>Tools ▸ Thesaurus: the word at the caret (or the selection) looked up, and a synonym put in for it.</summary>
    private async void OnThesaurus(object? sender, RoutedEventArgs e)
    {
        var editor = Editor;
        var (start, length) = editor.ThesaurusRange();
        var word = length > 0 ? editor.Document.GetText(start, length) : "";
        if (length > 60) { SetStatus("Select a word or a short phrase to look it up"); return; }
        var loading = Thesaurus.Shared;
        if (!loading.IsCompleted) SetStatus("Opening the thesaurus...");
        var thesaurus = await loading;
        if (thesaurus == null) { SetStatus("The thesaurus is missing from this copy of #Writer"); return; }
        var chosen = await ThesaurusWindow.ShowAsync(this, thesaurus, word);
        if (chosen == null) { SetStatus(""); editor.Focus(); return; }
        if (length > 0)
        {
            editor.ReplaceWithSynonym(start, length, chosen);
            SetStatus($"\"{word}\" replaced with \"{Thesaurus.MatchCase(word, chosen)}\"");
        }
        else
        {
            // Nothing was looked up from the text: the word goes in at the caret.
            editor.ReplaceSelection(DocumentFragment.FromText(chosen, editor.Document.CharacterFormatAt(editor.CaretIndex), editor.Document.ParagraphFormatAt(editor.CaretIndex)));
            SetStatus($"\"{chosen}\" put in");
        }
        editor.Focus();
    }
}

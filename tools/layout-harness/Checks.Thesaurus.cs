using Avalonia.Controls;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 59: the word the thesaurus looks up (the selection, the word at
    /// the caret or just before it), a synonym put in its place in its
    /// lettering and capitals, one undo, and the right-click Synonyms menu.
    /// </summary>
    static void ThesaurusChecks()
    {
        Console.WriteLine("The thesaurus");
        var thesaurus = Thesaurus.Shared.Result;
        Check("the thesaurus loads", thesaurus != null && thesaurus.Count > 140_000, thesaurus?.Count.ToString() ?? "none");
        var body = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 12 };
        var doc = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("The ", body), new Run("Happy", body with { Bold = true }), new Run(" dog ran home.", body) }),
        });
        var (editor, _) = Laid(doc, EditorViewMode.Page, 900, 600);

        editor.SetSelection(6, 6);   // in "Happy"
        Check("the word at the caret", editor.ThesaurusWord() == "Happy", editor.ThesaurusWord());
        editor.SetSelection(9, 9);   // just after "Happy"
        Check("or the word just before it", editor.ThesaurusWord() == "Happy", editor.ThesaurusWord());
        editor.SetSelection(14, 21);   // "ran ho": the selection, its trailing space left off
        editor.SetSelection(14, 18);
        Check("or the selection, without its trailing space", editor.ThesaurusWord() == "ran", editor.ThesaurusWord());
        editor.SetSelection(22, 22);   // after "home."
        Check("the full stop is not looked up", editor.ThesaurusWord() == "home", editor.ThesaurusWord());

        var (start, length) = (4, 5);
        editor.ReplaceWithSynonym(start, length, "cheerful");
        var run = editor.Document.Paragraphs[0].Runs.First(r => r.Text.Contains("Cheerful"));
        Check("a synonym put in: its capital as the word's, its lettering kept", editor.Document.GetText().StartsWith("The Cheerful dog") && run.Format.Bold, editor.Document.GetText());
        Check("and left selected", editor.Selection == (4, 8), editor.Selection.ToString());
        editor.PerformUndo();
        Check("one undo puts the word back", editor.Document.GetText().StartsWith("The Happy dog"), editor.Document.GetText());

        // The right-click menu on "ran": Synonyms, in the past, and Thesaurus...
        var items = editor.ContextItemsForTesting(15);
        var synonyms = items.OfType<MenuItem>().FirstOrDefault(m => m.Header as string == "S_ynonyms");
        var offered = (synonyms?.ItemsSource as IEnumerable<object>)?.OfType<MenuItem>().Select(m => m.Header as string ?? "").ToList() ?? new List<string>();
        Check("right-click: Synonyms, the first eight in the word's form, then Thesaurus...",
              offered.Count == DocumentEditor.MenuSynonyms + 1 && offered[^1] == "_Thesaurus..." && offered.Contains("sped") && !offered.Contains("speed") && !offered[0].Contains(' '), string.Join(", ", offered));
        var first = (synonyms!.ItemsSource as IEnumerable<object>)!.OfType<MenuItem>().First();
        first.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Check("choosing one puts it in for the word", !editor.Document.GetText().Contains(" ran ") && editor.Document.GetText().Contains(" " + first.Header + " "), editor.Document.GetText());
        Check("not over a word: no Synonyms", editor.ContextItemsForTesting(3).Count == 0);
    }
}

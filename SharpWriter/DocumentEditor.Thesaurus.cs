using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using SharpWriter.Model;

namespace SharpWriter;

// The thesaurus (Phase 59), as Word's: the word looked up is the selection,
// or the word at the caret, or the one just before it; a synonym put in for
// it takes its lettering and its capitals, and is left selected, one undo.
// Right-clicking a word offers its first synonyms, as Word's Synonyms menu.
public partial class DocumentEditor
{
    /// <summary>Raised by the right-click menu's Thesaurus..., for the window to open it.</summary>
    public event EventHandler? ThesaurusRequested;

    /// <summary>
    /// What the thesaurus looks up: the selection (its spaces and the mark at
    /// its end left off, as Word does), else the word at the caret or just
    /// before it. Empty when there is none.
    /// </summary>
    public (int Start, int Length) ThesaurusRange()
    {
        var text = _document.GetText();
        if (text.Length == 0) return (0, 0);
        if (HasSelection)
        {
            var (start, length) = Selection;
            while (length > 0 && (char.IsWhiteSpace(text[start + length - 1]) || char.IsPunctuation(text[start + length - 1]))) length--;
            while (length > 0 && char.IsWhiteSpace(text[start])) { start++; length--; }
            return (start, length);
        }
        foreach (var at in new[] { _caretIndex, _caretIndex - 1 })
        {
            if (at < 0 || at >= text.Length || !IsWordChar(text[at])) continue;
            var (s, e) = WordAt(at);
            // A trailing apostrophe is not part of the word.
            while (e > s && text[e - 1] is '\'' or '’') e--;
            return (s, e - s);
        }
        return (0, 0);
    }

    /// <summary>The words <see cref="ThesaurusRange"/> covers.</summary>
    public string ThesaurusWord()
    {
        var (start, length) = ThesaurusRange();
        return length > 0 ? _document.GetText(start, length) : "";
    }

    /// <summary>Puts a synonym in for the words at a range, in their lettering and capitals; left selected. One undo step.</summary>
    public void ReplaceWithSynonym(int start, int length, string synonym)
    {
        if (start < 0 || length <= 0 || start + length > _document.Length || synonym.Length == 0) return;
        var original = _document.GetText(start, length);
        var shown = Thesaurus.MatchCase(original, synonym);
        var format = _document.CharacterFormatAt(start + 1);
        SetSelectionSilently(start, start + length);
        ReplaceSelection(DocumentFragment.FromText(shown, format, _document.ParagraphFormatAt(start)));
        SetSelection(start, start + shown.Length);
    }

    /// <summary>The right-click menu's Synonyms: the word's first few, and Thesaurus...; nothing when there is no word.</summary>
    private void AddSynonymItems(List<Control> items, int offset)
    {
        var text = _document.GetText();
        int start, length;
        if (HasSelection && Selection.Start <= offset && offset <= Selection.Start + Selection.Length) (start, length) = ThesaurusRange();
        else
        {
            if (offset < 0 || offset >= text.Length || !IsWordChar(text[offset])) return;
            var (s, e) = WordAt(offset);
            (start, length) = (s, e - s);
        }
        if (length == 0 || length > 60) return;
        var word = text.Substring(start, length);

        var menu = new MenuItem { Header = "S_ynonyms" };
        var subitems = new List<Control>();
        var thesaurus = Thesaurus.Shared;
        if (!thesaurus.IsCompletedSuccessfully) subitems.Add(new MenuItem { Header = "(the thesaurus is loading)", IsEnabled = false });
        else if (thesaurus.Result?.Lookup(word) is { } entry)
        {
            foreach (var synonym in entry.Meanings.SelectMany(m => m.Synonyms).Distinct(StringComparer.OrdinalIgnoreCase).Take(MenuSynonyms))
            {
                var item = new MenuItem { Header = Thesaurus.MatchCase(word, synonym), FontWeight = FontWeight.SemiBold };
                var captured = synonym;
                item.Click += (_, _) => ReplaceWithSynonym(start, length, captured);
                subitems.Add(item);
            }
        }
        else subitems.Add(new MenuItem { Header = "(no suggestions)", IsEnabled = false });
        subitems.Add(new Separator());
        var open = new MenuItem { Header = "_Thesaurus..." };
        open.Click += (_, _) =>
        {
            SetSelection(start, start + length);
            ThesaurusRequested?.Invoke(this, EventArgs.Empty);
        };
        subitems.Add(open);
        menu.ItemsSource = subitems;
        items.Add(menu);
        items.Add(new Separator());
    }

    /// <summary>How many synonyms the right-click menu offers, as Word's.</summary>
    public const int MenuSynonyms = 8;

    /// <summary>For checks: the right-click menu's items at an offset, without opening it.</summary>
    internal IReadOnlyList<Control> ContextItemsForTesting(int offset)
    {
        var items = new List<Control>();
        AddSynonymItems(items, offset);
        return items;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Tools ▸ Thesaurus (Shift+F7; Phase 59), as Word's Thesaurus dialog: the
/// word looked up, its meanings (and its antonyms), the synonyms of the one
/// chosen, and the word to replace it with. Look Up follows a synonym,
/// Previous goes back; a word it lacks gets the words near it alphabetically.
/// </summary>
public partial class ThesaurusWindow : DialogWindowBase
{
    private Thesaurus _thesaurus = null!;
    private readonly Stack<string> _history = new();
    private ThesaurusEntry? _entry;
    private string _current = "";

    /// <summary>What the antonyms are listed under, as the last meaning, as in Word's dialog.</summary>
    public const string AntonymsItem = "Antonyms";

    public ThesaurusWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The word to put in, or null when cancelled.</summary>
    public static Task<string?> ShowAsync(Window owner, Thesaurus thesaurus, string word)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, thesaurus, word);
        var dialog = new ThesaurusWindow { _thesaurus = thesaurus };
        dialog.Show(word);
        dialog.Opened += (_, _) => (dialog.MeaningList.ItemCount > 0 ? (Control)dialog.MeaningList : dialog.LookedUpBox).Focus();
        return dialog.ShowDialog<string?>(owner);
    }

    /// <summary>Looks a word up and shows what there is.</summary>
    private void Show(string word)
    {
        _current = word.Trim();
        _entry = _thesaurus.Lookup(_current);
        LookedUpBox.Text = _current;
        PreviousButton.IsEnabled = _history.Count > 0;
        if (_entry == null)
        {
            MeaningsLabel.Text = _current.Length == 0 ? "Meanings:" : "Not found.";
            MeaningList.ItemsSource = Array.Empty<string>();
            SynonymsLabel.Text = "Alphabetical list:";
            SynonymList.ItemsSource = _current.Length == 0 ? Array.Empty<string>() : _thesaurus.Nearby(_current);
            GlossText.Text = _current.Length == 0 ? "Type a word to look up." : $"The thesaurus has no meanings of \"{_current}\": a word near it, looked up, may have.";
            ReplaceBox.Text = _current;
            return;
        }
        MeaningsLabel.Text = "Meanings:";
        SynonymsLabel.Text = "Synonyms:";
        var items = _entry.Meanings.Select(m => m.Heading).ToList();
        if (_entry.Antonyms.Count > 0) items.Add(AntonymsItem);
        MeaningList.ItemsSource = items;
        MeaningList.SelectedIndex = 0;
    }

    private void OnMeaningChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_entry == null || MeaningList.SelectedIndex < 0) return;
        var i = MeaningList.SelectedIndex;
        var antonyms = i >= _entry.Meanings.Count;
        SynonymsLabel.Text = antonyms ? "Antonyms:" : "Synonyms:";
        var words = antonyms ? _entry.Antonyms : _entry.Meanings[i].Synonyms;
        SynonymList.ItemsSource = words;
        GlossText.Text = antonyms ? "Words of the opposite meaning." : _entry.Meanings[i].Gloss;
        SynonymList.SelectedIndex = words.Count > 0 ? 0 : -1;
    }

    private void OnSynonymChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SynonymList.SelectedItem is string word) ReplaceBox.Text = word;
    }

    private void OnSynonymDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (SynonymList.SelectedItem is string word) LookUp(word);
    }

    private void LookUp(string word)
    {
        if (word.Trim().Length == 0 || word.Trim().Equals(_current, StringComparison.OrdinalIgnoreCase)) return;
        _history.Push(_current);
        Show(word);
    }

    /// <summary>Look Up: the word in Replace with, as Word's (or, changed, the one in Looked up).</summary>
    private void OnLookUp(object? sender, RoutedEventArgs e)
    {
        var typed = (LookedUpBox.Text ?? "").Trim();
        LookUp(!typed.Equals(_current, StringComparison.OrdinalIgnoreCase) && typed.Length > 0 ? typed : ReplaceBox.Text ?? "");
    }

    private void OnLookedUpKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        LookUp(LookedUpBox.Text ?? "");
        e.Handled = true;
    }

    private void OnPrevious(object? sender, RoutedEventArgs e)
    {
        if (_history.Count > 0) Show(_history.Pop());
    }

    private void OnReplace(object? sender, RoutedEventArgs e)
    {
        var word = (ReplaceBox.Text ?? "").Trim();
        if (word.Length > 0) Close(word);
    }

    // ---- on a text screen -----------------------------------------------------

    /// <summary>
    /// The same on a text screen: each synonym a line under its meaning,
    /// Replace putting in the line chosen (or the word typed), Look Up following it.
    /// </summary>
    private static async Task<string?> ShowTextAsync(ITextScreenHost host, Thesaurus thesaurus, string word)
    {
        var history = new Stack<string>();
        var current = word.Trim();
        while (true)
        {
            var entry = thesaurus.Lookup(current);
            var lines = new List<string>();
            var words = new List<string?>();
            if (entry == null)
            {
                lines.Add($"Not found. Alphabetical list:");
                words.Add(null);
                foreach (var near in thesaurus.Nearby(current)) { lines.Add("  " + near); words.Add(near); }
            }
            else
            {
                foreach (var m in entry.Meanings)
                {
                    lines.Add(m.Heading + (m.Gloss.Length > 0 ? ": " + m.Gloss : ""));
                    words.Add(null);
                    foreach (var s in m.Synonyms) { lines.Add("  " + s); words.Add(s); }
                }
                if (entry.Antonyms.Count > 0)
                {
                    lines.Add(AntonymsItem);
                    words.Add(null);
                    foreach (var a in entry.Antonyms) { lines.Add("  " + a); words.Add(a); }
                }
            }
            var first = Math.Max(0, words.FindIndex(w => w != null));
            var box = new TextDialog("Thesaurus", 74, 22);
            box.Add(new TextLabel("Looked _up:") { Column = 2, Row = 1 });
            var looked = box.Add(new TextField(current) { Column = 14, Row = 1, Width = 56 });
            var list = box.Add(new TextList(lines, first) { Column = 2, Row = 3, Width = 70, Height = 13 });
            box.Add(new TextLabel("Replace _with:") { Column = 2, Row = 17 });
            var replace = box.Add(new TextField("") { Column = 16, Row = 17, Width = 54 });
            box.Focus(list);
            box.Buttons(("_Replace", "replace", true, false), ("_Look Up", "lookup", false, false), ("_Previous", "previous", false, false), ("Cancel", "cancel", false, true));
            var pressed = await host.ShowTextDialogAsync(box);
            var chosen = list.Selected >= 0 && list.Selected < words.Count ? words[list.Selected] : null;
            var typed = replace.Text.Trim();
            switch (pressed)
            {
                case "replace":
                    var put = typed.Length > 0 ? typed : chosen;
                    if (put != null) return put;
                    break;
                case "lookup":
                    var next = !looked.Text.Trim().Equals(current, StringComparison.OrdinalIgnoreCase) && looked.Text.Trim().Length > 0 ? looked.Text.Trim() : typed.Length > 0 ? typed : chosen;
                    if (next != null) { history.Push(current); current = next; }
                    break;
                case "previous":
                    if (history.Count > 0) current = history.Pop();
                    break;
                default:
                    return null;
            }
        }
    }
}

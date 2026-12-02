using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What Mark Index Entry chose: the mark, and whether to mark every paragraph's first use of the words (Mark All).</summary>
public sealed record MarkIndexChoice(IndexMarkContent Mark, bool All);

/// <summary>
/// Insert ▸ Mark Index Entry (Alt+Shift+X), as Word's: the main entry (the
/// selected words to begin with), a subentry, and whether the entry lists
/// this page or a cross-reference ("See Fruit"). Mark marks here; Mark All
/// marks the first use of the selected words in every paragraph.
/// </summary>
public partial class MarkIndexWindow : DialogWindowBase
{
    private string _words = "";

    public MarkIndexWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The marks chosen, or null for Cancel. <paramref name="words"/> are the selected words, if any: the main entry to begin with, and what Mark All looks for.</summary>
    public static Task<MarkIndexChoice?> ShowAsync(Window owner, string words)
    {
        words = Clean(words);
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, words);

        var dialog = new MarkIndexWindow { _words = words };
        dialog.MainBox.Text = words;
        dialog.MarkAllButton.IsEnabled = words.Length > 0;
        dialog.Changed();
        dialog.Opened += (_, _) => { dialog.MainBox.Focus(); dialog.MainBox.SelectAll(); };
        return dialog.ShowDialog<MarkIndexChoice?>(owner);
    }

    /// <summary>A selection as an entry: one line, no objects, trimmed.</summary>
    private static string Clean(string words) =>
        string.Join(' ', words.Replace(Run.ObjectReplacement, ' ').Replace(TextDocument.LineBreak, ' ').Split(new[] { ' ', '\n', '\r', '\t' }, System.StringSplitOptions.RemoveEmptyEntries));

    private void Changed() => MarkButton.IsEnabled = (MainBox.Text ?? "").Trim().Length > 0;

    private void OnTyped(object? sender, TextChangedEventArgs e) => Changed();

    private void OnSeeFocused(object? sender, GotFocusEventArgs e) => SeeOption.IsChecked = true;

    internal MarkIndexChoice? Chosen(bool all)
    {
        var main = (MainBox.Text ?? "").Trim();
        if (main.Length == 0) return null;
        var see = SeeOption.IsChecked == true && (SeeBox.Text ?? "").Trim() is { Length: > 0 } s && s != "See" ? s : null;
        return new MarkIndexChoice(new IndexMarkContent(Indexing.EntryOf(main, SubBox.Text), see), all);
    }

    private void OnMark(object? sender, RoutedEventArgs e)
    {
        if (Chosen(false) is { } choice) Close(choice);
    }

    private void OnMarkAll(object? sender, RoutedEventArgs e)
    {
        if (_words.Length > 0 && Chosen(true) is { } choice) Close(choice);
    }

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<MarkIndexChoice?> ShowTextAsync(ITextScreenHost host, string words)
    {
        var box = new TextDialog("Mark Index Entry", 60, 13);
        box.Add(new TextLabel("_Main entry:") { Column = 2, Row = 1 });
        var main = box.Add(new TextField(words) { Column = 16, Row = 1, Width = 40 });
        box.Add(new TextLabel("_Subentry:") { Column = 2, Row = 3 });
        var sub = box.Add(new TextField("") { Column = 16, Row = 3, Width = 40 });
        box.Add(TextLabel.Literal("Options", 2, 5, bright: true));
        var option = box.Add(new TextRadioGroup(new[] { "Current _page", "Cross-_reference:" }, 0) { Column = 2, Row = 6 });
        var see = box.Add(new TextField("See ") { Column = 24, Row = 7, Width = 32 });
        var buttons = words.Length > 0
            ? new[] { ("Mark", "mark", true, false), ("Mark All", "all", false, false), ("Cancel", "cancel", false, true) }
            : new[] { ("Mark", "mark", true, false), ("Cancel", "cancel", false, true) };
        box.Buttons(buttons);
        var result = await host.ShowTextDialogAsync(box);
        if (result is not ("mark" or "all") || main.Text.Trim().Length == 0) return null;
        var crossRef = option.Selected == 1 && see.Text.Trim() is { Length: > 0 } s && s != "See" ? s : null;
        return new MarkIndexChoice(new IndexMarkContent(Indexing.EntryOf(main.Text, sub.Text), crossRef), result == "all");
    }
}

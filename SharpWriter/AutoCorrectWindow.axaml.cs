using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Tools ▸ AutoCorrect Options: AutoCorrect on or off as a whole, each kind of
/// correction on or off, and the replacement list, which can be added to,
/// changed and put back as it started. OK gives the new options.
/// </summary>
public partial class AutoCorrectWindow : DialogWindowBase
{
    private List<AutoCorrectEntry> _entries = new();

    public AutoCorrectWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The options chosen, or null when cancelled.</summary>
    public static Task<AutoCorrectOptions?> ShowAsync(Window owner, AutoCorrectOptions current)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, current);

        var dialog = new AutoCorrectWindow();
        dialog.Load(current);
        return dialog.ShowDialog<AutoCorrectOptions?>(owner);
    }

    public void Load(AutoCorrectOptions options)
    {
        EnabledBox.IsChecked = options.Enabled;
        QuotesBox.IsChecked = options.SmartQuotes;
        DashesBox.IsChecked = options.Dashes;
        ReplaceBox.IsChecked = options.ReplaceText;
        FractionsBox.IsChecked = options.Fractions;
        SentencesBox.IsChecked = options.CapitalizeSentences;
        CapitalsBox.IsChecked = options.TwoInitialCapitals;
        ListsBox.IsChecked = options.AutomaticLists;
        LinksBox.IsChecked = options.LinkAddresses;
        _entries = options.Entries.ToList();
        ShowEntries();
        OnEnabledChanged(null, new RoutedEventArgs());
    }

    /// <summary>The options as the dialog has them now.</summary>
    public AutoCorrectOptions Chosen => new()
    {
        Enabled = EnabledBox.IsChecked == true,
        SmartQuotes = QuotesBox.IsChecked == true,
        Dashes = DashesBox.IsChecked == true,
        ReplaceText = ReplaceBox.IsChecked == true,
        Fractions = FractionsBox.IsChecked == true,
        CapitalizeSentences = SentencesBox.IsChecked == true,
        TwoInitialCapitals = CapitalsBox.IsChecked == true,
        AutomaticLists = ListsBox.IsChecked == true,
        Entries = _entries.ToList(),
    };

    /// <summary>An entry as a line: padded, so on the text screen the replacements line up.</summary>
    private static string Line(AutoCorrectEntry e) => $"{e.From,-16}→   {e.To}";

    private void ShowEntries(int select = -1)
    {
        EntriesList.ItemsSource = _entries.Select(Line).ToList();
        EntriesList.SelectedIndex = select;
    }

    /// <summary>With AutoCorrect off, the kinds and the list are kept but greyed: turning it on again brings them back as they were.</summary>
    private void OnEnabledChanged(object? sender, RoutedEventArgs e)
    {
        var on = EnabledBox.IsChecked == true;
        KindsGrid.IsEnabled = on;
    }

    private void OnEntrySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (EntriesList.SelectedIndex < 0 || EntriesList.SelectedIndex >= _entries.Count) return;
        FromBox.Text = _entries[EntriesList.SelectedIndex].From;
        ToBox.Text = _entries[EntriesList.SelectedIndex].To;
    }

    /// <summary>Adds the pair in the boxes, or changes the replacement of one already there.</summary>
    private void OnAdd(object? sender, RoutedEventArgs e)
    {
        var (entries, index) = AddEntry(_entries, FromBox.Text ?? "", ToBox.Text ?? "");
        if (index < 0) return;
        _entries = entries;
        ShowEntries(index);
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        var index = EntriesList.SelectedIndex;
        if (index < 0 || index >= _entries.Count) return;
        _entries.RemoveAt(index);
        ShowEntries(System.Math.Min(index, _entries.Count - 1));
    }

    private void OnStartingList(object? sender, RoutedEventArgs e)
    {
        _entries = AutoCorrect.DefaultEntries.ToList();
        ShowEntries();
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    /// <summary>The list with a pair added (or its replacement changed), and where it is; -1 when the pair is not one to add.</summary>
    internal static (List<AutoCorrectEntry> Entries, int Index) AddEntry(List<AutoCorrectEntry> entries, string from, string to)
    {
        from = from.Trim();
        if (from.Length == 0 || from.Any(char.IsWhiteSpace) || from == to) return (entries, -1);
        var list = entries.ToList();
        var at = list.FindIndex(x => x.From == from);
        if (at >= 0) list[at] = new AutoCorrectEntry(from, to);
        else { list.Add(new AutoCorrectEntry(from, to)); at = list.Count - 1; }
        return (list, at);
    }

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    private static async Task<AutoCorrectOptions?> ShowTextAsync(ITextScreenHost host, AutoCorrectOptions current)
    {
        var box = new TextDialog("AutoCorrect Options", 72, 23);
        var enabled = box.Add(new TextCheck("Correct as you _type", current.Enabled) { Column = 2, Row = 1 });
        var quotes = box.Add(new TextCheck("_Quotes to “curly”", current.SmartQuotes) { Column = 4, Row = 3 });
        var dashes = box.Add(new TextCheck("_Dashes: -- to —", current.Dashes) { Column = 38, Row = 3 });
        var replace = box.Add(new TextCheck("Replace from the l_ist", current.ReplaceText) { Column = 4, Row = 4 });
        var fractions = box.Add(new TextCheck("_Fractions: 1/2 to ½", current.Fractions) { Column = 38, Row = 4 });
        var sentences = box.Add(new TextCheck("_Capitalise sentences", current.CapitalizeSentences) { Column = 4, Row = 5 });
        var capitals = box.Add(new TextCheck("Tw_o INitial CApitals", current.TwoInitialCapitals) { Column = 38, Row = 5 });
        var lists = box.Add(new TextCheck("_Automatic lists (1. or *)", current.AutomaticLists) { Column = 4, Row = 6 });
        var links = box.Add(new TextCheck("Addresses to lin_ks", current.LinkAddresses) { Column = 38, Row = 6 });

        box.Add(new TextLabel("_Replace:") { Column = 2, Row = 8 });
        var from = box.Add(new TextField("") { Column = 12, Row = 8, Width = 16 });
        box.Add(new TextLabel("_With:") { Column = 31, Row = 8 });
        var to = box.Add(new TextField("") { Column = 38, Row = 8, Width = 16 });

        var entries = current.Entries.ToList();
        var list = box.Add(new TextList(entries.Select(Line).ToList()) { Column = 2, Row = 10, Width = 66, Height = 8 });
        list.SelectionChanged += i =>
        {
            if (i < 0 || i >= entries.Count) return;
            from.Text = entries[i].From;
            to.Text = entries[i].To;
        };

        box.Focus(enabled);
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true), ("_Save Entry", "save", false, false), ("D_elete", "delete", false, false));
        box.OnButton = id =>
        {
            switch (id)
            {
                case "save":
                    var (added, at) = AddEntry(entries, from.Text, to.Text);
                    if (at >= 0) { entries = added; list.Items = entries.Select(Line).ToList(); list.Select(at); }
                    return false;
                case "delete":
                    if (list.Selected < entries.Count && entries.Count > 0)
                    {
                        var index = list.Selected;
                        entries.RemoveAt(index);
                        list.Items = entries.Select(Line).ToList();
                        if (entries.Count > 0) list.Select(System.Math.Min(index, entries.Count - 1));
                    }
                    return false;
                default:
                    return true;
            }
        };

        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        return new AutoCorrectOptions
        {
            Enabled = enabled.IsChecked, SmartQuotes = quotes.IsChecked, Dashes = dashes.IsChecked, ReplaceText = replace.IsChecked,
            Fractions = fractions.IsChecked, CapitalizeSentences = sentences.IsChecked, TwoInitialCapitals = capitals.IsChecked,
            AutomaticLists = lists.IsChecked, LinkAddresses = links.IsChecked, Entries = entries,
        };
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// The SRD library (14.3): search the system's reference content — monsters,
/// spells, magic items, conditions — see an entry as it will go in, and insert
/// it. A monster goes in as a stat block to edit; the rest as paragraphs. On a
/// text screen: a search line, the kinds, the matches, and the entry's text.
/// </summary>
public partial class SrdLibraryWindow : DialogWindowBase
{
    private SrdLibrary _library = new();
    private StyleSheet _styles = StyleSheet.CreateDefault();
    private IReadOnlyList<SrdEntry> _shown = Array.Empty<SrdEntry>();

    public SrdLibraryWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeys, RoutingStrategies.Tunnel);
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The entry chosen to insert, or null. <paramref name="styles"/> are the document's, for the preview.</summary>
    public static Task<SrdEntry?> ShowAsync(Window owner, SrdLibrary library, DocumentEditor look, StyleSheet styles)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, library);

        var dialog = new SrdLibraryWindow();
        dialog.Load(library, look, styles);
        return dialog.ShowDialog<SrdEntry?>(owner);
    }

    private static readonly (string Label, SrdKind? Kind)[] Kinds =
    {
        ("All", null), ("Monsters", SrdKind.Monster), ("Spells", SrdKind.Spell), ("Items", SrdKind.MagicItem), ("Conditions", SrdKind.Condition),
    };

    private static ISet<SrdKind>? KindSet(SrdKind? kind) => kind is { } k ? new HashSet<SrdKind> { k } : null;

    /// <summary>An entry as the list shows it: its name, then what it is.</summary>
    internal static string ListLine(SrdEntry entry) => entry.Summary.Length > 0 ? $"{entry.Name} — {entry.Summary}" : entry.Name;

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    private static async Task<SrdEntry?> ShowTextAsync(ITextScreenHost host, SrdLibrary library)
    {
        var box = new TextDialog($"{library.Source} Library", 78, 24);
        box.Add(new TextLabel("_Search:") { Column = 2, Row = 1 });
        var search = box.Add(new TextField("") { Column = 11, Row = 1, Width = 62 });
        var kinds = box.Add(new TextRadioGroup(new[] { "_All", "_Monsters", "S_pells", "_Items", "_Conditions" }) { Column = 2, Row = 2, Across = true });
        var list = box.Add(new TextList(Array.Empty<string>()) { Column = 2, Row = 4, Width = 34, Height = 16 });
        var pane = box.Add(new TextPane(Array.Empty<string>()) { Column = 38, Row = 4, Width = 37, Height = 16 });
        var count = box.Add(TextLabel.Literal("", 2, 20));
        IReadOnlyList<SrdEntry> shown = Array.Empty<SrdEntry>();
        var buttons = box.Buttons(("Insert", "insert", true, false), ("Close", "cancel", false, true));

        void Show(int index) => pane.Lines = index >= 0 && index < shown.Count ? PreviewLines(shown[index], pane.Width) : Array.Empty<string>();
        void Refresh()
        {
            shown = library.Search(search.Text, KindSet(Kinds[kinds.Selected].Kind));
            list.Items = shown.Select(e => e.Name).ToList();
            count.Text = shown.Count == 1 ? "1 match" : $"{shown.Count} matches";
            buttons[0].Enabled = shown.Count > 0;
            Show(0);
        }
        search.TextChanged += _ => Refresh();
        kinds.SelectionChanged += _ => Refresh();
        list.SelectionChanged += Show;
        list.Chosen += _ => box.Close("insert");
        Refresh();

        return await host.ShowTextDialogAsync(box) == "insert" && list.Selected < shown.Count ? shown[list.Selected] : null;
    }

    /// <summary>An entry as lines of plain text a pane wide: a monster's stat block, or a name, its summary, and its paragraphs.</summary>
    internal static IReadOnlyList<string> PreviewLines(SrdEntry entry, int width)
    {
        var text = entry.Monster != null
            ? entry.Monster.PlainText().Split('\n')
            : new[] { entry.Name, entry.Summary }.Concat(entry.Paragraphs.Select(p => p.Text));
        var lines = new List<string>();
        var first = true;
        foreach (var paragraph in text)
        {
            if (paragraph.Length == 0) continue;
            var current = new StringBuilder();
            foreach (var word in paragraph.Replace(StatBlockContent.Minus, '-').Split(' '))
            {
                if (current.Length > 0 && current.Length + 1 + word.Length > width) { lines.Add(current.ToString()); current.Clear(); }
                if (current.Length > 0) current.Append(' ');
                current.Append(word.Length > width ? word[..width] : word);
            }
            lines.Add((first ? "#" : "") + current);
            first = false;
        }
        return lines;
    }

    // ========================================
    // THE WINDOW
    // ========================================

    private void Load(SrdLibrary library, DocumentEditor look, StyleSheet styles)
    {
        _library = library;
        _styles = styles;
        TitleText.Text = $"{library.Source} Library";
        Title = TitleText.Text;
        CreditText.Text = library.Credit;

        Preview.Background = look.PageBackground ?? look.Background;
        Preview.Foreground = look.Foreground;
        Preview.DisplayColours = look.DisplayColours;
        Preview.ScreenColours = look.ScreenColours;
        PreviewScroller.Background = Preview.Background;
        Preview.ViewMode = EditorViewMode.Draft;
        Preview.ShowMarginGuides = false;

        SearchBox.TextChanged += (_, _) => Refresh();
        foreach (var radio in new[] { KindAll, KindMonsters, KindSpells, KindItems, KindConditions })
            radio.IsCheckedChanged += (_, _) => { if (radio.IsChecked == true) Refresh(); };
        Results.SelectionChanged += (_, _) => ShowSelected();
        Results.DoubleTapped += (_, _) => OnInsert(this, new RoutedEventArgs());
        Refresh();

        Opened += (_, _) => SearchBox.Focus();
    }

    private SrdKind? Kind =>
        KindMonsters.IsChecked == true ? SrdKind.Monster : KindSpells.IsChecked == true ? SrdKind.Spell :
        KindItems.IsChecked == true ? SrdKind.MagicItem : KindConditions.IsChecked == true ? SrdKind.Condition : null;

    /// <summary>The search changed: the matches listed, best first, the first shown.</summary>
    private void Refresh()
    {
        _shown = _library.Search(SearchBox.Text ?? "", KindSet(Kind));
        Results.ItemsSource = _shown.Select(ListLine).ToList();
        CountText.Text = _shown.Count == 1 ? "1 match" : $"{_shown.Count} matches";
        InsertButton.IsEnabled = _shown.Count > 0;
        Results.SelectedIndex = _shown.Count > 0 ? 0 : -1;
        ShowSelected();
    }

    internal SrdEntry? Selected => Results.SelectedIndex >= 0 && Results.SelectedIndex < _shown.Count ? _shown[Results.SelectedIndex] : null;

    /// <summary>The entry chosen, as the document will have it.</summary>
    private void ShowSelected()
    {
        var normal = _styles.Get(StyleSheet.NormalStyle);
        var paragraphs = Selected switch
        {
            null => new List<Paragraph>(),
            { Monster: { } monster } => new List<Paragraph> { new(new[] { Run.ForStatBlock(monster, normal.Character) }, ParagraphFormat.Default) },
            var entry => SrdLibrary.ToParagraphs(entry, _styles),
        };
        paragraphs.Add(new Paragraph("", normal.Character));
        Preview.Document = new TextDocument(paragraphs) { Styles = _styles };
    }

    private void OnKeys(object? sender, KeyEventArgs e)
    {
        // Up and down move through the matches while typing in the search.
        if (SearchBox.IsFocused && e.Key is Key.Down or Key.Up && _shown.Count > 0)
        {
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, _shown.Count - 1);
            Results.ScrollIntoView(Results.SelectedIndex);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Selected != null)
        {
            OnInsert(this, e);
            e.Handled = true;
        }
    }

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        if (Selected is { } entry) Close(entry);
    }
}

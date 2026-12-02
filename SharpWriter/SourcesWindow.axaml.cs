using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What the Sources dialog leaves: the sources and style, and the citation to insert, if one was chosen.</summary>
public sealed record SourcesResult(IReadOnlyList<Source> Sources, CitationStyle Style, CitationContent? Insert);

/// <summary>
/// The document's sources (Phase 58), Word's Insert Citation and Source
/// Manager in one: the style, the sources to add, change or delete, and the
/// one to cite here with its pages. What is changed is kept however it closes,
/// as Word's Source Manager keeps it.
/// </summary>
public partial class SourcesWindow : DialogWindowBase
{
    private List<Source> _sources = new();
    private IReadOnlyList<string> _cited = Array.Empty<string>();
    private bool _picking;

    public SourcesWindow()
    {
        InitializeComponent();
        StyleBox.ItemsSource = Enum.GetValues<CitationStyle>().Select(Citations.NameOf).ToList();
    }

    protected override void CancelDialog() => Close(Result(null));

    private SourcesResult Result(CitationContent? insert) => new(_sources, (CitationStyle)Math.Max(0, StyleBox.SelectedIndex), insert);

    /// <summary>
    /// Shows the sources; <paramref name="cite"/> when a citation is to be
    /// chosen (Insert Citation), else only managed. <paramref name="cited"/>
    /// are the tags cited so far, in order, for a numbered style's preview.
    /// </summary>
    public static Task<SourcesResult?> ShowAsync(Window owner, IReadOnlyList<Source> sources, CitationStyle style, IReadOnlyList<string> cited, bool cite)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, owner, sources, style, cited, cite);
        var dialog = new SourcesWindow { _sources = sources.ToList(), _cited = cited, _picking = cite };
        dialog.Title = dialog.TitleText.Text = cite ? "Insert Citation" : "Manage Sources";
        dialog.StyleBox.SelectedIndex = (int)style;
        dialog.InsertButton.IsVisible = cite;
        dialog.PagesBox.IsVisible = cite;
        dialog.Refresh(0);
        dialog.Opened += (_, _) => dialog.SourceList.Focus();
        return dialog.ShowDialog<SourcesResult?>(owner);
    }

    private void Refresh(int select)
    {
        SourceList.ItemsSource = _sources.Select(SourceFields.Describe).ToList();
        SourceList.SelectedIndex = _sources.Count == 0 ? -1 : Math.Clamp(select, 0, _sources.Count - 1);
        Update();
    }

    private Source? Selected => SourceList.SelectedIndex is var i and >= 0 && i < _sources.Count ? _sources[i] : null;

    private void Update()
    {
        var selected = Selected;
        EditButton.IsEnabled = DeleteButton.IsEnabled = selected != null;
        InsertButton.IsEnabled = selected != null;
        var style = (CitationStyle)Math.Max(0, StyleBox.SelectedIndex);
        PreviewText.Text = selected == null
            ? "No sources yet: New makes one, as Word's Add New Source does."
            : (_picking ? "It will show: " : "Cited, it shows: ") + Preview(selected, style, PagesBox.Text ?? "", _sources, _cited);
    }

    /// <summary>What a citation of a source would show, numbered as it would be.</summary>
    public static string Preview(Source source, CitationStyle style, string pages, IReadOnlyList<Source> sources, IReadOnlyList<string> cited)
    {
        var numbers = Citations.Numbers(sources, cited.Append(source.Tag));
        return Citations.Cite(source, style, pages, numbers.TryGetValue(source.Tag, out var n) ? n : 1, sources);
    }

    private void OnStyleChanged(object? sender, SelectionChangedEventArgs e) { if (IsInitialized) Update(); }

    private void OnSourceChanged(object? sender, SelectionChangedEventArgs e) => Update();

    private void OnPagesChanged(object? sender, TextChangedEventArgs e) { if (IsInitialized) Update(); }

    private void OnSourceDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (_picking) OnInsert(sender, e);
        else OnEdit(sender, e);
    }

    private async void OnNew(object? sender, RoutedEventArgs e)
    {
        if (await SourceWindow.ShowAsync(this, null, _sources.Select(s => s.Tag).ToList()) is not { } made) return;
        _sources.Add(made);
        Refresh(_sources.Count - 1);
    }

    private async void OnEdit(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } source) return;
        var at = _sources.IndexOf(source);
        if (await SourceWindow.ShowAsync(this, source, _sources.Where(s => s != source).Select(s => s.Tag).ToList()) is not { } changed) return;
        _sources[at] = changed;
        Refresh(at);
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } source) return;
        var at = _sources.IndexOf(source);
        _sources.RemoveAt(at);
        Refresh(at);
    }

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        if (Selected is { } source) Close(Result(new CitationContent(source.Tag, (PagesBox.Text ?? "").Trim())));
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close(Result(null));

    // ---- on a text screen -----------------------------------------------------

    private static async Task<SourcesResult?> ShowTextAsync(ITextScreenHost host, Window owner, IReadOnlyList<Source> start, CitationStyle style, IReadOnlyList<string> cited, bool cite)
    {
        var sources = start.ToList();
        var selected = 0;
        var pages = "";
        while (true)
        {
            var box = new TextDialog(cite ? "Insert Citation" : "Manage Sources", 74, 21);
            box.Add(new TextLabel("_Style:") { Column = 2, Row = 1 });
            var styles = box.Add(new TextList(Enum.GetValues<CitationStyle>().Select(Citations.NameOf).ToList(), (int)style) { Column = 10, Row = 1, Width = 60, Height = 3 });
            box.Add(new TextLabel("Sour_ces:") { Column = 2, Row = 5 });
            var list = box.Add(new TextList(sources.Count == 0 ? new List<string> { "(none yet: New makes one)" } : sources.Select(SourceFields.Describe).ToList(),
                                            Math.Clamp(selected, 0, Math.Max(0, sources.Count - 1))) { Column = 2, Row = 6, Width = 70, Height = 8 });
            TextField? pagesBox = null;
            if (cite)
            {
                box.Add(new TextLabel("_Pages to cite:") { Column = 2, Row = 15 });
                pagesBox = box.Add(new TextField(pages) { Column = 18, Row = 15, Width = 20 });
            }
            box.Focus(list);
            var buttons = new List<(string, string, bool, bool)>();
            if (cite) buttons.Add(("_Insert", "insert", true, false));
            buttons.AddRange(new[] { ("_New...", "new", false, false), ("_Edit...", "edit", false, false), ("_Delete", "delete", false, false), ("Close", "close", !cite, true) });
            box.Buttons(buttons.ToArray());
            var pressed = await host.ShowTextDialogAsync(box);
            style = (CitationStyle)Math.Max(0, styles.Selected);
            selected = list.Selected;
            pages = pagesBox?.Text ?? "";
            var chosen = sources.Count > 0 && selected >= 0 && selected < sources.Count ? sources[selected] : null;
            switch (pressed)
            {
                case "insert" when chosen != null:
                    return new SourcesResult(sources, style, new CitationContent(chosen.Tag, pages.Trim()));
                case "new":
                    if (await SourceWindow.ShowAsync(owner, null, sources.Select(s => s.Tag).ToList()) is { } made) { sources.Add(made); selected = sources.Count - 1; }
                    break;
                case "edit" when chosen != null:
                    if (await SourceWindow.ShowAsync(owner, chosen, sources.Where(s => s != chosen).Select(s => s.Tag).ToList()) is { } changed) sources[selected] = changed;
                    break;
                case "delete" when chosen != null:
                    sources.RemoveAt(selected);
                    break;
                case "insert" or "edit" or "delete":
                    break;
                default:
                    return new SourcesResult(sources, style, null);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Format ▸ Multilevel List, as Word's gallery: the built-in schemes and
/// the document's own, each shown as its first three levels; Define New
/// to make one. The caret's list's scheme is chosen to begin with.
/// </summary>
public partial class ListGalleryWindow : DialogWindowBase
{
    private List<(string Name, ListDefinition Definition)> _schemes = new();
    private Func<ListDefinition, Task<ListDefinition?>> _define = _ => Task.FromResult<ListDefinition?>(null);
    private Func<string, IReadOnlyList<ListDefinition>?> _delete = _ => null;
    private ListDefinition? _current;

    public ListGalleryWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// The scheme chosen, or null. <paramref name="current"/> is the caret's
    /// list's, if any; <paramref name="own"/> the document's named list
    /// styles; <paramref name="define"/> opens Define New from a scheme.
    /// </summary>
    public static Task<ListDefinition?> ShowAsync(Window owner, ListDefinition? current, IReadOnlyList<ListDefinition> own,
                                                  Func<ListDefinition, Task<ListDefinition?>> define,
                                                  Func<string, IReadOnlyList<ListDefinition>?>? deleteStyle = null)
    {
        var schemes = Schemes(current, own);
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, schemes, current, define);

        var dialog = new ListGalleryWindow { _schemes = schemes, _define = define, _delete = deleteStyle ?? (_ => null), _current = current };
        dialog.SchemeList.ItemsSource = schemes.Select(s => Preview(s.Name, s.Definition)).ToList();
        dialog.SchemeList.SelectedIndex = Math.Max(0, current == null ? 0 : schemes.FindIndex(s => s.Definition.Equivalent(current)));
        dialog.HintText.Text = current != null
            ? "The caret is on a list: the scheme chosen is the whole list's."
            : "The selected paragraphs become a list. Tab and Shift+Tab move an item a level in or out.";
        return dialog.ShowDialog<ListDefinition?>(owner);
    }

    /// <summary>The schemes offered: the caret's list's when it is none of the others, the document's list styles, then the built-in ones.</summary>
    private static List<(string Name, ListDefinition Definition)> Schemes(ListDefinition? current, IReadOnlyList<ListDefinition> own)
    {
        var schemes = new List<(string, ListDefinition)>();
        foreach (var style in own.Where(ListLibrary.IsListStyle).OrderBy(l => l.Name)) schemes.Add((style.Name + " (list style)", style));
        schemes.AddRange(ListLibrary.Gallery);
        if (current != null && !schemes.Any(s => s.Item2.Equivalent(current))) schemes.Insert(0, ("The list at the caret", current));
        return schemes;
    }

    /// <summary>A scheme's first three levels, as it numbers three nested items, beside its name.</summary>
    internal static string PreviewText(ListDefinition definition)
    {
        var count = Enumerable.Range(0, ListLibrary.Levels).Select(l => definition.Level(l).Start).ToArray();
        return string.Join("\n", Enumerable.Range(0, 3).Select(l => new string(' ', l * 3) + ListNumbering.MarkerText(definition, l, count) + "  ────"));
    }

    private static Control Preview(string name, ListDefinition definition)
    {
        var panel = new StackPanel { Spacing = 2, Margin = new Thickness(2, 4) };
        panel.Children.Add(new TextBlock { Text = name, FontWeight = FontWeight.SemiBold });
        var lines = new StackPanel { Spacing = 0, Margin = new Thickness(8, 2, 0, 2) };
        var count = Enumerable.Range(0, ListLibrary.Levels).Select(l => definition.Level(l).Start).ToArray();
        for (var l = 0; l < 3; l++)
        {
            var level = definition.Level(l);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Math.Min(level.NumberAt, 140) * 0.8, 0, 0, 0) };
            var marker = new TextBlock { Text = ListNumbering.MarkerText(definition, l, count), MinWidth = Math.Max(14, (level.TextAt - level.NumberAt) * 0.8) };
            if (level.Font != null) marker.FontFamily = new FontFamily(level.Font);
            row.Children.Add(marker);
            row.Children.Add(new Border { Width = 120, Height = 2, Background = Brushes.Gray, Opacity = 0.5, VerticalAlignment = VerticalAlignment.Center });
            lines.Children.Add(row);
        }
        panel.Children.Add(lines);
        return panel;
    }

    private ListDefinition? Chosen => SchemeList.SelectedIndex is >= 0 and var i && i < _schemes.Count ? _schemes[i].Definition : null;

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    /// <summary>Delete List Style: only for a list style; the document's lists of it keep their numbering.</summary>
    private void OnSchemePicked(object? sender, SelectionChangedEventArgs e) =>
        DeleteButton.IsEnabled = Chosen is { } chosen && ListLibrary.IsListStyle(chosen);

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (Chosen is not { Name: { } name } chosen || !ListLibrary.IsListStyle(chosen) || _delete(name) is not { } left) return;
        _schemes = Schemes(_current, left);
        SchemeList.ItemsSource = _schemes.Select(s => Preview(s.Name, s.Definition)).ToList();
        SchemeList.SelectedIndex = 0;
    }

    private void OnSchemeDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e) => Close(Chosen);

    private async void OnDefine(object? sender, RoutedEventArgs e)
    {
        if (await _define(Chosen ?? ListLibrary.DefaultNumbers) is { } defined) Close(defined);
    }

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<ListDefinition?> ShowTextAsync(ITextScreenHost host, List<(string Name, ListDefinition Definition)> schemes, ListDefinition? current,
                                                             Func<ListDefinition, Task<ListDefinition?>> define)
    {
        var box = new TextDialog("Multilevel List", 60, 18);
        box.Add(TextLabel.Literal(current != null ? "The caret's list takes the scheme chosen." : "The selected paragraphs become a list.", 2, 1));
        var picked = Math.Max(0, current == null ? 0 : schemes.FindIndex(s => s.Definition.Equivalent(current)));
        var list = box.Add(new TextList(schemes.Select(s => s.Name + "   " + PreviewText(s.Definition).Split('\n')[1].Trim()).ToList(), picked)
                           { Column = 2, Row = 3, Width = 54, Height = 10 });
        box.Buttons(("OK", "ok", true, false), ("Define New", "define", false, false), ("Cancel", "cancel", false, true));
        var result = await host.ShowTextDialogAsync(box);
        var chosen = schemes[Math.Clamp(list.Selected, 0, schemes.Count - 1)].Definition;
        return result switch
        {
            "ok" => chosen,
            "define" => await define(chosen),
            _ => null,
        };
    }
}

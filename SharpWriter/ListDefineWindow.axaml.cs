using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Define New Multilevel List, as Word's: for each of the nine levels, its
/// number style, its number format (%1 is level 1's number), where it starts,
/// where the number and the text stand, legal numbering, and for a bullet its
/// symbol and font, with a preview of all nine.
/// </summary>
public partial class ListDefineWindow : DialogWindowBase
{
    public static readonly (string Name, ListNumberStyle Style)[] NumberStyles =
    {
        ("1, 2, 3", ListNumberStyle.Decimal), ("01, 02, 03", ListNumberStyle.DecimalZero), ("a, b, c", ListNumberStyle.LowerLetter),
        ("A, B, C", ListNumberStyle.UpperLetter), ("i, ii, iii", ListNumberStyle.LowerRoman), ("I, II, III", ListNumberStyle.UpperRoman),
        ("Bullet", ListNumberStyle.Bullet), ("(none)", ListNumberStyle.None),
    };

    private static readonly (string Name, ListNumberAlign Align)[] Aligns =
        { ("Left", ListNumberAlign.Left), ("Centred", ListNumberAlign.Center), ("Right", ListNumberAlign.Right) };

    private ListLevelFormat[] _levels = Array.Empty<ListLevelFormat>();
    private ListDefinition _base = ListLibrary.DefaultNumbers;
    private int _level;
    private bool _loading;
    private Func<Task<(string Symbol, string? Font)?>> _pickSymbol = () => Task.FromResult<(string, string?)?>(null);

    public ListDefineWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The scheme defined from <paramref name="from"/>, or null for Cancel. <paramref name="pickSymbol"/> opens the Symbol dialog.</summary>
    public static Task<ListDefinition?> ShowAsync(Window owner, ListDefinition from, Func<Task<(string Symbol, string? Font)?>> pickSymbol)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, from);

        var dialog = new ListDefineWindow
        {
            _base = from,
            _levels = Enumerable.Range(0, ListLibrary.Levels).Select(from.Level).ToArray(),
            _pickSymbol = pickSymbol,
        };
        dialog.StyleBox.ItemsSource = NumberStyles.Select(s => s.Name).ToList();
        dialog.AlignBox.ItemsSource = Aligns.Select(a => a.Name).ToList();
        dialog.LevelList.ItemsSource = Enumerable.Range(1, ListLibrary.Levels).Select(n => n.ToString()).ToList();
        dialog.LevelList.SelectedIndex = 0;
        dialog.NameBox.Text = from.Name ?? "";   // a list style's name: saving changes it, and every list of it
        return dialog.ShowDialog<ListDefinition?>(owner);
    }

    /// <summary>The scheme as it stands in the dialog: the base's id, so applying it makes it a list of its own.</summary>
    internal ListDefinition Defined => _base with
    {
        Id = _base.Id.Split('~')[0] + "-own",
        Levels = _levels.ToList(),
        Name = NameBox?.Text?.Trim() is { Length: > 0 } name ? name : null,
    };

    private void OnLevelPicked(object? sender, SelectionChangedEventArgs e)
    {
        _level = Math.Max(0, LevelList.SelectedIndex);
        Load();
    }

    /// <summary>The level's settings into the boxes.</summary>
    private void Load()
    {
        _loading = true;
        var l = _levels[_level];
        StyleBox.SelectedIndex = Array.FindIndex(NumberStyles, s => s.Style == l.Style);
        PatternBox.Text = l.Pattern;
        StartBox.Text = l.Start.ToString();
        NumberAtBox.Text = Measurement.Inches(l.NumberAt);
        AlignBox.SelectedIndex = Array.FindIndex(Aligns, a => a.Align == l.Align);
        TextAtBox.Text = Measurement.Inches(l.TextAt);
        LegalBox.IsChecked = l.Legal;
        _loading = false;
        Refresh();
    }

    private void OnPickEdited(object? sender, SelectionChangedEventArgs e) => Edited();
    private void OnTypeEdited(object? sender, TextChangedEventArgs e) => Edited();
    private void OnCheckEdited(object? sender, RoutedEventArgs e) => Edited();

    /// <summary>The boxes' settings into the level, then the preview.</summary>
    private void Edited()
    {
        if (_loading || _levels.Length == 0) return;
        var l = _levels[_level];
        var style = NumberStyles[Math.Max(0, StyleBox.SelectedIndex)].Style;
        var pattern = PatternBox.Text ?? "";
        // A bullet chosen where there was a number: a bullet to show; a number where there was a bullet: this level's.
        if (style == ListNumberStyle.Bullet && !l.IsBullet && pattern.Contains('%')) pattern = "•";
        if (style != ListNumberStyle.Bullet && l.IsBullet) pattern = $"%{_level + 1}.";
        _levels[_level] = l with
        {
            Style = style,
            Pattern = pattern,
            Font = style == ListNumberStyle.Bullet ? l.Font : null,
            Start = int.TryParse(StartBox.Text, out var start) && start >= 0 ? start : l.Start,
            NumberAt = Measurement.Parse(NumberAtBox.Text) is { } numberAt and >= 0 ? numberAt : l.NumberAt,
            Align = Aligns[Math.Max(0, AlignBox.SelectedIndex)].Align,
            TextAt = Measurement.Parse(TextAtBox.Text) is { } textAt and >= 0 ? textAt : l.TextAt,
            Legal = LegalBox.IsChecked == true,
        };
        if (PatternBox.Text != pattern) { _loading = true; PatternBox.Text = pattern; _loading = false; }
        Refresh();
    }

    private async void OnSymbol(object? sender, RoutedEventArgs e)
    {
        if (await _pickSymbol() is not { } picked) return;
        _levels[_level] = _levels[_level] with { Style = ListNumberStyle.Bullet, Pattern = picked.Symbol, Font = picked.Font };
        Load();
    }

    /// <summary>The bullet's font, what is wrong if anything, and the preview of all nine levels.</summary>
    private void Refresh()
    {
        var l = _levels[_level];
        SymbolButton.IsEnabled = l.IsBullet;
        FontText.Text = l.IsBullet ? $"{l.Pattern}  in {l.Font ?? "the text's font"}" : "";
        ProblemText.Text = Problem(l, _level) ?? "";
        OkButton.IsEnabled = _levels.Select((x, i) => Problem(x, i)).All(p => p == null);

        PreviewCanvas.Children.Clear();
        var count = Enumerable.Range(0, ListLibrary.Levels).Select(i => _levels[i].Start).ToArray();
        const double scale = 1.0;   // a point a pixel, near enough to see the shape
        for (var i = 0; i < ListLibrary.Levels; i++)
        {
            var level = _levels[i];
            var marker = new TextBlock { Text = ListNumbering.MarkerText(Defined, i, count), FontSize = 10.5, Foreground = Brushes.Black };
            if (level.Font != null) marker.FontFamily = new FontFamily(level.Font);
            if (i == _level) marker.FontWeight = FontWeight.Bold;
            marker.Measure(Avalonia.Size.Infinity);
            var width = marker.DesiredSize.Width;
            var x = level.Align switch { ListNumberAlign.Right => level.NumberAt - width, ListNumberAlign.Center => level.NumberAt - width / 2, _ => level.NumberAt } * scale;
            Canvas.SetLeft(marker, Math.Max(0, x));
            Canvas.SetTop(marker, i * 18.5);
            PreviewCanvas.Children.Add(marker);
            var line = new Border { Width = 220, Height = 3, Background = i == _level ? Brushes.DimGray : Brushes.LightGray };
            Canvas.SetLeft(line, level.TextAt * scale);
            Canvas.SetTop(line, i * 18.5 + 7);
            PreviewCanvas.Children.Add(line);
        }
    }

    /// <summary>What is wrong with a level, or null: a number style needs its own number in the format.</summary>
    internal static string? Problem(ListLevelFormat level, int index) =>
        level.Style is ListNumberStyle.Bullet or ListNumberStyle.None ? (level.Pattern.Length == 0 && level.IsBullet ? $"Level {index + 1}: choose a bullet." : null)
        : !level.Pattern.Contains($"%{index + 1}") ? $"Level {index + 1}: its number format needs %{index + 1}, where its own number goes."
        : null;

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Defined);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    /// <summary>One level at a time: which, its number style, its format and where it starts; the rest as they were.</summary>
    private static async Task<ListDefinition?> ShowTextAsync(ITextScreenHost host, ListDefinition scheme)
    {
        var levels = Enumerable.Range(0, ListLibrary.Levels).Select(scheme.Level).ToArray();
        var box = new TextDialog("Define New Multilevel List", 62, 18);
        box.Add(new TextLabel("_Level (1-9):") { Column = 2, Row = 1 });
        var level = box.Add(new TextField("1") { Column = 18, Row = 1, Width = 4 });
        box.Add(TextLabel.Literal("Number style", 2, 3, bright: true));
        var style = box.Add(new TextRadioGroup(NumberStyles.Select(s => s.Name).ToList(), 0) { Column = 2, Row = 4 });
        box.Add(new TextLabel("_Format:") { Column = 24, Row = 4 });
        var pattern = box.Add(new TextField(levels[0].Pattern) { Column = 34, Row = 4, Width = 24 });
        box.Add(new TextLabel("_Start at:") { Column = 24, Row = 6 });
        var start = box.Add(new TextField(levels[0].Start.ToString()) { Column = 34, Row = 6, Width = 6 });
        box.Add(TextLabel.Literal("%1 is level 1's number, %2 level 2's.", 24, 8));
        box.Add(new TextLabel("List style _name:") { Column = 2, Row = 13 });
        var name = box.Add(new TextField(scheme.Name ?? "") { Column = 20, Row = 13, Width = 38 });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        var at = Math.Clamp(int.TryParse(level.Text, out var n) ? n - 1 : 0, 0, ListLibrary.Levels - 1);
        var chosen = NumberStyles[Math.Max(0, style.Selected)].Style;
        levels[at] = levels[at] with
        {
            Style = chosen,
            Pattern = pattern.Text.Length > 0 ? pattern.Text : chosen == ListNumberStyle.Bullet ? "•" : $"%{at + 1}.",
            Start = int.TryParse(start.Text, out var s) && s >= 0 ? s : levels[at].Start,
        };
        if (Problem(levels[at], at) != null) return null;
        return scheme with { Id = scheme.Id.Split('~')[0] + "-own", Levels = levels.ToList(), Name = name.Text.Trim() is { Length: > 0 } n2 ? n2 : null };
    }
}

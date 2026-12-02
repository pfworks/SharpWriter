using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>The line numbering chosen (or none), and whether for the whole document or the caret's section.</summary>
public sealed record LineNumbersChoice(LineNumbering? Numbering, bool WholeDocument);

/// <summary>
/// Format ▸ Paragraph ▸ Line Numbers (Phase 54), as Word's Line Numbers: add
/// them or not, start at, from text (Auto, a quarter inch), count by, and
/// restart each page, each section, or continuous; for the whole document or
/// this section.
/// </summary>
public partial class LineNumbersWindow : DialogWindowBase
{
    /// <summary>The distances offered from the text, in points: Auto first, as Word's box starts.</summary>
    private static readonly double[] Distances = { 0, 9, 18, 27, 36, 54, 72 };

    public LineNumbersWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<LineNumbersChoice?> ShowAsync(Window owner, LineNumbering? current, bool sections)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, current);
        var dialog = new LineNumbersWindow();
        var shown = current ?? new LineNumbering();
        dialog.AddBox.IsChecked = current != null;
        dialog.StartBox.Value = shown.Start;
        dialog.CountBox.Value = shown.CountBy;
        var distances = Distances.Contains(shown.Distance) ? Distances : Distances.Append(shown.Distance).OrderBy(d => d).ToArray();
        dialog.DistanceBox.ItemsSource = distances.Select(d => d == 0 ? "Auto" : (d / 72).ToString("0.##", CultureInfo.InvariantCulture) + "\"").ToList();
        dialog.DistanceBox.Tag = distances;
        dialog.DistanceBox.SelectedIndex = Array.IndexOf(distances, shown.Distance);
        (shown.Restart switch { LineNumberRestart.EachSection => dialog.SectionOption, LineNumberRestart.Continuous => dialog.ContinuousOption, _ => dialog.PageOption }).IsChecked = true;
        dialog.ApplyBox.ItemsSource = new[] { "Whole document", "This section" };
        dialog.ApplyBox.SelectedIndex = 0;
        dialog.ApplyPanel.IsVisible = sections;
        dialog.Follow();
        return dialog.ShowDialog<LineNumbersChoice?>(owner);
    }

    private void OnAddChanged(object? sender, RoutedEventArgs e) => Follow();

    /// <summary>The settings can be changed only with numbering added, as Word's dialog has it.</summary>
    private void Follow()
    {
        if (OptionsPanel == null || RestartPanel == null) return;
        OptionsPanel.IsEnabled = RestartPanel.IsEnabled = AddBox.IsChecked == true;
    }

    internal LineNumbersChoice Chosen
    {
        get
        {
            var whole = ApplyBox.SelectedIndex <= 0;
            if (AddBox.IsChecked != true) return new LineNumbersChoice(null, whole);
            var distances = DistanceBox.Tag as double[] ?? Distances;
            return new LineNumbersChoice(new LineNumbering
            {
                Start = (int)(StartBox.Value ?? 1),
                CountBy = (int)(CountBox.Value ?? 1),
                Distance = distances[Math.Clamp(DistanceBox.SelectedIndex, 0, distances.Length - 1)],
                Restart = SectionOption.IsChecked == true ? LineNumberRestart.EachSection : ContinuousOption.IsChecked == true ? LineNumberRestart.Continuous : LineNumberRestart.EachPage,
            }.Sanitized(), whole);
        }
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<LineNumbersChoice?> ShowTextAsync(ITextScreenHost host, LineNumbering? current)
    {
        var box = new TextDialog("Line Numbers", 50, 12);
        var add = box.Add(new TextCheck("_Add line numbering", current != null) { Column = 2, Row = 1 });
        box.Add(new TextLabel("_Start at:") { Column = 2, Row = 3 });
        var start = box.Add(new TextField((current?.Start ?? 1).ToString(CultureInfo.InvariantCulture)) { Column = 14, Row = 3, Width = 6 });
        box.Add(new TextLabel("Count _by:") { Column = 24, Row = 3 });
        var count = box.Add(new TextField((current?.CountBy ?? 1).ToString(CultureInfo.InvariantCulture)) { Column = 35, Row = 3, Width = 4 });
        var restart = box.Add(new TextRadioGroup(new[] { "Each _page", "Each s_ection", "_Continuous" }, (int)(current?.Restart ?? LineNumberRestart.EachPage)) { Column = 2, Row = 5, Across = true });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        if (!add.IsChecked) return new LineNumbersChoice(null, true);
        return new LineNumbersChoice(new LineNumbering
        {
            Start = int.TryParse(start.Text, out var s) ? s : 1,
            CountBy = int.TryParse(count.Text, out var c) ? c : 1,
            Distance = current?.Distance ?? 0,
            Restart = (LineNumberRestart)restart.Selected,
        }.Sanitized(), true);
    }
}

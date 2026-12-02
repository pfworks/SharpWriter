using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>A caption as the dialog sets it: its label, numbering, words, and whether it goes above the caret's paragraph or below.</summary>
public sealed record CaptionChoice(string Label, PageNumberFormat Format, string Words, bool Above);

/// <summary>
/// Insert ▸ Caption, as Word's: the label (Figure, Table, Equation, or one of
/// the user's own), where the caption goes, how it is numbered, and its words,
/// with the number it will have shown beside them. The number is a field
/// that counts itself (<see cref="SequenceContent"/>).
/// </summary>
public partial class CaptionWindow : DialogWindowBase
{
    internal static readonly (string Name, PageNumberFormat Format)[] Formats =
    {
        ("1, 2, 3", PageNumberFormat.Decimal), ("a, b, c", PageNumberFormat.LowerLetter), ("A, B, C", PageNumberFormat.UpperLetter),
        ("i, ii, iii", PageNumberFormat.LowerRoman), ("I, II, III", PageNumberFormat.UpperRoman),
    };

    private static readonly string[] Positions = { "Below the selected item", "Above the selected item" };

    private Func<string, bool, int> _countOf = (_, _) => 0;
    private List<string> _labels = new();

    public CaptionWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// The caption chosen, or null for Cancel. <paramref name="labels"/> are the
    /// labels to offer, the last used first; <paramref name="countOf"/> how many
    /// captions of a label come before the new one, placed above (true) or
    /// below the caret's paragraph, for the number shown.
    /// </summary>
    public static Task<CaptionChoice?> ShowAsync(Window owner, IReadOnlyList<string> labels, string label, Func<string, bool, int> countOf, bool tableAtCaret)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, labels, label, countOf, tableAtCaret);

        var dialog = new CaptionWindow { _countOf = countOf, _labels = labels.ToList() };
        dialog.LabelBox.ItemsSource = dialog._labels;
        dialog.LabelBox.SelectedItem = dialog._labels.FirstOrDefault(l => string.Equals(l, label, StringComparison.OrdinalIgnoreCase)) ?? dialog._labels[0];
        dialog.PositionBox.ItemsSource = Positions;
        dialog.PositionBox.SelectedIndex = tableAtCaret ? 1 : 0;   // a table's caption goes above it, a picture's below, as Word's do
        dialog.FormatBox.ItemsSource = Formats.Select(f => f.Name).ToList();
        dialog.FormatBox.SelectedIndex = 0;
        dialog.Changed();
        dialog.Opened += (_, _) => dialog.WordsBox.Focus();
        return dialog.ShowDialog<CaptionChoice?>(owner);
    }

    private string Label => LabelBox.SelectedItem as string ?? Captions.Labels[0];
    private PageNumberFormat Format => Formats[Math.Max(0, FormatBox.SelectedIndex)].Format;

    internal CaptionChoice Chosen => new(Label, Format, WordsBox.Text ?? "", PositionBox.SelectedIndex == 1);

    private void Changed()
    {
        var number = PageNumbering.Format(_countOf(Label, PositionBox.SelectedIndex == 1) + 1, Format);
        NumberText.Text = (WordsBox.Text ?? "").Trim().Length > 0 ? $"{Label} {number}:" : $"{Label} {number}";
    }

    private void OnTyped(object? sender, TextChangedEventArgs e) => Changed();
    private void OnPicked(object? sender, SelectionChangedEventArgs e) => Changed();

    private void OnNewLabel(object? sender, RoutedEventArgs e)
    {
        NewLabelPanel.IsVisible = true;
        NewLabelBox.Focus();
    }

    private void OnAddLabel(object? sender, RoutedEventArgs e)
    {
        var label = (NewLabelBox.Text ?? "").Trim();
        if (label.Length == 0) return;
        if (!_labels.Contains(label, StringComparer.OrdinalIgnoreCase)) _labels.Add(label);
        LabelBox.ItemsSource = null;
        LabelBox.ItemsSource = _labels;
        LabelBox.SelectedItem = _labels.First(l => string.Equals(l, label, StringComparison.OrdinalIgnoreCase));
        NewLabelPanel.IsVisible = false;
        WordsBox.Focus();
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<CaptionChoice?> ShowTextAsync(ITextScreenHost host, IReadOnlyList<string> labels, string label, Func<string, bool, int> countOf, bool tableAtCaret)
    {
        var box = new TextDialog("Caption", 60, 15);
        box.Add(new TextLabel("_Words:") { Column = 2, Row = 1 });
        var words = box.Add(new TextField("") { Column = 12, Row = 1, Width = 44 });
        box.Add(new TextLabel("_Label:") { Column = 2, Row = 3 });
        var name = box.Add(new TextField(label) { Column = 12, Row = 3, Width = 20 });
        box.Add(TextLabel.Literal(string.Join(", ", labels), 34, 3));
        box.Add(TextLabel.Literal("Position", 2, 5, bright: true));
        var position = box.Add(new TextRadioGroup(new[] { "_Below", "_Above" }, tableAtCaret ? 1 : 0) { Column = 2, Row = 6 });
        box.Add(TextLabel.Literal("Numbering", 22, 5, bright: true));
        var format = box.Add(new TextRadioGroup(Formats.Select(f => f.Name).ToList(), 0) { Column = 22, Row = 6 });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        var chosen = name.Text.Trim().Length > 0 ? name.Text.Trim() : label;
        return new CaptionChoice(chosen, Formats[Math.Max(0, format.Selected)].Format, words.Text, position.Selected == 1);
    }
}

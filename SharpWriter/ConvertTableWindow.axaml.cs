using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What Convert Text to Table or Table to Text was asked for.</summary>
public sealed record ConvertChoice(TableSeparator Separator, char Other, int Columns, TableFit Fit);

/// <summary>
/// Table ▸ Convert (Phase 61), as Word's two dialogs. Convert Text to Table:
/// Table size (the number of columns, the rows it makes), AutoFit behavior,
/// and Separate text at Paragraphs, Commas, Tabs or Other, Word's guess
/// chosen first. Convert Table to Text: Separate text with Paragraph marks,
/// Tabs, Commas or Other.
/// </summary>
public partial class ConvertTableWindow : DialogWindowBase
{
    private IReadOnlyList<Paragraph> _paragraphs = Array.Empty<Paragraph>();
    private bool _toText;
    private bool _filling;

    public ConvertTableWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>Convert Text to Table, for these paragraphs.</summary>
    public static Task<ConvertChoice?> ShowToTableAsync(Window owner, IReadOnlyList<Paragraph> paragraphs)
    {
        var (separator, columns) = TableConversion.Guess(paragraphs);
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, paragraphs, separator, columns, toText: false);
        var dialog = new ConvertTableWindow { _paragraphs = paragraphs, _filling = true };
        dialog.FixedOption.IsChecked = true;
        dialog.Choose(separator);
        dialog.ColumnsBox.Value = columns;
        dialog._filling = false;
        dialog.Follow(recount: false);
        return dialog.ShowDialog<ConvertChoice?>(owner);
    }

    /// <summary>Convert Table to Text: tabs first, as Word's.</summary>
    public static Task<ConvertChoice?> ShowToTextAsync(Window owner)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, Array.Empty<Paragraph>(), TableSeparator.Tabs, 1, toText: true);
        var dialog = new ConvertTableWindow { _toText = true, Title = "Convert Table to Text" };
        dialog.TitleText.Text = "Convert Table to Text";
        dialog.SizePanel.IsVisible = false;
        dialog.SeparateLabel.Text = "Separate text with";
        dialog.ParagraphsOption.Content = "_Paragraph marks";
        dialog.Choose(TableSeparator.Tabs);
        return dialog.ShowDialog<ConvertChoice?>(owner);
    }

    private void Choose(TableSeparator separator) =>
        (separator switch
        {
            TableSeparator.Paragraphs => ParagraphsOption,
            TableSeparator.Commas => CommasOption,
            TableSeparator.Other => OtherOption,
            _ => TabsOption,
        }).IsChecked = true;

    private TableSeparator Separator =>
        ParagraphsOption.IsChecked == true ? TableSeparator.Paragraphs :
        CommasOption.IsChecked == true ? TableSeparator.Commas :
        OtherOption.IsChecked == true ? TableSeparator.Other : TableSeparator.Tabs;

    private char Other => OtherBox.Text is { Length: > 0 } text ? text[0] : '-';

    private void OnSeparatorChanged(object? sender, RoutedEventArgs e) => Follow(recount: true);

    private void OnOtherChanged(object? sender, TextChangedEventArgs e) => Follow(recount: OtherOption?.IsChecked == true);

    private void OnColumnsChanged(object? sender, NumericUpDownValueChangedEventArgs e) => Follow(recount: false);

    /// <summary>A separator chosen sets the columns to what it makes, as Word's does; the rows follow both.</summary>
    private void Follow(bool recount)
    {
        if (_filling || _toText || RowsText == null || ColumnsBox == null) return;
        if (recount)
        {
            _filling = true;
            ColumnsBox.Value = TableConversion.ColumnsFor(_paragraphs, Separator, Other);
            _filling = false;
        }
        var columns = (int)(ColumnsBox.Value ?? 1);
        RowsText.Text = TableConversion.RowsFor(_paragraphs, Separator, Other, columns).ToString(System.Globalization.CultureInfo.CurrentCulture);
    }

    internal ConvertChoice Chosen => new(Separator, Other, (int)(ColumnsBox.Value ?? 1),
        ContentsOption.IsChecked == true ? TableFit.Contents : WindowOption.IsChecked == true ? TableFit.Window : TableFit.Fixed);

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<ConvertChoice?> ShowTextAsync(ITextScreenHost host, IReadOnlyList<Paragraph> paragraphs, TableSeparator separator, int columns, bool toText)
    {
        var box = new TextDialog(toText ? "Convert Table to Text" : "Convert Text to Table", 50, toText ? 9 : 13);
        var row = 1;
        TextField? count = null;
        TextRadioGroup? fit = null;
        if (!toText)
        {
            box.Add(new TextLabel("Number of _columns:") { Column = 2, Row = row });
            count = box.Add(new TextField(columns.ToString(System.Globalization.CultureInfo.InvariantCulture)) { Column = 23, Row = row, Width = 5 });
            fit = box.Add(new TextRadioGroup(new[] { "Fi_xed", "Auto_Fit to contents", "AutoFit to win_dow" }, 0) { Column = 2, Row = row + 2, Across = true });
            row += 4;
        }
        box.Add(new TextLabel(toText ? "Separate text with:" : "Separate text at:") { Column = 2, Row = row });
        var cut = box.Add(new TextRadioGroup(new[] { toText ? "_Paragraph marks" : "_Paragraphs", "_Tabs", "Co_mmas" },
            separator switch { TableSeparator.Paragraphs => 0, TableSeparator.Commas => 2, _ => 1 }) { Column = 4, Row = row + 1, Across = true });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        var chosen = cut.Selected switch { 0 => TableSeparator.Paragraphs, 2 => TableSeparator.Commas, _ => TableSeparator.Tabs };
        var asked = int.TryParse(count?.Text, out var n) ? n : TableConversion.ColumnsFor(paragraphs, chosen, '-');
        // A separator other than the guess, with the columns left as guessed: the columns it makes.
        if (!toText && chosen != separator && asked == columns) asked = TableConversion.ColumnsFor(paragraphs, chosen, '-');
        return new ConvertChoice(chosen, '-', Math.Clamp(asked, 1, TableOperations.MaxColumns),
            fit?.Selected switch { 1 => TableFit.Contents, 2 => TableFit.Window, _ => TableFit.Fixed });
    }
}

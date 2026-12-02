using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Table ▸ Sort, as Word's: sort by a field (a table's column, or a
/// paragraph's whole text or one of its fields), then by two more, each as
/// text, a number or a date, ascending or descending; a header row; the
/// paragraphs' separator; capitals told apart or not.
/// </summary>
public partial class SortWindow : DialogWindowBase
{
    private static readonly string[] Types = { "Text", "Number", "Date" };
    private static readonly string[] Orders = { "Ascending", "Descending" };

    private bool _table;
    private int _fields;
    private IReadOnlyList<string> _headers = Array.Empty<string>();

    public SortWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// The sort chosen, or null. For a table, <paramref name="fields"/> is its
    /// columns and <paramref name="headers"/> its first row's words; for
    /// paragraphs, the most fields any has.
    /// </summary>
    public static Task<SortOptions?> ShowAsync(Window owner, bool table, int fields, IReadOnlyList<string> headers, bool headerRow)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, table, fields);

        var dialog = new SortWindow { _table = table, _fields = Math.Max(1, fields), _headers = headers };
        dialog.WhatText.Text = table ? "The table's rows, by their columns' words." : "The selected paragraphs, whole, by their words or a field of them.";
        dialog.SeparatorPanel.IsVisible = !table;
        dialog.HeaderBox.IsChecked = headerRow;
        foreach (var (type, order) in new[] { (dialog.Type1, dialog.Order1), (dialog.Type2, dialog.Order2), (dialog.Type3, dialog.Order3) })
        {
            type.ItemsSource = Types;
            type.SelectedIndex = 0;
            order.ItemsSource = Orders;
            order.SelectedIndex = 0;
        }
        dialog.FillFields();
        return dialog.ShowDialog<SortOptions?>(owner);
    }

    /// <summary>The fields offered: a table's columns (by their headings with a header row), or a paragraph's whole text and its fields.</summary>
    private void FillFields()
    {
        var names = new List<string>();
        if (_table)
            for (var c = 0; c < _fields; c++)
                names.Add(HeaderBox.IsChecked == true && c < _headers.Count && _headers[c].Length > 0 ? _headers[c] : $"Column {c + 1}");
        else
        {
            names.Add("Paragraphs");
            for (var f = 1; f <= _fields; f++) names.Add($"Field {f}");
        }
        var keep = new[] { Field1.SelectedIndex, Field2.SelectedIndex, Field3.SelectedIndex };
        Field1.ItemsSource = names;
        Field1.SelectedIndex = keep[0] is >= 0 and var a && a < names.Count ? a : 0;
        var withNone = new[] { "(none)" }.Concat(names).ToList();
        Field2.ItemsSource = withNone;
        Field2.SelectedIndex = keep[1] is >= 0 and var b && b < withNone.Count ? b : 0;
        Field3.ItemsSource = withNone;
        Field3.SelectedIndex = keep[2] is >= 0 and var c3 && c3 < withNone.Count ? c3 : 0;
    }

    private void OnHeaderChanged(object? sender, RoutedEventArgs e) { if (Field1 != null) FillFields(); }

    private void OnSeparatorChanged(object? sender, RoutedEventArgs e) { }

    private void OnOtherTyped(object? sender, TextChangedEventArgs e) { if ((OtherBox.Text ?? "").Length > 0) OtherOption.IsChecked = true; }

    internal SortOptions Chosen
    {
        get
        {
            var keys = new List<SortKey>();
            void Key(ComboBox field, ComboBox type, ComboBox order, bool optional)
            {
                var index = field.SelectedIndex - (optional ? 1 : 0);
                if (index < 0) return;
                keys.Add(new SortKey(index, (SortType)Math.Max(0, type.SelectedIndex), order.SelectedIndex == 1));
            }
            Key(Field1, Type1, Order1, optional: false);
            Key(Field2, Type2, Order2, optional: true);
            Key(Field3, Type3, Order3, optional: true);
            var separator = CommasOption.IsChecked == true ? ',' : OtherOption.IsChecked == true && (OtherBox.Text ?? "").Length > 0 ? OtherBox.Text![0] : '\t';
            return new SortOptions { Keys = keys, CaseSensitive = CaseBox.IsChecked == true, HeaderRow = HeaderBox.IsChecked == true, Separator = separator };
        }
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    /// <summary>One key on the text screen: which field, how, which way; and the header row.</summary>
    private static async Task<SortOptions?> ShowTextAsync(ITextScreenHost host, bool table, int fields)
    {
        var box = new TextDialog("Sort", 58, 13);
        box.Add(new TextLabel(table ? "Sort by _column:" : "Sort by _field (0 = paragraph):") { Column = 2, Row = 1 });
        var field = box.Add(new TextField(table ? "1" : "0") { Column = 36, Row = 1, Width = 4 });
        var type = box.Add(new TextRadioGroup(Types.Select(t => "_" + t).ToList(), 0) { Column = 2, Row = 3, Across = true });
        var order = box.Add(new TextRadioGroup(new[] { "_Ascending", "D_escending" }, 0) { Column = 2, Row = 5, Across = true });
        var header = box.Add(new TextCheck("_Header row", false) { Column = 2, Row = 7 });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        var at = int.TryParse(field.Text, out var n) ? n : 0;
        var index = table ? Math.Clamp(at - 1, 0, Math.Max(0, fields - 1)) : Math.Clamp(at, 0, fields);
        return new SortOptions { Keys = new[] { new SortKey(index, (SortType)type.Selected, order.Selected == 1) }, HeaderRow = header.IsChecked };
    }
}

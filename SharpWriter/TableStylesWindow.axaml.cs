using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>The table style chosen (null for none) and which of its parts show.</summary>
public sealed record TableStyleChoice(string? StyleName, TableLook Look);

/// <summary>
/// Table ▸ Table Styles (Phase 61.2), as Word's Table Design gallery and its
/// Table Style Options: the gallery's styles (and the document's own), a
/// preview of a small table in the one chosen, and Header Row, Total Row,
/// Banded Rows, First Column, Last Column and Banded Columns. Clear takes the
/// style away, as Word's Clear does.
/// </summary>
public partial class TableStylesWindow : DialogWindowBase
{
    private IReadOnlyList<TableStyleDefinition> _styles = Array.Empty<TableStyleDefinition>();
    private bool _filling;

    public TableStylesWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<TableStyleChoice?> ShowAsync(Window owner, string? current, TableLook look, IReadOnlyList<TableStyleDefinition> own)
    {
        var styles = own.Where(s => TableStyles.Find(s.Name) == null).Concat(TableStyles.Gallery).ToList();
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, styles, current, look);
        var dialog = new TableStylesWindow { _styles = styles, _filling = true };
        dialog.StyleList.ItemsSource = styles.Select(s => s.Name).ToList();
        dialog.StyleList.SelectedIndex = Math.Max(0, styles.ToList().FindIndex(s => current != null && TableStyles.Same(s.Name, current)));
        dialog.HeaderBox.IsChecked = look.HeaderRow;
        dialog.TotalBox.IsChecked = look.TotalRow;
        dialog.BandedRowsBox.IsChecked = look.BandedRows;
        dialog.FirstColumnBox.IsChecked = look.FirstColumn;
        dialog.LastColumnBox.IsChecked = look.LastColumn;
        dialog.BandedColumnsBox.IsChecked = look.BandedColumns;
        dialog._filling = false;
        dialog.Follow();
        dialog.StyleList.ScrollIntoView(dialog.StyleList.SelectedIndex);
        return dialog.ShowDialog<TableStyleChoice?>(owner);
    }

    internal TableLook Look => new()
    {
        HeaderRow = HeaderBox.IsChecked == true,
        TotalRow = TotalBox.IsChecked == true,
        BandedRows = BandedRowsBox.IsChecked == true,
        FirstColumn = FirstColumnBox.IsChecked == true,
        LastColumn = LastColumnBox.IsChecked == true,
        BandedColumns = BandedColumnsBox.IsChecked == true,
    };

    private TableStyleDefinition? Chosen => StyleList.SelectedIndex >= 0 && StyleList.SelectedIndex < _styles.Count ? _styles[StyleList.SelectedIndex] : null;

    private void OnStyleChanged(object? sender, SelectionChangedEventArgs e) => Follow();

    private void OnLookChanged(object? sender, RoutedEventArgs e) => Follow();

    private void Follow()
    {
        if (_filling || Preview == null) return;
        Preview.Style = Chosen;
        Preview.Look = Look;
        Preview.InvalidateVisual();
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(new TableStyleChoice(Chosen?.Name, Look));

    private void OnClear(object? sender, RoutedEventArgs e) => Close(new TableStyleChoice(null, Look));

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<TableStyleChoice?> ShowTextAsync(ITextScreenHost host, IReadOnlyList<TableStyleDefinition> styles, string? current, TableLook look)
    {
        var box = new TextDialog("Table Styles", 60, 20);
        box.Add(new TextLabel("_Styles:") { Column = 2, Row = 1 });
        var list = box.Add(new TextList(styles.Select(s => s.Name).ToList(), Math.Max(0, styles.ToList().FindIndex(s => current != null && TableStyles.Same(s.Name, current))))
            { Column = 2, Row = 2, Width = 34, Height = 12 });
        var header = box.Add(new TextCheck("_Header Row", look.HeaderRow) { Column = 39, Row = 2 });
        var total = box.Add(new TextCheck("_Total Row", look.TotalRow) { Column = 39, Row = 3 });
        var bands = box.Add(new TextCheck("_Banded Rows", look.BandedRows) { Column = 39, Row = 4 });
        var first = box.Add(new TextCheck("_First Column", look.FirstColumn) { Column = 39, Row = 6 });
        var last = box.Add(new TextCheck("_Last Column", look.LastColumn) { Column = 39, Row = 7 });
        var columns = box.Add(new TextCheck("Banded Col_umns", look.BandedColumns) { Column = 39, Row = 8 });
        box.Buttons(("OK", "ok", true, false), ("Clear", "clear", false, false), ("Cancel", "cancel", false, true));
        var pressed = await host.ShowTextDialogAsync(box);
        if (pressed is not ("ok" or "clear")) return null;
        var chosen = new TableLook { HeaderRow = header.IsChecked, TotalRow = total.IsChecked, BandedRows = bands.IsChecked, FirstColumn = first.IsChecked, LastColumn = last.IsChecked, BandedColumns = columns.IsChecked };
        return new TableStyleChoice(pressed == "clear" ? null : styles[Math.Clamp(list.Selected, 0, styles.Count - 1)].Name, chosen);
    }
}

/// <summary>A small table, five by five, drawn in a style with its look options, as Word's gallery shows one.</summary>
public sealed class TableStylePreview : Control
{
    public TableStyleDefinition? Style { get; set; }
    public TableLook Look { get; set; } = TableLook.Default;

    private static readonly string[] Words = { "", "Jan", "Feb", "Mar", "Total", "East", "7", "7", "5", "19", "West", "6", "4", "7", "17", "South", "8", "7", "9", "24", "Total", "21", "18", "21", "60" };

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        const int rows = 5, columns = 5;
        var cellW = Bounds.Width / columns;
        var cellH = Bounds.Height / rows;
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < columns; c++)
            {
                var bounds = new Rect(c * cellW, r * cellH, cellW, cellH);
                var cell = new TableCellRef { Row = r, Column = c };
                var look = Style == null ? CellLook.Plain with { Top = new StyleBorder(0.5, "#000000"), Left = new StyleBorder(0.5, "#000000"), Bottom = new StyleBorder(0.5, "#000000"), Right = new StyleBorder(0.5, "#000000") }
                                         : TableStyles.LookOf(Style, Look, rows, columns, cell);
                if (look.Fill is { } fill) context.FillRectangle(new SolidColorBrush(Color.Parse(fill)), bounds);
                void Edge(StyleBorder b, Point a, Point z)
                {
                    if (b.Shown) context.DrawLine(new Pen(new SolidColorBrush(Color.Parse(b.Colour)), Math.Max(1, b.Width * 1.33)), a, z);
                }
                Edge(look.Top, bounds.TopLeft, bounds.TopRight);
                Edge(look.Bottom, bounds.BottomLeft, bounds.BottomRight);
                Edge(look.Left, bounds.TopLeft, bounds.BottomLeft);
                Edge(look.Right, bounds.TopRight, bounds.BottomRight);
                var text = new FormattedText(Words[r * columns + c], CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI", look.Italic == true ? FontStyle.Italic : FontStyle.Normal, look.Bold == true ? FontWeight.Bold : FontWeight.Normal),
                    11, new SolidColorBrush(look.Colour is { } colour ? Color.Parse(colour) : Colors.Black));
                context.DrawText(text, new Point(bounds.X + 4, bounds.Y + (cellH - text.Height) / 2));
            }
    }
}

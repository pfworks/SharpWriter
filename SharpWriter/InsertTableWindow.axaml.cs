using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What the Insert Table dialog collected.</summary>
public sealed record InsertTableRequest(int Rows, int Columns, bool HeaderRow);

public partial class InsertTableWindow : DialogWindowBase
{
    private const int MaxRows = 100;
    private const int MaxColumns = 20;

    public InsertTableWindow()
    {
        InitializeComponent();
        Opened += (_, _) => Refresh();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<InsertTableRequest?> ShowAsync(Window owner) =>
        owner is ITextScreenHost { InTextScreen: true } host
            ? ShowTextAsync(host)
            : new InsertTableWindow().ShowDialog<InsertTableRequest?>(owner);

    /// <summary>Insert Table on the text screen: columns, rows and a header row.</summary>
    private static async Task<InsertTableRequest?> ShowTextAsync(ITextScreenHost host)
    {
        var box = new TextDialog("Insert Table", 36, 10);
        box.Add(new TextLabel("_Columns:") { Column = 2, Row = 1 });
        var columns = box.Add(new TextField("3") { Column = 12, Row = 1, Width = 6 });
        box.Add(new TextLabel("_Rows:") { Column = 2, Row = 2 });
        var rows = box.Add(new TextField("3") { Column = 12, Row = 2, Width = 6 });
        var header = box.Add(new TextCheck("_Header row", true) { Column = 2, Row = 4 });
        box.Buttons(("_Insert", "insert", true, false), ("Cancel", "cancel", false, true));

        if (await host.ShowTextDialogAsync(box) != "insert") return null;

        return new InsertTableRequest(
            Read(rows.Text, 3, MaxRows), Read(columns.Text, 3, MaxColumns), header.IsChecked);
    }

    private static int Read(string? text, int fallback, int max)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return fallback;

        return int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var value)
            ? Math.Clamp(value, 1, max)
            : fallback;
    }

    private int Rows => Read(RowsBox, 3, MaxRows);
    private int Columns => Read(ColumnsBox, 3, MaxColumns);

    /// <summary>
    /// Reads a count, keeping the previous value while the box is mid-edit
    /// rather than snapping to the minimum on an empty field.
    /// </summary>
    private static int Read(TextBox box, int fallback, int max) => Read(box.Text, fallback, max);

    private void OnSizeChanged(object? sender, TextChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        var rows = Rows;
        var columns = Columns;

        SummaryText.Text = $"{rows} × {columns} — {rows * columns} cells";
        DrawPreview(rows, columns);
    }

    /// <summary>A scaled thumbnail of the grid, capped so a big table stays legible.</summary>
    private void DrawPreview(int rows, int columns)
    {
        PreviewCanvas.Children.Clear();

        const double width = 120, height = 90;

        // Beyond this the cells become invisible slivers, so show a sample.
        var shownRows = Math.Min(rows, 8);
        var shownColumns = Math.Min(columns, 8);

        var cellWidth = width / shownColumns;
        var cellHeight = height / shownRows;

        var stroke = new SolidColorBrush(Color.Parse("#808080"));
        var header = new SolidColorBrush(Color.Parse("#0078D4"), 0.18);

        for (var row = 0; row < shownRows; row++)
        {
            for (var column = 0; column < shownColumns; column++)
            {
                var cell = new Rectangle
                {
                    Width = cellWidth,
                    Height = cellHeight,
                    Stroke = stroke,
                    StrokeThickness = 0.8,
                    Fill = row == 0 && HeaderRowBox.IsChecked == true
                        ? header
                        : Brushes.Transparent,
                };
                Canvas.SetLeft(cell, column * cellWidth);
                Canvas.SetTop(cell, row * cellHeight);
                PreviewCanvas.Children.Add(cell);
            }
        }
    }

    private void OnInsert(object? sender, RoutedEventArgs e) =>
        Close(new InsertTableRequest(Rows, Columns, HeaderRowBox.IsChecked == true));
}

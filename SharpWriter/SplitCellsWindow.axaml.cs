using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What the Split Cells dialog collected.</summary>
public sealed record SplitCellsRequest(int Rows, int Columns);

/// <summary>
/// Rows × columns to split a cell into. Opens on the merge's own shape when
/// the cell is merged, so OK simply unmerges it, and on two columns otherwise,
/// as Word does.
/// </summary>
public partial class SplitCellsWindow : DialogWindowBase
{
    private TableCellRef _cell = new();
    private Func<int, int, bool> _canSplit = (_, _) => true;

    public SplitCellsWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<SplitCellsRequest?> ShowAsync(
        Window owner, TableCellRef cell, Func<int, int, bool> canSplit)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, cell, canSplit);

        var dialog = new SplitCellsWindow();
        dialog.Load(cell, canSplit);
        return dialog.ShowDialog<SplitCellsRequest?>(owner);
    }

    /// <summary>
    /// Split Cells on the text screen: the same defaults, the same rule, and
    /// the same explanation when a request breaks it — Split stays disabled
    /// until the request is one that can be done.
    /// </summary>
    private static async Task<SplitCellsRequest?> ShowTextAsync(
        ITextScreenHost host, TableCellRef cell, Func<int, int, bool> canSplit)
    {
        var box = new TextDialog("Split Cells", 52, 10);
        box.Add(new TextLabel("_Columns:") { Column = 2, Row = 1 });
        var columns = box.Add(new TextField((cell.IsMerged ? cell.ColumnSpan : 2).ToString(CultureInfo.CurrentCulture))
            { Column = 12, Row = 1, Width = 6 });
        box.Add(new TextLabel("_Rows:") { Column = 2, Row = 2 });
        var rows = box.Add(new TextField((cell.IsMerged ? cell.RowSpan : 1).ToString(CultureInfo.CurrentCulture))
            { Column = 12, Row = 2, Width = 6 });
        var summary = box.Add(TextLabel.Literal("", 2, 4));
        var buttons = box.Buttons(("_Split", "split", true, false), ("Cancel", "cancel", false, true));

        int Count(TextField field, int max) =>
            int.TryParse(field.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var v)
                ? Math.Clamp(v, 0, max) : 0;

        void Refresh()
        {
            var r = Count(rows, TableOperations.MaxRows);
            var c = Count(columns, TableOperations.MaxColumns);
            var valid = r > 0 && c > 0 && canSplit(r, c);
            buttons[0].Enabled = valid;
            summary.Text = valid ? $"{r} × {c} — {r * c} cells" : WhyNot(cell, r, c);
        }

        rows.TextChanged += _ => Refresh();
        columns.TextChanged += _ => Refresh();
        Refresh();

        if (await host.ShowTextDialogAsync(box) != "split") return null;
        return new SplitCellsRequest(Count(rows, TableOperations.MaxRows), Count(columns, TableOperations.MaxColumns));
    }

    private void Load(TableCellRef cell, Func<int, int, bool> canSplit)
    {
        _cell = cell;
        _canSplit = canSplit;

        ColumnsBox.Text = (cell.IsMerged ? cell.ColumnSpan : 2).ToString(CultureInfo.CurrentCulture);
        RowsBox.Text = (cell.IsMerged ? cell.RowSpan : 1).ToString(CultureInfo.CurrentCulture);

        // TextChanged is not raised until the window is shown, so draw now.
        Refresh();
        Opened += (_, _) => ColumnsBox.Focus();
    }

    private int Rows => Read(RowsBox, TableOperations.MaxRows);
    private int Columns => Read(ColumnsBox, TableOperations.MaxColumns);

    /// <summary>A count, or 0 while the box holds nothing usable.</summary>
    private static int Read(TextBox box, int max) =>
        int.TryParse(box.Text?.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var value)
            ? Math.Clamp(value, 0, max)
            : 0;

    private void OnSizeChanged(object? sender, TextChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        var rows = Rows;
        var columns = Columns;
        var valid = rows > 0 && columns > 0 && _canSplit(rows, columns);

        SplitButton.IsEnabled = valid;
        SummaryText.Text = valid
            ? $"{rows} × {columns} — {rows * columns} cells"
            : WhyNot(rows, columns);

        DrawPreview(valid ? rows : 1, valid ? columns : 1);
    }

    private string WhyNot(int rows, int columns) => WhyNot(_cell, rows, columns);

    /// <summary>Says which rule a request breaks, so the user is not left guessing.</summary>
    private static string WhyNot(TableCellRef cell, int rows, int columns)
    {
        if (rows <= 0 || columns <= 0) return "Enter a number of rows and columns";
        if (rows * columns == 1) return "That would leave the cell as it is";

        static bool Divides(int span, int count) => span % count == 0 || count % span == 0;

        if (!Divides(cell.RowSpan, rows))
            return $"A cell {cell.RowSpan} rows tall cannot be split into {rows} rows";
        if (!Divides(cell.ColumnSpan, columns))
            return $"A cell {cell.ColumnSpan} columns wide cannot be split into {columns} columns";

        return $"The table would grow past {TableOperations.MaxRows} rows " +
               $"or {TableOperations.MaxColumns} columns";
    }

    /// <summary>The cell, divided as it will be.</summary>
    private void DrawPreview(int rows, int columns)
    {
        PreviewCanvas.Children.Clear();

        const double width = 120, height = 90;

        var shownRows = Math.Min(rows, 8);
        var shownColumns = Math.Min(columns, 8);

        var cellWidth = width / shownColumns;
        var cellHeight = height / shownRows;

        var stroke = new SolidColorBrush(Color.Parse("#808080"));
        var first = new SolidColorBrush(Color.Parse("#0078D4"), 0.18);

        for (var row = 0; row < shownRows; row++)
        {
            for (var column = 0; column < shownColumns; column++)
            {
                // The first part keeps the cell's text, so mark it.
                var part = new Rectangle
                {
                    Width = cellWidth,
                    Height = cellHeight,
                    Stroke = stroke,
                    StrokeThickness = 0.8,
                    Fill = row == 0 && column == 0 ? first : Brushes.Transparent,
                };
                Canvas.SetLeft(part, column * cellWidth);
                Canvas.SetTop(part, row * cellHeight);
                PreviewCanvas.Children.Add(part);
            }
        }
    }

    private void OnBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        OnSplit(sender, e);
        e.Handled = true;
    }

    private void OnSplit(object? sender, RoutedEventArgs e)
    {
        if (!SplitButton.IsEnabled) return;
        Close(new SplitCellsRequest(Rows, Columns));
    }
}

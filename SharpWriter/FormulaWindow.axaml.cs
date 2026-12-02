using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>The formula asked for and its number picture ("" for Word's general format).</summary>
public sealed record FormulaChoice(string Formula, string Picture);

/// <summary>
/// Table ▸ Formula (Phase 61.3), as Word's: Formula (its guess first,
/// =SUM(ABOVE) under numbers, =SUM(LEFT) beside them), Number format (Word's
/// list, or none), Paste function (Word's eighteen, put in at the end of the
/// formula with its brackets); and, as Word's dialog does not, what it will show.
/// </summary>
public partial class FormulaWindow : DialogWindowBase
{
    private TableFormulas.Grid _grid = TableFormulas.Grid.None;

    public FormulaWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<FormulaChoice?> ShowAsync(Window owner, TableFormulas.Grid grid)
    {
        var guess = TableFormulas.Guess(grid);
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, guess);
        var dialog = new FormulaWindow { _grid = grid };
        dialog.FormulaBox.Text = guess;
        dialog.PictureBox.ItemsSource = TableFormulas.Pictures.Prepend("").ToList();
        dialog.PictureBox.SelectedIndex = 0;
        dialog.FunctionBox.ItemsSource = TableFormulas.Functions;
        dialog.Follow();
        dialog.Opened += (_, _) => { dialog.FormulaBox.Focus(); dialog.FormulaBox.CaretIndex = dialog.FormulaBox.Text?.Length ?? 0; };
        return dialog.ShowDialog<FormulaChoice?>(owner);
    }

    private string Picture => PictureBox.SelectedItem as string ?? "";

    private void OnFormulaChanged(object? sender, TextChangedEventArgs e) => Follow();

    private void OnPictureChanged(object? sender, SelectionChangedEventArgs e) => Follow();

    /// <summary>Paste function: the function and its brackets after the formula, the caret between them, as Word puts it.</summary>
    private void OnFunctionChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (FunctionBox?.SelectedItem is not string name || FormulaBox == null) return;
        var text = FormulaBox.Text ?? "";
        if (!text.StartsWith('=')) text = "=" + text;
        FormulaBox.Text = text + name + "()";
        FormulaBox.CaretIndex = FormulaBox.Text.Length - 1;
        FunctionBox.SelectedIndex = -1;
        FormulaBox.Focus();
    }

    private void Follow()
    {
        if (ResultText == null || FormulaBox == null) return;
        var formula = (FormulaBox.Text ?? "").Trim();
        ResultText.Text = formula.TrimStart('=').Length == 0 ? "" : "Shows: " + TableFormulas.Evaluate(formula, Picture, _grid);
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        var formula = (FormulaBox.Text ?? "").Trim();
        if (formula.TrimStart('=').Length == 0) { ResultText.Text = "A formula starts with = and says what to work out: =SUM(ABOVE), =B2*C2."; return; }
        Close(new FormulaChoice(formula, Picture));
    }

    private static async Task<FormulaChoice?> ShowTextAsync(ITextScreenHost host, string guess)
    {
        var box = new TextDialog("Formula", 50, 9);
        box.Add(new TextLabel("_Formula:") { Column = 2, Row = 1 });
        var formula = box.Add(new TextField(guess) { Column = 4, Row = 2, Width = 42 });
        box.Add(new TextLabel("_Number format:") { Column = 2, Row = 4 });
        var picture = box.Add(new TextField("") { Column = 18, Row = 4, Width = 28 });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok" || formula.Text.Trim().TrimStart('=').Length == 0) return null;
        return new FormulaChoice(formula.Text.Trim(), picture.Text.Trim());
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Tools ▸ Dice Roller: any roll 5e or DCC calls for — a typed expression,
/// a die from d2 to d100 with DCC's d3, d5, d7, d14, d16, d24 and d30 among
/// them, advantage and disadvantage, an ability score, a step along DCC's dice
/// chain — with each die shown and the rolls so far. Insert puts the result
/// in the text and leaves the roller open, as the symbol picker does.
/// </summary>
public partial class DiceWindow : DialogWindowBase
{
    /// <summary>The rolls made this session, latest first, from here and from the text.</summary>
    public static readonly List<DiceResult> History = new();

    /// <summary>How many rolls the history keeps.</summary>
    public const int HistoryLength = 50;

    private Action<string>? _insert;
    private DiceResult? _last;

    public DiceWindow()
    {
        InitializeComponent();
        foreach (var sides in Dice.Offered)
        {
            var button = new Button { Content = sides == 100 ? "d100" : "d" + sides.ToString(CultureInfo.InvariantCulture), Tag = sides, MinWidth = 52 };
            if (Dice.Chain.Contains(sides) && sides is 3 or 5 or 7 or 14 or 16 or 24 or 30)
                ToolTip.SetTip(button, "One of DCC's dice");
            button.Click += OnDie;
            DiceButtons.Children.Add(button);
        }
        ShowHistory();
    }

    protected override void CancelDialog() => Close();

    /// <summary>A roll made: kept in the history, latest first.</summary>
    public static void Remember(DiceResult result)
    {
        History.Insert(0, result);
        if (History.Count > HistoryLength) History.RemoveRange(HistoryLength, History.Count - HistoryLength);
    }

    /// <summary>Opens the roller; <paramref name="insert"/> puts text in at the caret.</summary>
    public static Task ShowAsync(Window owner, Action<string> insert)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, insert);

        var dialog = new DiceWindow { _insert = insert };
        if (History.Count > 0) dialog.ExpressionBox.Text = History[0].Expression;
        dialog.Opened += (_, _) => { dialog.ExpressionBox.Focus(); dialog.ExpressionBox.SelectAll(); };
        return dialog.ShowDialog(owner);
    }

    /// <summary>Rolls an expression and shows it; false, with the reason shown, when it is not a roll.</summary>
    public bool Roll(string expression)
    {
        var (result, error) = Dice.Roll(expression);
        if (result == null)
        {
            TotalText.Text = "–";
            RolledText.Text = "";
            BreakdownText.Text = "";
            NoteText.Text = error;
            return false;
        }

        _last = result;
        Remember(result);
        ExpressionBox.Text = result.Expression;
        TotalText.Text = result.Total.ToString(CultureInfo.InvariantCulture);
        RolledText.Text = result.Expression;
        BreakdownText.Text = result.Breakdown;
        NoteText.Text = Note(result);
        InsertButton.IsEnabled = true;
        ShowHistory();
        return true;
    }

    /// <summary>A natural 20 or 1, and what the roll could have come to.</summary>
    public static string Note(DiceResult result)
    {
        var (least, most) = Dice.Range(result.Terms.Select(t => t.Term).ToList());
        var range = least == most ? "" : $"From {least} to {most}.";
        return result.Natural is { } natural ? natural + " " + range : range;
    }

    private void ShowHistory() => HistoryList.ItemsSource = History.Select(r => r.Described).ToList();

    private void OnRoll(object? sender, RoutedEventArgs e) => Roll(ExpressionBox.Text ?? "");

    private void OnExpressionKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Roll(ExpressionBox.Text ?? "");
        e.Handled = true;
    }

    /// <summary>A die's button: that many of it, plus the modifier, rolled.</summary>
    private void OnDie(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int sides }) return;
        var count = (int)(CountBox.Value ?? 1);
        var plus = (int)(PlusBox.Value ?? 0);
        Roll($"{(count == 1 ? "" : count.ToString(CultureInfo.InvariantCulture))}d{sides}{Modifier(plus)}");
    }

    private static string Modifier(int plus) => plus switch { > 0 => "+" + plus, < 0 => plus.ToString(CultureInfo.InvariantCulture), _ => "" };

    private void OnAdvantage(object? sender, RoutedEventArgs e) => Roll("adv" + Modifier((int)(PlusBox.Value ?? 0)));

    private void OnDisadvantage(object? sender, RoutedEventArgs e) => Roll("dis" + Modifier((int)(PlusBox.Value ?? 0)));

    private void OnAbility(object? sender, RoutedEventArgs e) => Roll("4d6dl1");

    private void OnChainDown(object? sender, RoutedEventArgs e) => Step(-1);

    private void OnChainUp(object? sender, RoutedEventArgs e) => Step(+1);

    /// <summary>The roll in the box, each die a step along the dice chain, rolled.</summary>
    private void Step(int steps)
    {
        var expression = (ExpressionBox.Text ?? "").Trim();
        if (expression.Length == 0) expression = "d20";
        if (Dice.Step(expression, steps) is { } stepped) Roll(stepped);
        else Roll(expression);   // says why it is not a roll
    }

    private void OnHistoryDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (HistoryList.SelectedIndex >= 0 && HistoryList.SelectedIndex < History.Count) Roll(History[HistoryList.SelectedIndex].Expression);
    }

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        if (_last != null) _insert?.Invoke(_last.ForText);
    }

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    /// <summary>A box: the roll typed, Roll showing what came up and staying open, Insert putting it in.</summary>
    private static async Task ShowTextAsync(ITextScreenHost host, Action<string> insert)
    {
        var box = new TextDialog("Dice Roller", 64, 15);
        box.Add(new TextLabel("_Roll:") { Column = 2, Row = 1 });
        var field = box.Add(new TextField(History.Count > 0 ? History[0].Expression : "d20") { Column = 9, Row = 1, Width = 30 });
        box.Add(TextLabel.Literal("2d6+1  d20  d%  4d6dl1  adv  dis  adv+5", 2, 3));
        box.Add(TextLabel.Literal("Dice d2-d100, DCC's d3 d5 d7 d14 d16 d24 d30 too.", 2, 4));
        var total = box.Add(TextLabel.Literal("", 2, 6));
        var breakdown = box.Add(TextLabel.Literal("", 2, 7));
        var note = box.Add(TextLabel.Literal("", 2, 8));
        DiceResult? last = null;

        box.Focus(field);
        box.Buttons(("_Roll", "roll", true, false), ("_Insert", "insert", false, false), ("Close", "close", false, true));
        box.OnButton = id =>
        {
            if (id == "roll")
            {
                var (result, error) = Dice.Roll(field.Text);
                if (result == null) { total.Text = ""; breakdown.Text = ""; note.Text = Fit(error ?? ""); return false; }
                last = result;
                Remember(result);
                field.Text = result.Expression;
                total.Text = Fit($"{result.Expression} = {result.Total.ToString(CultureInfo.InvariantCulture)}");
                breakdown.Text = Fit(result.Breakdown);
                note.Text = Fit(Note(result));
                return false;   // stays open for the next
            }
            return id != "insert" || last != null;
        };

        if (await host.ShowTextDialogAsync(box) == "insert" && last != null) insert(last.ForText);
    }

    /// <summary>A line cut to the box's width.</summary>
    private static string Fit(string text) => text.Length <= 58 ? text : text[..57] + "…";
}

using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SharpWriter.TextMode;

namespace SharpWriter;

public enum GoToTarget
{
    Line,
    Page,
}

public sealed record GoToRequest(GoToTarget Target, int Number);

/// <summary>Jump to a line or a page.</summary>
public partial class GoToWindow : DialogWindowBase
{
    private int _lineCount = 1;
    private int _pageCount = 1;

    public GoToWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<GoToRequest?> ShowAsync(
        Window owner, int lineCount, int pageCount, int currentLine)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, lineCount, pageCount, currentLine);

        var dialog = new GoToWindow();
        dialog.Load(lineCount, pageCount, currentLine);
        return dialog.ShowDialog<GoToRequest?>(owner);
    }

    /// <summary>Go To on the text screen: line or page, a number, the valid range shown.</summary>
    private static async Task<GoToRequest?> ShowTextAsync(
        ITextScreenHost host, int lineCount, int pageCount, int currentLine)
    {
        lineCount = Math.Max(1, lineCount);
        pageCount = Math.Max(1, pageCount);

        var box = new TextDialog("Go To", 40, 9);
        var target = box.Add(new TextRadioGroup(new[] { "_Line", "_Page" }) { Column = 2, Row = 1, Across = true });
        box.Add(new TextLabel("_Number:") { Column = 2, Row = 3 });
        var number = box.Add(new TextField(currentLine.ToString(CultureInfo.CurrentCulture)) { Column = 11, Row = 3, Width = 10 });
        var range = box.Add(TextLabel.Literal("", 23, 3));

        void ShowRange() => range.Text = $"1 to {(target.Selected == 1 ? pageCount : lineCount)}";
        target.SelectionChanged += _ => ShowRange();
        ShowRange();

        // Focus starts in the number, which is what gets typed.
        box.Focus(number);
        box.Buttons(("_Go", "go", true, false), ("Cancel", "cancel", false, true));

        // A number that will not parse keeps the dialog open and says so.
        box.OnButton = id =>
        {
            if (id != "go") return true;
            if (int.TryParse(number.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out _)) return true;
            range.Text = "Enter a number";
            return false;
        };

        if (await host.ShowTextDialogAsync(box) != "go") return null;

        var max = target.Selected == 1 ? pageCount : lineCount;
        int.TryParse(number.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var value);
        return new GoToRequest(target.Selected == 1 ? GoToTarget.Page : GoToTarget.Line, Math.Clamp(value, 1, max));
    }

    private void Load(int lineCount, int pageCount, int currentLine)
    {
        _lineCount = Math.Max(1, lineCount);
        _pageCount = Math.Max(1, pageCount);

        NumberBox.Text = currentLine.ToString(CultureInfo.CurrentCulture);
        UpdateRange();

        Opened += (_, _) =>
        {
            NumberBox.Focus();
            // Deferred: selecting inline lands before the text has settled.
            Dispatcher.UIThread.Post(() => NumberBox.SelectAll(), DispatcherPriority.Input);
        };
    }

    private bool ByPage => PageBox.IsChecked == true;

    private void OnTargetChanged(object? sender, RoutedEventArgs e)
    {
        NumberLabel.Text = ByPage ? "Page:" : "Line:";
        UpdateRange();
    }

    private void UpdateRange()
    {
        var max = ByPage ? _pageCount : _lineCount;
        RangeText.Text = $"1 to {max}";
    }

    private void OnNumberKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        OnGo(sender, e);
        e.Handled = true;
    }

    private void OnGo(object? sender, RoutedEventArgs e)
    {
        var max = ByPage ? _pageCount : _lineCount;

        if (!int.TryParse(NumberBox.Text?.Trim(), NumberStyles.Integer,
                          CultureInfo.CurrentCulture, out var number))
        {
            RangeText.Text = $"Enter a number between 1 and {max}";
            return;
        }

        Close(new GoToRequest(ByPage ? GoToTarget.Page : GoToTarget.Line,
                              Math.Clamp(number, 1, max)));
    }
}

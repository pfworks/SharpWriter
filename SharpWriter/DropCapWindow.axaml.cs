using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What the Drop Cap dialog chose: a drop cap, or none (<see cref="Cap"/> null).</summary>
public sealed record DropCapChoice(DropCap? Cap);

/// <summary>
/// Insert ▸ Drop Capital, as Word's Drop Cap: none, dropped or in the margin,
/// its font (the paragraph's to begin with), how many lines it drops, and its
/// distance from the text.
/// </summary>
public partial class DropCapWindow : DialogWindowBase
{
    private string _paragraphFont = "";

    public DropCapWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<DropCapChoice?> ShowAsync(Window owner, DropCap? current, string paragraphFont, IEnumerable<string> fonts)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, current);

        var dialog = new DropCapWindow { _paragraphFont = paragraphFont };
        var offered = new[] { paragraphFont }.Concat(fonts).Distinct().ToList();
        dialog.FontBox.ItemsSource = offered;
        dialog.FontBox.SelectedItem = current?.Font is { } font && offered.Contains(font) ? font : paragraphFont;
        dialog.LinesBox.Value = current?.Lines ?? 3;
        dialog.DistanceBox.Text = Measurement.Inches(current?.Distance ?? 0);
        (current?.Kind switch { DropCapKind.InMargin => dialog.MarginOption, DropCapKind.Dropped => dialog.DroppedOption, _ => current == null ? dialog.NoneOption : dialog.DroppedOption }).IsChecked = true;
        dialog.OnChanged(null, new RoutedEventArgs());
        return dialog.ShowDialog<DropCapChoice?>(owner);
    }

    /// <summary>The options only mean something with a drop cap.</summary>
    private void OnChanged(object? sender, RoutedEventArgs e)
    {
        var any = NoneOption.IsChecked != true;
        FontBox.IsEnabled = LinesBox.IsEnabled = DistanceBox.IsEnabled = any;
    }

    internal DropCapChoice Chosen
    {
        get
        {
            if (NoneOption.IsChecked == true) return new DropCapChoice(null);
            var font = FontBox.SelectedItem as string;
            return new DropCapChoice(new DropCap(
                MarginOption.IsChecked == true ? DropCapKind.InMargin : DropCapKind.Dropped,
                Math.Clamp((int)Math.Round(LinesBox.Value ?? 3), 1, DropCap.MaximumLines),
                Math.Max(0, Measurement.Parse(DistanceBox.Text) ?? 0),
                string.IsNullOrEmpty(font) || font == _paragraphFont ? null : font));
        }
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<DropCapChoice?> ShowTextAsync(ITextScreenHost host, DropCap? current)
    {
        var box = new TextDialog("Drop Cap", 50, 11);
        box.Add(TextLabel.Literal("Position", 2, 1, bright: true));
        var position = box.Add(new TextRadioGroup(new[] { "_None", "_Dropped", "In _margin" },
            current == null ? 0 : current.Kind == DropCapKind.InMargin ? 2 : 1) { Column = 2, Row = 2, Across = true });
        box.Add(new TextLabel("_Lines to drop:") { Column = 2, Row = 4 });
        var lines = box.Add(new TextField((current?.Lines ?? 3).ToString()) { Column = 22, Row = 4, Width = 4 });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        if (position.Selected == 0) return new DropCapChoice(null);
        var count = int.TryParse(lines.Text, out var n) ? Math.Clamp(n, 1, DropCap.MaximumLines) : 3;
        return new DropCapChoice(new DropCap(position.Selected == 2 ? DropCapKind.InMargin : DropCapKind.Dropped, count, current?.Distance ?? 0, current?.Font));
    }
}

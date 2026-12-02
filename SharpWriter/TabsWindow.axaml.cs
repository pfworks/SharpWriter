using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Format ▸ Paragraph ▸ Tabs: a paragraph's tab stops, as Word's dialog has
/// them. Type a place, choose how the text lines up there and what fills the
/// space, and Set it; pick one from the list to change or Clear it. OK gives
/// back the stops, which go on every paragraph the selection touches.
/// </summary>
public partial class TabsWindow : DialogWindowBase
{
    private TabStops _stops = TabStops.None;
    private bool _loading;

    public TabsWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The stops chosen, or null for Cancel.</summary>
    public static Task<TabStops?> ShowAsync(Window owner, TabStops? stops)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, stops ?? TabStops.None);

        var dialog = new TabsWindow();
        dialog.Load(stops ?? TabStops.None);
        return dialog.ShowDialog<TabStops?>(owner);
    }

    /// <summary>A stop as the list shows it: "1.5\"  Right, dots".</summary>
    internal static string Describe(TabStop stop) =>
        $"{Measurement.Inches(stop.Position)}  {Ruler.KindName(stop.Alignment)}{(stop.Leader == TabLeader.None ? "" : ", " + stop.Leader.ToString().ToLowerInvariant())}";

    private void Load(TabStops stops)
    {
        _stops = stops;
        Show();
        Opened += (_, _) => PositionBox.Focus();
    }

    private void Show(TabStop? select = null)
    {
        _loading = true;
        StopList.ItemsSource = _stops.Select(Describe).ToList();
        StopList.SelectedIndex = select == null ? -1 : _stops.ToList().FindIndex(s => s == select);
        _loading = false;
        Buttons();
    }

    private void Buttons()
    {
        var typed = Measurement.Parse(PositionBox.Text);
        SetButton.IsEnabled = typed is >= 0 and < 1584;   // within 22 inches, Word's own limit
        ClearButton.IsEnabled = typed is { } at && _stops.At(at) != null;
        ClearAllButton.IsEnabled = _stops.Count > 0;
    }

    private TabAlignment ChosenAlignment =>
        CenterBox.IsChecked == true ? TabAlignment.Center
        : RightBox.IsChecked == true ? TabAlignment.Right
        : DecimalBox.IsChecked == true ? TabAlignment.Decimal
        : TabAlignment.Left;

    private TabLeader ChosenLeader =>
        DotsBox.IsChecked == true ? TabLeader.Dots
        : DashesBox.IsChecked == true ? TabLeader.Dashes
        : LineBox.IsChecked == true ? TabLeader.Line
        : TabLeader.None;

    private void OnPositionTyped(object? sender, TextChangedEventArgs e) => Buttons();

    private void OnStopPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || StopList.SelectedIndex < 0 || StopList.SelectedIndex >= _stops.Count) return;
        var stop = _stops[StopList.SelectedIndex];
        PositionBox.Text = Measurement.Inches(stop.Position);
        LeftBox.IsChecked = stop.Alignment == TabAlignment.Left;
        CenterBox.IsChecked = stop.Alignment == TabAlignment.Center;
        RightBox.IsChecked = stop.Alignment == TabAlignment.Right;
        DecimalBox.IsChecked = stop.Alignment == TabAlignment.Decimal;
        NoLeaderBox.IsChecked = stop.Leader == TabLeader.None;
        DotsBox.IsChecked = stop.Leader == TabLeader.Dots;
        DashesBox.IsChecked = stop.Leader == TabLeader.Dashes;
        LineBox.IsChecked = stop.Leader == TabLeader.Line;
        Buttons();
    }

    /// <summary>Set: the stop typed, replacing any at its place. Kept until OK, so the dialog's Cancel undoes it.</summary>
    internal void OnSet(object? sender, RoutedEventArgs e)
    {
        if (Measurement.Parse(PositionBox.Text) is not { } at || at < 0) return;
        var stop = new TabStop(Math.Round(at * 20) / 20, ChosenAlignment, ChosenLeader);
        _stops = _stops.With(stop);
        Show(stop);
        PositionBox.Focus();
        PositionBox.SelectAll();
    }

    private void OnClear(object? sender, RoutedEventArgs e)
    {
        if (Measurement.Parse(PositionBox.Text) is not { } at) return;
        _stops = _stops.Without(at);
        PositionBox.Text = "";
        Show();
    }

    private void OnClearAll(object? sender, RoutedEventArgs e)
    {
        _stops = TabStops.None;
        Show();
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        // A place typed but not yet set is set by OK, as in Word.
        if (SetButton.IsEnabled && Measurement.Parse(PositionBox.Text) is { } at && _stops.At(at) == null) OnSet(sender, e);
        Close(_stops);
    }

    internal TabStops Current => _stops;

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<TabStops?> ShowTextAsync(ITextScreenHost host, TabStops start)
    {
        var stops = start;
        var box = new TextDialog("Tabs", 58, 16);

        box.Add(new TextLabel("_Position:") { Column = 2, Row = 1 });
        var position = box.Add(new TextField("") { Column = 13, Row = 1, Width = 12 });
        var list = box.Add(new TextList(stops.Select(Describe).ToList()) { Column = 2, Row = 3, Width = 26, Height = 7 });

        box.Add(TextLabel.Literal("Alignment", 31, 1, bright: true));
        var align = box.Add(new TextRadioGroup(new[] { "_Left", "_Centre", "_Right", "_Decimal" }, 0) { Column = 31, Row = 2 });
        box.Add(TextLabel.Literal("Leader", 45, 1, bright: true));
        var leader = box.Add(new TextRadioGroup(new[] { "_None", "Dots", "Dashes", "Line" }, 0) { Column = 45, Row = 2 });
        box.Add(TextLabel.Literal("Past the last stop: every half inch.", 2, 11));

        void Refresh() => list.Items = stops.Select(Describe).ToList();
        list.SelectionChanged += i =>
        {
            if (i < 0 || i >= stops.Count) return;
            position.Text = Measurement.Inches(stops[i].Position);
            align.Select((int)stops[i].Alignment);
            leader.Select((int)stops[i].Leader);
        };

        box.Buttons(("OK", "ok", true, false), ("_Set", "set", false, false), ("Cl_ear", "clear", false, false),
                    ("Clear _All", "all", false, false), ("Cancel", "cancel", false, true));
        box.OnButton = id =>
        {
            switch (id)
            {
                case "set" when Measurement.Parse(position.Text) is { } at && at >= 0:
                    stops = stops.With(new TabStop(Math.Round(at * 20) / 20, (TabAlignment)align.Selected, (TabLeader)leader.Selected));
                    Refresh();
                    return false;
                case "clear" when Measurement.Parse(position.Text) is { } at:
                    stops = stops.Without(at);
                    Refresh();
                    return false;
                case "all":
                    stops = TabStops.None;
                    Refresh();
                    return false;
                case "set" or "clear":
                    return false;
            }
            return true;
        };

        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        if (Measurement.Parse(position.Text) is { } typed && typed >= 0 && stops.At(typed) == null)
            stops = stops.With(new TabStop(Math.Round(typed * 20) / 20, (TabAlignment)align.Selected, (TabLeader)leader.Selected));
        return stops;
    }
}

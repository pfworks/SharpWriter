using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Tools ▸ Hyphenation (Phase 55), as Word's Hyphenation options:
/// automatically hyphenate the document, words in capitals or not, the
/// hyphenation zone (Word's quarter inch), and a limit on hyphens in a row.
/// </summary>
public partial class HyphenationWindow : DialogWindowBase
{
    private static readonly string[] Limits = { "No limit", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10" };

    private HyphenationSettings _shown = HyphenationSettings.Default;

    public HyphenationWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<HyphenationSettings?> ShowAsync(Window owner, HyphenationSettings current)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, current);
        var dialog = new HyphenationWindow { _shown = current };
        dialog.AutoBox.IsChecked = current.Automatic;
        dialog.CapsBox.IsChecked = current.Caps;
        dialog.ZoneBox.Text = Measurement.Inches(current.Zone);
        var limits = current.ConsecutiveLimit is > 10 and var odd ? Limits.Append(odd.ToString(CultureInfo.InvariantCulture)).ToArray() : Limits;
        dialog.LimitBox.ItemsSource = limits;
        dialog.LimitBox.SelectedIndex = current.ConsecutiveLimit == 0 ? 0 : Array.IndexOf(limits, current.ConsecutiveLimit.ToString(CultureInfo.InvariantCulture));
        return dialog.ShowDialog<HyphenationSettings?>(owner);
    }

    internal HyphenationSettings Chosen => new HyphenationSettings
    {
        Automatic = AutoBox.IsChecked == true,
        Caps = CapsBox.IsChecked == true,
        Zone = Measurement.Parse(ZoneBox.Text) is { } zone and >= 0 ? zone : _shown.Zone,
        ConsecutiveLimit = LimitBox.SelectedItem is string limit && int.TryParse(limit, out var n) ? n : 0,
    }.Sanitized();

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<HyphenationSettings?> ShowTextAsync(ITextScreenHost host, HyphenationSettings current)
    {
        var box = new TextDialog("Hyphenation", 52, 11);
        var auto = box.Add(new TextCheck("_Automatically hyphenate document", current.Automatic) { Column = 2, Row = 1 });
        var caps = box.Add(new TextCheck("Hyphenate words in _CAPS", current.Caps) { Column = 2, Row = 2 });
        box.Add(new TextLabel("Hyphenation _zone:") { Column = 2, Row = 4 });
        var zone = box.Add(new TextField(Measurement.Inches(current.Zone)) { Column = 24, Row = 4, Width = 10 });
        box.Add(new TextLabel("_Limit hyphens in a row (0 none):") { Column = 2, Row = 5 });
        var limit = box.Add(new TextField(current.ConsecutiveLimit.ToString(CultureInfo.InvariantCulture)) { Column = 38, Row = 5, Width = 4 });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        return new HyphenationSettings
        {
            Automatic = auto.IsChecked,
            Caps = caps.IsChecked,
            Zone = Measurement.Parse(zone.Text) is { } z and >= 0 ? z : current.Zone,
            ConsecutiveLimit = int.TryParse(limit.Text, out var n) ? n : current.ConsecutiveLimit,
        }.Sanitized();
    }
}

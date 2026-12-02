using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Insert ▸ Date and Time (Phase 52), as Word's: its list of formats, each
/// shown as the date would be, and Update automatically for a field rather
/// than the text. Beside Word's, which date: today, or when the document was
/// made or last saved (Word's CREATEDATE and SAVEDATE, which Word puts in from
/// its Field dialog).
/// </summary>
public partial class DateTimeWindow : DialogWindowBase
{
    private static readonly (DateFieldKind Kind, string Name)[] Kinds =
    {
        (DateFieldKind.Date, "Today"),
        (DateFieldKind.CreateDate, "When the document was created"),
        (DateFieldKind.SaveDate, "When it was last saved"),
    };

    /// <summary>The last choices, kept for the next time, as Word keeps them.</summary>
    private static int _lastFormat;
    private static bool _lastUpdate;

    private Func<DateFieldContent, string> _shown = f => DateFields.Shown(f, null);

    public DateTimeWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The date chosen, and whether as a field; null when cancelled. <paramref name="shown"/> says what a field would show in the document.</summary>
    public static Task<(DateFieldContent Field, bool AsField)?> ShowAsync(Window owner, Func<DateFieldContent, string> shown)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, shown);
        var dialog = new DateTimeWindow { _shown = shown };
        dialog.KindBox.ItemsSource = Kinds.Select(k => k.Name).ToList();
        dialog.KindBox.SelectedIndex = 0;
        dialog.UpdateBox.IsChecked = _lastUpdate;
        dialog.Fill();
        dialog.Opened += (_, _) => dialog.FormatList.Focus();
        return dialog.ShowDialog<(DateFieldContent, bool)?>(owner);
    }

    private DateFieldKind Kind => Kinds[Math.Max(0, KindBox.SelectedIndex)].Kind;

    /// <summary>Each format as the chosen date shows in it.</summary>
    private void Fill()
    {
        var keep = FormatList.SelectedIndex >= 0 ? FormatList.SelectedIndex : _lastFormat;
        FormatList.ItemsSource = DateFields.Formats.Select(p => _shown(new DateFieldContent(Kind, p))).ToList();
        FormatList.SelectedIndex = Math.Clamp(keep, 0, DateFields.Formats.Count - 1);
    }

    private void OnKindChanged(object? sender, SelectionChangedEventArgs e) { if (FormatList != null) Fill(); }

    private void OnFormatDoubleTapped(object? sender, TappedEventArgs e) => OnOk(sender, e);

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        _lastFormat = Math.Max(0, FormatList.SelectedIndex);
        _lastUpdate = UpdateBox.IsChecked == true;
        Close(((DateFieldContent, bool)?)(new DateFieldContent(Kind, DateFields.Formats[_lastFormat]), _lastUpdate));
    }

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<(DateFieldContent, bool)?> ShowTextAsync(ITextScreenHost host, Func<DateFieldContent, string> shown)
    {
        var box = new TextDialog("Date and Time", 50, 10 + DateFields.Formats.Count);
        var formats = box.Add(new TextRadioGroup(DateFields.Formats.Select(p => shown(new DateFieldContent(DateFieldKind.Date, p))).ToList(), _lastFormat) { Column = 2, Row = 1 });
        var update = box.Add(new TextCheck("_Update automatically", _lastUpdate) { Column = 2, Row = 2 + DateFields.Formats.Count });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        _lastFormat = Math.Clamp(formats.Selected, 0, DateFields.Formats.Count - 1);
        _lastUpdate = update.IsChecked;
        return (new DateFieldContent(DateFieldKind.Date, DateFields.Formats[_lastFormat]), _lastUpdate);
    }
}

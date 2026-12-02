using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Format ▸ Text: the Font dialog, superscript and subscript, small and all
// capitals, double underline, and Change Case.
public partial class MainWindow
{
    private async void OnFontDialog(object? sender, RoutedEventArgs e)
    {
        var shown = Editor.CurrentFormat;
        var chosen = await FontWindow.ShowAsync(this, shown, Editor, PickerFor);
        if (chosen == null || chosen == shown) return;

        Editor.ApplyCharacterFormat(run => Lettering.Apply(run, shown, chosen));
        SyncToolbarToCaret();
        SetStatus(Editor.HasSelection ? "Font changed" : "Font changed for new text");
        Editor.Focus();
    }

    private void OnSuperscript(object? sender, RoutedEventArgs e) =>
        ToggleCharacterAttribute(f => f.Position == VerticalPosition.Superscript,
                                 (f, on) => f.WithPosition(VerticalPosition.Superscript, on), "Superscript");

    private void OnSubscript(object? sender, RoutedEventArgs e) =>
        ToggleCharacterAttribute(f => f.Position == VerticalPosition.Subscript,
                                 (f, on) => f.WithPosition(VerticalPosition.Subscript, on), "Subscript");

    private void OnSmallCaps(object? sender, RoutedEventArgs e) =>
        ToggleCharacterAttribute(f => f.SmallCaps, (f, on) => f with { SmallCaps = on }, "Small caps");

    private void OnAllCaps(object? sender, RoutedEventArgs e) =>
        ToggleCharacterAttribute(f => f.AllCaps, (f, on) => f with { AllCaps = on }, "All caps");

    /// <summary>Ctrl+Shift+D, as in Word: a double underline, or none.</summary>
    private void OnDoubleUnderline(object? sender, RoutedEventArgs e) =>
        ToggleCharacterAttribute(f => f.Underline && f.UnderlineStyle == UnderlineStyle.Double,
                                 (f, on) => on ? f with { Underline = true, UnderlineStyle = UnderlineStyle.Double }
                                               : f with { Underline = false, UnderlineStyle = UnderlineStyle.Single },
                                 "Double underline");

    /// <summary>Ctrl+Shift+H, as in Word: hidden text, or not.</summary>
    private void OnHidden(object? sender, RoutedEventArgs e) =>
        ToggleCharacterAttribute(f => f.Hidden, (f, on) => f with { Hidden = on }, _showMarks ? "Hidden" : "Hidden (View ▸ Formatting Marks shows it)");

    private void OnChangeCase(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse<CaseChange>(tag, out var change)) return;
        SetStatus(Editor.ChangeCase(change) ? Lettering.Name(change) : "No letters to change: select some text, or put the caret in a word");
        SyncToolbarToCaret();
    }

    /// <summary>The lettering's toggles, on the toolbar and the menu, as they are at the caret.</summary>
    private void SyncLettering()
    {
        var super = Editor.SelectionHas(f => f.Position == VerticalPosition.Superscript);
        var sub = Editor.SelectionHas(f => f.Position == VerticalPosition.Subscript);
        BtnSuperscript.IsChecked = super;
        BtnSubscript.IsChecked = sub;

        static string Tick(bool on, string header) => (on ? "✓ " : "  ") + header;
        MenuSuperscript.Header = Tick(super, "Su_perscript");
        MenuSubscript.Header = Tick(sub, "Su_bscript");
        MenuSmallCaps.Header = Tick(Editor.SelectionHas(f => f.SmallCaps), "S_mall Caps");
        MenuAllCaps.Header = Tick(Editor.SelectionHas(f => f.AllCaps), "_All Caps");
        MenuHidden.Header = Tick(Editor.SelectionHas(f => f.Hidden), "_Hidden");
        MenuDoubleUnderline.Header = Tick(Editor.SelectionHas(f => f.Underline && f.UnderlineStyle == UnderlineStyle.Double), "_Double Underline");
    }
}

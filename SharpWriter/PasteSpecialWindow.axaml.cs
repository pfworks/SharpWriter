using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Edit ▸ Paste Special (Phase 50), as Word's: the clipboard's source, the
/// forms it can be pasted as, and what the chosen one does. Word's Paste link
/// and Display as icon are left out: #Writer embeds no other program's objects.
/// </summary>
public partial class PasteSpecialWindow : DialogWindowBase
{
    private IReadOnlyList<PasteChoice> _choices = new List<PasteChoice>();

    public PasteSpecialWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The form chosen, or null. The first of <paramref name="choices"/> is chosen to begin with, as Word's.</summary>
    public static Task<PasteChoice?> ShowAsync(Window owner, string source, IReadOnlyList<PasteChoice> choices)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, source, choices);

        var dialog = new PasteSpecialWindow { _choices = choices };
        dialog.SourceText.Text = "Source: " + source;
        dialog.FormList.ItemsSource = choices.Select(c => c.Name).ToList();
        dialog.FormList.SelectedIndex = 0;
        dialog.Opened += (_, _) => dialog.FormList.Focus();
        return dialog.ShowDialog<PasteChoice?>(owner);
    }

    private PasteChoice? Chosen => FormList.SelectedIndex is >= 0 and var i && i < _choices.Count ? _choices[i] : null;

    private void OnFormChosen(object? sender, SelectionChangedEventArgs e) => ResultText.Text = Chosen?.Result ?? "";

    private void OnFormDoubleTapped(object? sender, TappedEventArgs e) => OnOk(sender, e);

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<PasteChoice?> ShowTextAsync(ITextScreenHost host, string source, IReadOnlyList<PasteChoice> choices)
    {
        var box = new TextDialog("Paste Special", 50, 7 + choices.Count * 2);
        box.Add(new TextLabel("Source: " + source) { Column = 2, Row = 1 });
        var forms = box.Add(new TextRadioGroup(choices.Select(c => c.Name).ToList(), 0) { Column = 2, Row = 3 });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        return forms.Selected is >= 0 and var i && i < choices.Count ? choices[i] : null;
    }
}

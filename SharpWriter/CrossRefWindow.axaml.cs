using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Insert ▸ Cross-reference: a heading of the document, and what of it to
/// show — its words, its page or which way it is — as Word's dialog asks.
/// </summary>
public partial class CrossRefWindow : DialogWindowBase
{
    private Func<CrossRefContent, string> _preview = _ => "";

    public CrossRefWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The reference chosen; null when cancelled. <paramref name="preview"/> says what one would show here.</summary>
    public static Task<CrossRefContent?> ShowAsync(Window owner, IReadOnlyList<string> headings, Func<CrossRefContent, string> preview)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, headings);

        var dialog = new CrossRefWindow { _preview = preview };
        dialog.HeadingList.ItemsSource = headings;
        dialog.HeadingList.SelectedIndex = headings.Count > 0 ? 0 : -1;
        dialog.Opened += (_, _) => dialog.HeadingList.Focus();
        dialog.Update();
        return dialog.ShowDialog<CrossRefContent?>(owner);
    }

    private static async Task<CrossRefContent?> ShowTextAsync(ITextScreenHost host, IReadOnlyList<string> headings)
    {
        var box = new TextDialog("Cross-reference", 60, 18);
        box.Add(new TextLabel("To which _heading:") { Column = 2, Row = 1 });
        var list = box.Add(new TextList(headings.ToList()) { Column = 2, Row = 2, Width = 56, Height = 7 });
        box.Add(new TextLabel("Insert a reference to:") { Column = 2, Row = 10 });
        var kind = box.Add(new TextRadioGroup(new[] { "Heading _text", "_Page number", "_Above or below", "Heading _number" }, 0) { Column = 4, Row = 11 });
        box.Focus(list);
        box.Buttons(("_Insert", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok" || list.Selected < 0 || list.Selected >= headings.Count) return null;
        return new CrossRefContent(headings[list.Selected], (CrossRefKind)Math.Clamp(kind.Selected, 0, 3));
    }

    private CrossRefContent? Chosen => HeadingList.SelectedItem is string heading
        ? new CrossRefContent(heading, PageChoice.IsChecked == true ? CrossRefKind.Page : AboveChoice.IsChecked == true ? CrossRefKind.AboveBelow
                                       : NumberChoice.IsChecked == true ? CrossRefKind.Number : CrossRefKind.Text)
        : null;

    private void Update()
    {
        var chosen = Chosen;
        InsertButton.IsEnabled = chosen != null;
        PreviewText.Text = chosen == null
            ? "The document has no headings yet: give a paragraph a Heading style to refer to it."
            : $"It will show: {_preview(chosen)}";
    }

    private void OnChanged(object? sender, RoutedEventArgs e) => Update();

    private void OnHeadingChanged(object? sender, SelectionChangedEventArgs e) => Update();

    private void OnHeadingDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e) => OnInsert(sender, e);

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        if (Chosen is { } chosen) Close(chosen);
    }
}

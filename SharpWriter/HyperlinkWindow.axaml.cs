using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What the Hyperlink dialog asked for: a link with this text and address, or the link taken off.</summary>
public sealed record HyperlinkChoice(string Text, string Address, bool Remove = false);

/// <summary>
/// Insert ▸ Hyperlink (Ctrl+K): the text to show and the address, as Word
/// asks. Opened on a link, it edits it, and can take it off.
/// </summary>
public partial class HyperlinkWindow : DialogWindowBase
{
    public HyperlinkWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// The choice made, the address made whole (<see cref="Hyperlinks.Normalize"/>);
    /// null when cancelled or no address was given.
    /// </summary>
    public static Task<HyperlinkChoice?> ShowAsync(Window owner, string text, string? address, IReadOnlyList<string>? places = null)
    {
        places ??= Array.Empty<string>();
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, text, address, places);

        var dialog = new HyperlinkWindow();
        var editing = address != null;
        dialog.TitleText.Text = dialog.Title = editing ? "Edit Hyperlink" : "Insert Hyperlink";
        dialog.DisplayBox.Text = text;
        dialog.AddressBox.Text = address ?? "";
        dialog.RemoveButton.IsVisible = editing;
        dialog.PlaceBox.ItemsSource = places;
        dialog.PlaceBox.IsEnabled = places.Count > 0;
        if (address != null && Hyperlinks.IsInternal(address))
            dialog.PlaceBox.SelectedItem = places.FirstOrDefault(p => Hyperlinks.Slug(p) == Hyperlinks.Slug(Hyperlinks.HeadingName(address)));
        dialog.OkButton.IsEnabled = editing;
        dialog.Opened += (_, _) =>
        {
            // The address is what is asked for; the text is usually there already.
            var first = text.Length > 0 ? dialog.AddressBox : dialog.DisplayBox;
            first.Focus();
            Dispatcher.UIThread.Post(() => first.SelectAll(), DispatcherPriority.Input);
        };
        return dialog.ShowDialog<HyperlinkChoice?>(owner);
    }

    private static async Task<HyperlinkChoice?> ShowTextAsync(ITextScreenHost host, string text, string? address, IReadOnlyList<string> places)
    {
        var editing = address != null;
        var listed = places.Count > 0;
        var box = new TextDialog(editing ? "Edit Hyperlink" : "Insert Hyperlink", 62, listed ? 16 : 10);
        box.Add(new TextLabel("_Text to display:") { Column = 2, Row = 1 });
        var shown = box.Add(new TextField(text) { Column = 20, Row = 1, Width = 38 });
        box.Add(new TextLabel("_Address:") { Column = 2, Row = 3 });
        var where = box.Add(new TextField(address ?? "") { Column = 20, Row = 3, Width = 38 });
        if (listed)
        {
            // A heading chosen puts its address in the field.
            box.Add(new TextLabel("Or a _heading:") { Column = 2, Row = 5 });
            var headings = box.Add(new TextList(places.ToList()) { Column = 20, Row = 5, Width = 38, Height = 5 });
            headings.SelectionChanged += i => { if (i >= 0 && i < places.Count) where.Text = Hyperlinks.ToHeading(places[i]); };
        }
        box.Add(TextLabel.Literal("Ctrl+click a link to follow it: web, e-mail or a heading.", 2, listed ? 11 : 5));
        box.Focus(text.Length > 0 ? where : shown);
        if (editing) box.Buttons(("_OK", "ok", true, false), ("_Remove Link", "remove", false, false), ("Cancel", "cancel", false, true));
        else box.Buttons(("_OK", "ok", true, false), ("Cancel", "cancel", false, true));

        return await host.ShowTextDialogAsync(box) switch
        {
            "remove" => new HyperlinkChoice(shown.Text, address ?? "", Remove: true),
            "ok" when Hyperlinks.Normalize(where.Text) is { Length: > 0 } whole => new HyperlinkChoice(shown.Text.Trim(), whole),
            _ => null,
        };
    }

    private void OnAddressChanged(object? sender, TextChangedEventArgs e) =>
        OkButton.IsEnabled = !string.IsNullOrWhiteSpace(AddressBox.Text);

    /// <summary>A heading chosen: the link goes to it ("#Heading"), and shows its text if there was none.</summary>
    private void OnPlaceChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (PlaceBox.SelectedItem is not string heading) return;
        AddressBox.Text = Hyperlinks.ToHeading(heading);
        if (string.IsNullOrWhiteSpace(DisplayBox.Text)) DisplayBox.Text = heading;
    }

    private void OnFieldKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        OnOk(sender, e);
        e.Handled = true;
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        var address = Hyperlinks.Normalize(AddressBox.Text ?? "");
        if (address.Length == 0) return;
        Close(new HyperlinkChoice((DisplayBox.Text ?? "").Trim(), address));
    }

    private void OnRemove(object? sender, RoutedEventArgs e) =>
        Close(new HyperlinkChoice(DisplayBox.Text ?? "", AddressBox.Text ?? "", Remove: true));
}

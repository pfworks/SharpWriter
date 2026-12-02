using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>The watermark chosen: one, or none at all.</summary>
public sealed record WatermarkChoice(Watermark? Watermark);

/// <summary>
/// Insert ▸ Watermark (Phase 53), as Word's Printed Watermark: none, a
/// picture (its scale, washed out or not), or words (Word's list or your own,
/// font, size, colour, semitransparent, diagonal or horizontal).
/// </summary>
public partial class WatermarkWindow : DialogWindowBase
{
    /// <summary>The colours offered, Word's silver first.</summary>
    public static readonly IReadOnlyList<(string Name, string Hex)> Colours = new[]
    {
        ("Silver", "#C0C0C0"), ("Gray", "#808080"), ("Black", "#000000"), ("Red", "#FF0000"), ("Dark Red", "#C00000"),
        ("Orange", "#FFC000"), ("Green", "#00B050"), ("Blue", "#0070C0"), ("Dark Blue", "#002060"), ("Purple", "#7030A0"),
    };

    private Func<Task<ImageContent?>> _pick = () => Task.FromResult<ImageContent?>(null);
    private ImageContent? _picture;
    private string _otherColour = "";

    public WatermarkWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The watermark chosen, or null when cancelled. <paramref name="pick"/> asks for a picture.</summary>
    public static Task<WatermarkChoice?> ShowAsync(Window owner, Watermark? current, IReadOnlyList<string> fonts, Func<Task<ImageContent?>> pick)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, current);
        var dialog = new WatermarkWindow { _pick = pick, _picture = current?.Picture };
        var shown = current ?? new Watermark();
        dialog.ScaleBox.ItemsSource = Watermark.Scales.Select(s => s == 0 ? "Auto" : s + "%").ToList();
        var scale = Watermark.Scales.ToList().IndexOf((int)Math.Round(shown.Scale));
        dialog.ScaleBox.SelectedIndex = scale >= 0 ? scale : 0;
        dialog.WashoutBox.IsChecked = shown.Washout;
        dialog.WordsBox.ItemsSource = Watermark.Words;
        dialog.WordsBox.Text = current?.Kind == WatermarkKind.Text ? shown.Text : "ASAP";
        var fontList = fonts.Contains(shown.Font) ? fonts : fonts.Prepend(shown.Font).ToList();
        dialog.FontBox.ItemsSource = fontList;
        dialog.FontBox.SelectedItem = shown.Font;
        dialog.SizeBox.ItemsSource = Watermark.Sizes.Select(s => s == 0 ? "Auto" : s.ToString(CultureInfo.InvariantCulture)).ToList();
        var size = Watermark.Sizes.ToList().IndexOf((int)Math.Round(shown.Size));
        dialog.SizeBox.SelectedIndex = size >= 0 ? size : 0;
        var colour = Colours.Select(c => c.Hex).ToList().IndexOf(shown.Colour.ToUpperInvariant());
        if (colour < 0) dialog._otherColour = shown.Colour;
        dialog.ColourBox.ItemsSource = Colours.Select(c => c.Name).Concat(colour < 0 ? new[] { shown.Colour } : Array.Empty<string>()).ToList();
        dialog.ColourBox.SelectedIndex = colour >= 0 ? colour : Colours.Count;
        dialog.SemiBox.IsChecked = shown.SemiTransparent;
        dialog.DiagonalOption.IsChecked = shown.Diagonal;
        dialog.HorizontalOption.IsChecked = !shown.Diagonal;
        (current == null ? dialog.NoneOption : current.Kind == WatermarkKind.Picture ? dialog.PictureOption : dialog.TextOption).IsChecked = true;
        dialog.ShowPicture();
        dialog.Follow();
        return dialog.ShowDialog<WatermarkChoice?>(owner);
    }

    private void ShowPicture() =>
        PictureText.Text = _picture is { } picture ? $"{picture.PixelWidth} × {picture.PixelHeight} pixels{(picture.AltText.Length > 0 ? ", " + picture.AltText : "")}" : "No picture chosen";

    private void OnKindChanged(object? sender, RoutedEventArgs e) => Follow();

    /// <summary>Only the chosen kind's settings can be changed, as Word's dialog has it.</summary>
    private void Follow()
    {
        if (PicturePanel == null || TextPanel == null) return;
        PicturePanel.IsEnabled = PictureOption.IsChecked == true;
        TextPanel.IsEnabled = TextOption.IsChecked == true;
    }

    private async void OnSelectPicture(object? sender, RoutedEventArgs e)
    {
        if (await _pick() is { } picture)
        {
            _picture = picture;
            PictureOption.IsChecked = true;
            ShowPicture();
        }
    }

    /// <summary>The watermark the dialog shows; null for none, or a picture watermark with no picture.</summary>
    internal Watermark? Chosen
    {
        get
        {
            if (PictureOption.IsChecked == true)
                return _picture == null ? null : new Watermark
                {
                    Kind = WatermarkKind.Picture,
                    Picture = _picture,
                    Scale = Watermark.Scales[Math.Max(0, ScaleBox.SelectedIndex)],
                    Washout = WashoutBox.IsChecked == true,
                };
            if (TextOption.IsChecked != true) return null;
            var words = (WordsBox.Text ?? "").Trim();
            if (words.Length == 0) return null;
            return new Watermark
            {
                Kind = WatermarkKind.Text,
                Text = words,
                Font = FontBox.SelectedItem as string ?? "Calibri",
                Size = Watermark.Sizes[Math.Max(0, SizeBox.SelectedIndex)],
                Colour = ColourBox.SelectedIndex >= 0 && ColourBox.SelectedIndex < Colours.Count ? Colours[ColourBox.SelectedIndex].Hex
                       : _otherColour.Length > 0 ? _otherColour : Colours[0].Hex,
                SemiTransparent = SemiBox.IsChecked == true,
                Diagonal = DiagonalOption.IsChecked == true,
            };
        }
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(new WatermarkChoice(Chosen));

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    /// <summary>Words or none on the text screen: the words, diagonal or not. (A picture needs the graphical screen.)</summary>
    private static async Task<WatermarkChoice?> ShowTextAsync(ITextScreenHost host, Watermark? current)
    {
        var box = new TextDialog("Printed Watermark", 54, 12);
        var kind = box.Add(new TextRadioGroup(new[] { "_No watermark", "Te_xt watermark" }, current == null ? 0 : 1) { Column = 2, Row = 1, Across = true });
        box.Add(new TextLabel("_Text:") { Column = 2, Row = 3 });
        var words = box.Add(new TextField(current?.Kind == WatermarkKind.Text ? current.Text : "DRAFT") { Column = 10, Row = 3, Width = 30 });
        var diagonal = box.Add(new TextCheck("_Diagonal", current?.Diagonal ?? true) { Column = 2, Row = 5 });
        var semi = box.Add(new TextCheck("S_emitransparent", current?.SemiTransparent ?? true) { Column = 2, Row = 6 });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        if (kind.Selected == 0 || words.Text.Trim().Length == 0) return new WatermarkChoice(null);
        var basis = current is { Kind: WatermarkKind.Text } text ? text : new Watermark();
        return new WatermarkChoice(basis with { Kind = WatermarkKind.Text, Text = words.Text.Trim(), Diagonal = diagonal.IsChecked, SemiTransparent = semi.IsChecked });
    }
}

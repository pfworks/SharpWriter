using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// The formatting Find looks for or Replace gives (Phase 62.2), as Word's
/// Find Font, Replace Font, Style and Highlight together: each property left
/// as "any" (grey, or the list's first) unless set; for Find a box ticked off
/// is "not". The answer is the format, empty for none.
/// </summary>
public partial class FindFormatWindow : DialogWindowBase
{
    private static readonly string[] Colours = { "", "#000000", "#FF0000", "#0000FF", "#008000", "#FFC000", "#7030A0", "#808080", "#FFFFFF" };
    private static readonly string[] ColourNames = { "(any)", "Black", "Red", "Blue", "Green", "Orange", "Purple", "Gray", "White" };
    private static readonly VerticalPosition?[] Positions = { null, VerticalPosition.Normal, VerticalPosition.Superscript, VerticalPosition.Subscript };
    private IReadOnlyList<string> _styles = Array.Empty<string>();

    public FindFormatWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<FindFormat?> ShowAsync(Window owner, FindFormat? current, IReadOnlyList<string> styles, bool replacing)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, current, replacing);
        var dialog = new FindFormatWindow { _styles = styles };
        var title = replacing ? "Replace Format" : "Find Format";
        dialog.Title = title;
        dialog.TitleText.Text = title;
        if (replacing) dialog.HintText.Text = "A box filled in is what the text is given; ticked off, taken away; left grey, left as it is.";
        var fonts = FontManager.Current.SystemFonts.Select(f => f.Name).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        dialog.FontBox.ItemsSource = fonts.Prepend("(any)").ToList();
        dialog.ColourBox.ItemsSource = ColourNames;
        dialog.PositionBox.ItemsSource = new[] { "(any)", "Normal", "Superscript", "Subscript" };
        dialog.StyleBox.ItemsSource = styles.Prepend("(any)").ToList();
        dialog.Fill(current ?? new FindFormat());
        return dialog.ShowDialog<FindFormat?>(owner);
    }

    private void Fill(FindFormat f)
    {
        FontBox.SelectedItem = f.FontFamily ?? "(any)";
        if (FontBox.SelectedIndex < 0) FontBox.SelectedIndex = 0;
        SizeBox.Text = f.FontSize is { } size ? size.ToString("0.#", CultureInfo.CurrentCulture) : "";
        ColourBox.SelectedIndex = Math.Max(0, Array.FindIndex(Colours, c => string.Equals(c, f.Foreground ?? "", StringComparison.OrdinalIgnoreCase)));
        PositionBox.SelectedIndex = Math.Max(0, Array.IndexOf(Positions, f.Position));
        StyleBox.SelectedItem = f.StyleName ?? "(any)";
        if (StyleBox.SelectedIndex < 0) StyleBox.SelectedIndex = 0;
        BoldBox.IsChecked = f.Bold;
        ItalicBox.IsChecked = f.Italic;
        UnderlineBox.IsChecked = f.Underline;
        StrikeBox.IsChecked = f.Strikethrough;
        SmallCapsBox.IsChecked = f.SmallCaps;
        AllCapsBox.IsChecked = f.AllCaps;
        HighlightBox.IsChecked = f.Highlighted;
        HiddenBox.IsChecked = f.Hidden;
    }

    internal FindFormat Chosen => new()
    {
        FontFamily = FontBox.SelectedIndex > 0 ? FontBox.SelectedItem as string : null,
        FontSize = double.TryParse(SizeBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var size) && size > 0 ? size : null,
        Foreground = ColourBox.SelectedIndex > 0 ? Colours[ColourBox.SelectedIndex] : null,
        Position = PositionBox.SelectedIndex > 0 ? Positions[PositionBox.SelectedIndex] : null,
        StyleName = StyleBox.SelectedIndex > 0 ? StyleBox.SelectedItem as string : null,
        Bold = BoldBox.IsChecked,
        Italic = ItalicBox.IsChecked,
        Underline = UnderlineBox.IsChecked,
        Strikethrough = StrikeBox.IsChecked,
        SmallCaps = SmallCapsBox.IsChecked,
        AllCaps = AllCapsBox.IsChecked,
        Highlighted = HighlightBox.IsChecked,
        Hidden = HiddenBox.IsChecked,
    };

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    /// <summary>On the text screen: each emphasis any, on or off; the font and size as typed.</summary>
    private static async Task<FindFormat?> ShowTextAsync(ITextScreenHost host, FindFormat? current, bool replacing)
    {
        var f = current ?? new FindFormat();
        var box = new TextDialog(replacing ? "Replace Format" : "Find Format", 60, 12);
        static int Of(bool? v) => v switch { null => 0, true => 1, false => 2 };
        static bool? Back(int k) => k switch { 1 => true, 2 => (bool?)false, _ => null };
        string[] states = { "Any", "On", "Off" };
        box.Add(new TextLabel("_Bold:") { Column = 2, Row = 1 });
        var bold = box.Add(new TextRadioGroup(states, Of(f.Bold)) { Column = 14, Row = 1, Across = true });
        box.Add(new TextLabel("_Italic:") { Column = 2, Row = 2 });
        var italic = box.Add(new TextRadioGroup(states, Of(f.Italic)) { Column = 14, Row = 2, Across = true });
        box.Add(new TextLabel("_Underline:") { Column = 2, Row = 3 });
        var underline = box.Add(new TextRadioGroup(states, Of(f.Underline)) { Column = 14, Row = 3, Across = true });
        box.Add(new TextLabel("_Font:") { Column = 2, Row = 5 });
        var font = box.Add(new TextField(f.FontFamily ?? "") { Column = 14, Row = 5, Width = 30 });
        box.Add(new TextLabel("_Size:") { Column = 2, Row = 6 });
        var size = box.Add(new TextField(f.FontSize?.ToString(CultureInfo.InvariantCulture) ?? "") { Column = 14, Row = 6, Width = 6 });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        return f with
        {
            Bold = Back(bold.Selected),
            Italic = Back(italic.Selected),
            Underline = Back(underline.Selected),
            FontFamily = font.Text.Trim().Length > 0 ? font.Text.Trim() : null,
            FontSize = double.TryParse(size.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var points) && points > 0 ? points : null,
        };
    }
}

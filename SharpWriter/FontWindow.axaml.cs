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
/// Format ▸ Text ▸ Font (Ctrl+D): every character setting at once, with a
/// preview. It shows the formatting at the start of the selection and gives
/// back what the user left it at; the window applies only what was changed
/// (<see cref="Lettering.Apply"/>), so a selection's other differences stay.
/// </summary>
public partial class FontWindow : DialogWindowBase
{
    /// <summary>The underline choices, in the list's order: none, then each style.</summary>
    public static readonly (string Name, UnderlineStyle? Style)[] Underlines =
    {
        ("(none)", null),
        ("Single", UnderlineStyle.Single),
        ("Words only", UnderlineStyle.Words),
        ("Double", UnderlineStyle.Double),
        ("Thick", UnderlineStyle.Thick),
        ("Dotted", UnderlineStyle.Dotted),
        ("Dashed", UnderlineStyle.Dashed),
        ("Wavy", UnderlineStyle.Wavy),
    };

    private static readonly double[] Sizes = { 8, 9, 10, 10.5, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72 };

    private CharacterFormat _shown = CharacterFormat.Default;
    private string _colour = "";
    private string _underlineColour = "";
    private bool _loading;
    private ColorPickerFlyout? _colourPicker, _underlinePicker;
    private Func<string, ColorPickerFlyout>? _pickerFor;

    public FontWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// The format chosen, or null for Cancel. <paramref name="look"/> is the
    /// document's editor, so the preview is in its colours; <paramref name="pickerFor"/>
    /// makes a colour picker the screen can show.
    /// </summary>
    public static Task<CharacterFormat?> ShowAsync(Window owner, CharacterFormat shown, DocumentEditor look,
                                                   Func<string, ColorPickerFlyout> pickerFor)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, shown);

        var dialog = new FontWindow { _pickerFor = pickerFor };
        dialog.Load(shown, look);
        return dialog.ShowDialog<CharacterFormat?>(owner);
    }

    /// <summary>The families offered: the computer's, and the one in use if it has not got it.</summary>
    internal static IReadOnlyList<string> Families(string current)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var family in FontManager.Current.SystemFonts) names.Add(family.Name);
        }
        catch
        {
            // A font list that cannot be read leaves the one in use, which is still a choice.
        }
        if (current.Length > 0) names.Add(current);
        return names.ToList();
    }

    private void Load(CharacterFormat shown, DocumentEditor look)
    {
        _loading = true;
        _shown = shown;

        FamilyList.ItemsSource = Families(shown.FontFamily);
        FamilyBox.Text = shown.FontFamily;
        FamilyList.SelectedItem = ((IReadOnlyList<string>)FamilyList.ItemsSource).FirstOrDefault(n => n.Equals(shown.FontFamily, StringComparison.OrdinalIgnoreCase));
        if (FamilyList.SelectedItem != null) FamilyList.ScrollIntoView(FamilyList.SelectedItem);

        SizeList.ItemsSource = Sizes.Select(Points).ToList();
        SizeBox.Text = Points(shown.FontSize);
        SizeList.SelectedItem = Points(shown.FontSize);

        BoldBox.IsChecked = shown.Bold;
        ItalicBox.IsChecked = shown.Italic;
        StrikeBox.IsChecked = shown.Strikethrough;
        SuperBox.IsChecked = shown.Position == VerticalPosition.Superscript;
        SubBox.IsChecked = shown.Position == VerticalPosition.Subscript;
        SmallCapsBox.IsChecked = shown.SmallCaps;
        AllCapsBox.IsChecked = shown.AllCaps;
        HiddenBox.IsChecked = shown.Hidden;

        UnderlineBox.ItemsSource = Underlines.Select(u => u.Name).ToList();
        UnderlineBox.SelectedIndex = shown.Underline ? Math.Max(1, Array.FindIndex(Underlines, u => u.Style == shown.UnderlineStyle)) : 0;

        _colour = shown.Foreground;
        _underlineColour = shown.UnderlineColour;

        Preview.Background = look.PageBackground ?? look.Background;
        Preview.Foreground = look.Foreground;
        Preview.DisplayColours = look.DisplayColours;
        Preview.ScreenColours = look.ScreenColours;
        Preview.Phosphor = look.Phosphor;
        Preview.ViewMode = EditorViewMode.Draft;
        Preview.ShowMarginGuides = false;

        _loading = false;
        Changed();
        Opened += (_, _) =>
        {
            FamilyBox.Focus();
            FamilyBox.SelectAll();
            if (FamilyList.SelectedItem != null) FamilyList.ScrollIntoView(FamilyList.SelectedItem);
            if (SizeList.SelectedItem != null) SizeList.ScrollIntoView(SizeList.SelectedItem);
        };
    }

    private static string Points(double size) => size.ToString("0.#", CultureInfo.CurrentCulture);

    private double ChosenSize
    {
        get
        {
            var text = SizeBox.Text?.Trim() ?? "";
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var size) ||
                double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out size))
                return Math.Clamp(size, 1, 1638);
            return _shown.FontSize;
        }
    }

    /// <summary>What the dialog is set to.</summary>
    internal CharacterFormat Chosen
    {
        get
        {
            var underline = Underlines[Math.Max(0, UnderlineBox.SelectedIndex)].Style;
            var family = FamilyBox.Text?.Trim() ?? "";
            return _shown with
            {
                FontFamily = family.Length > 0 ? family : _shown.FontFamily,
                FontSize = ChosenSize,
                Bold = BoldBox.IsChecked == true,
                Italic = ItalicBox.IsChecked == true,
                Underline = underline != null,
                UnderlineStyle = underline ?? _shown.UnderlineStyle,
                UnderlineColour = _underlineColour,
                Strikethrough = StrikeBox.IsChecked == true,
                Foreground = _colour,
                Position = SuperBox.IsChecked == true ? VerticalPosition.Superscript
                         : SubBox.IsChecked == true ? VerticalPosition.Subscript
                         : VerticalPosition.Normal,
                SmallCaps = SmallCapsBox.IsChecked == true,
                AllCaps = AllCapsBox.IsChecked == true,
                Hidden = HiddenBox.IsChecked == true,
            };
        }
    }

    private void Changed()
    {
        if (_loading) return;
        var chosen = Chosen;

        ColourText.Text = _colour.Length == 0 ? "Automatic" : _colour;
        ColourSwatch.Background = _colour.Length == 0 ? Preview.Foreground : new SolidColorBrush(Color.Parse(_colour));
        UnderlineColourText.Text = _underlineColour.Length == 0 ? "Automatic" : _underlineColour;
        UnderlineSwatch.Background = _underlineColour.Length == 0 ? ColourSwatch.Background : new SolidColorBrush(Color.Parse(_underlineColour));
        UnderlineColourButton.IsEnabled = chosen.Underline;

        // The family's own name in it, on the line between two plain words, so raising and lowering show.
        var plain = chosen with { Position = VerticalPosition.Normal, Underline = false, Strikethrough = false, SmallCaps = false, AllCaps = false };
        var sample = chosen.FontFamily.Length > 0 ? chosen.FontFamily : "AaBbCcYyZz";
        Preview.Document = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("Text ", plain), new Run(sample, chosen), new Run(" text", plain) },
                          ParagraphFormat.Default with { Alignment = ParagraphAlignment.Center }),
        });

        NoteText.Text = FontManagerHas(chosen.FontFamily) ? ""
            : $"\"{chosen.FontFamily}\" is not on this computer: another font is shown in its place, and the document keeps the name.";
    }

    private static bool FontManagerHas(string family)
    {
        try { return FontManager.Current.SystemFonts.Any(f => f.Name.Equals(family, StringComparison.OrdinalIgnoreCase)); }
        catch { return true; }
    }

    private void OnChanged(object? sender, RoutedEventArgs e) => Changed();
    private void OnUnderlineChanged(object? sender, SelectionChangedEventArgs e) => Changed();

    // Superscript and subscript are one setting: turning one on turns the other off.
    private void OnSuperChanged(object? sender, RoutedEventArgs e)
    {
        if (SuperBox.IsChecked == true) SubBox.IsChecked = false;
        Changed();
    }

    private void OnSubChanged(object? sender, RoutedEventArgs e)
    {
        if (SubBox.IsChecked == true) SuperBox.IsChecked = false;
        Changed();
    }

    private bool _syncing;

    private void OnFamilyTyped(object? sender, TextChangedEventArgs e)
    {
        if (_loading || _syncing) return;
        var typed = FamilyBox.Text ?? "";
        var match = (FamilyList.ItemsSource as IReadOnlyList<string>)?.FirstOrDefault(n => n.StartsWith(typed, StringComparison.OrdinalIgnoreCase));
        if (match != null)
        {
            _syncing = true;
            FamilyList.SelectedItem = match;
            FamilyList.ScrollIntoView(match);
            _syncing = false;
        }
        Changed();
    }

    private void OnFamilyPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || _syncing || FamilyList.SelectedItem is not string name) return;
        _syncing = true;
        FamilyBox.Text = name;
        _syncing = false;
        Changed();
    }

    private void OnSizeTyped(object? sender, TextChangedEventArgs e)
    {
        if (_loading || _syncing) return;
        _syncing = true;
        SizeList.SelectedItem = (SizeList.ItemsSource as IReadOnlyList<string>)?.FirstOrDefault(s => s == SizeBox.Text?.Trim());
        _syncing = false;
        Changed();
    }

    private void OnSizePicked(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || _syncing || SizeList.SelectedItem is not string size) return;
        _syncing = true;
        SizeBox.Text = size;
        _syncing = false;
        Changed();
    }

    private void OnColourClick(object? sender, RoutedEventArgs e)
    {
        if (_pickerFor == null) return;
        if (_colourPicker == null)
        {
            _colourPicker = _pickerFor("Automatic");
            _colourPicker.Selected += hex => { _colour = hex ?? ""; Changed(); };
        }
        _colourPicker.ShowCurrent(_colour);
        _colourPicker.ShowAt(ColourButton);
    }

    private void OnUnderlineColourClick(object? sender, RoutedEventArgs e)
    {
        if (_pickerFor == null) return;
        if (_underlinePicker == null)
        {
            _underlinePicker = _pickerFor("Automatic");
            _underlinePicker.Selected += hex => { _underlineColour = hex ?? ""; Changed(); };
        }
        _underlinePicker.ShowCurrent(_underlineColour);
        _underlinePicker.ShowAt(UnderlineColourButton);
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    /// <summary>
    /// The Font dialog as a text-mode box: the family and size typed, the
    /// rest as checks and choices. Colours are the Text Colour dialog's, on
    /// the menu, as a text screen's palette is its own.
    /// </summary>
    private static async Task<CharacterFormat?> ShowTextAsync(ITextScreenHost host, CharacterFormat shown)
    {
        var box = new TextDialog("Font", 62, 18);

        box.Add(new TextLabel("_Font:") { Column = 2, Row = 1 });
        var family = box.Add(new TextField(shown.FontFamily) { Column = 9, Row = 1, Width = 30 });
        box.Add(new TextLabel("_Size:") { Column = 42, Row = 1 });
        var size = box.Add(new TextField(Points(shown.FontSize)) { Column = 49, Row = 1, Width = 7 });

        var bold = box.Add(new TextCheck("_Bold", shown.Bold) { Column = 2, Row = 3 });
        var italic = box.Add(new TextCheck("_Italic", shown.Italic) { Column = 16, Row = 3 });
        var strike = box.Add(new TextCheck("Stri_kethrough", shown.Strikethrough) { Column = 32, Row = 3 });
        var smallCaps = box.Add(new TextCheck("S_mall caps", shown.SmallCaps) { Column = 2, Row = 4 });
        var allCaps = box.Add(new TextCheck("_All caps", shown.AllCaps) { Column = 16, Row = 4 });
        var hidden = box.Add(new TextCheck("_Hidden", shown.Hidden) { Column = 32, Row = 4 });

        box.Add(TextLabel.Literal("Position", 2, 6, bright: true));
        var position = box.Add(new TextRadioGroup(new[] { "_Normal", "Su_perscript", "Su_bscript" }, (int)shown.Position) { Column = 2, Row = 7 });

        box.Add(TextLabel.Literal("Underline", 22, 6, bright: true));
        var underline = box.Add(new TextRadioGroup(
            new[] { "N_one", "Sin_gle", "_Words only", "_Double", "_Thick", "D_otted", "Dash_ed", "Wa_vy" },
            shown.Underline ? Math.Max(1, Array.FindIndex(Underlines, u => u.Style == shown.UnderlineStyle)) : 0)
            { Column = 22, Row = 7 });
        box.Add(TextLabel.Literal("A text screen draws one", 38, 7));
        box.Add(TextLabel.Literal("underline: the others show", 38, 8));
        box.Add(TextLabel.Literal("on the page and in print.", 38, 9));

        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;

        var points = double.TryParse(size.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var s) ||
                     double.TryParse(size.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out s)
            ? Math.Clamp(s, 1, 1638) : shown.FontSize;
        var style = Underlines[underline.Selected].Style;
        return shown with
        {
            FontFamily = family.Text.Trim().Length > 0 ? family.Text.Trim() : shown.FontFamily,
            FontSize = points,
            Bold = bold.IsChecked,
            Italic = italic.IsChecked,
            Strikethrough = strike.IsChecked,
            SmallCaps = smallCaps.IsChecked,
            AllCaps = allCaps.IsChecked,
            Hidden = hidden.IsChecked,
            Position = (VerticalPosition)position.Selected,
            Underline = style != null,
            UnderlineStyle = style ?? shown.UnderlineStyle,
        };
    }
}

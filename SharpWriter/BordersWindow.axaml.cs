using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using SharpWriter.Model;
using SharpWriter.TextMode;
using BorderStyle = SharpWriter.Model.BorderStyle;

namespace SharpWriter;

/// <summary>
/// Format ▸ Paragraph ▸ Borders and Shading: a paragraph's rules (none, a
/// box, or any of its sides), their style, width and colour, and its shading,
/// with a preview. OK gives back the box, or a box of nothing (none) to take
/// one away; it goes on every paragraph the selection touches, and
/// neighbours with the same share one, as in Word.
/// </summary>
public partial class BordersWindow : DialogWindowBase
{
    internal static readonly double[] Widths = { 0.25, 0.5, 0.75, 1, 1.5, 2.25, 3, 4.5, 6 };
    private static readonly string[] RuleStyles = { "Single", "Double", "Dotted", "Dashed" };

    private string _border = "#000000";
    private string _fill = "";
    private bool _loading;
    private Func<string, ColorPickerFlyout>? _pickerFor;
    private ColorPickerFlyout? _borderPicker, _fillPicker;

    public BordersWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// The box chosen: null for Cancel; a box with no rules and no shading
    /// for none, which the window takes as taking the box away.
    /// </summary>
    public static Task<ParagraphBox?> ShowAsync(Window owner, ParagraphBox? shown, DocumentEditor look, Func<string, ColorPickerFlyout> pickerFor)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, shown);

        var dialog = new BordersWindow { _pickerFor = pickerFor };
        dialog.Load(shown, look);
        return dialog.ShowDialog<ParagraphBox?>(owner);
    }

    internal static string WidthName(double points) => points.ToString("0.##", CultureInfo.CurrentCulture) + " pt";

    private void Load(ParagraphBox? shown, DocumentEditor look)
    {
        _loading = true;
        var box = shown ?? new ParagraphBox { Edges = BoxEdges.None, BorderWidth = 0.75 };
        _border = box.Border;
        _fill = box.Fill;

        StyleBox.ItemsSource = RuleStyles;
        StyleBox.SelectedIndex = (int)box.Style;
        WidthBox.ItemsSource = Widths.Select(WidthName).ToList();
        WidthBox.SelectedIndex = Array.FindIndex(Widths, w => Math.Abs(w - box.BorderWidth) < 0.01) is var i and >= 0 ? i : 2;

        var edges = box.HasBorder ? box.Edges : BoxEdges.None;
        TopBox.IsChecked = (edges & BoxEdges.Top) != 0;
        BottomBox.IsChecked = (edges & BoxEdges.Bottom) != 0;
        LeftBox.IsChecked = (edges & BoxEdges.Left) != 0;
        RightBox.IsChecked = (edges & BoxEdges.Right) != 0;
        NoneBox.IsChecked = edges == BoxEdges.None;
        BoxBox.IsChecked = edges == BoxEdges.All;
        CustomBox.IsChecked = edges != BoxEdges.None && edges != BoxEdges.All;

        Preview.Background = look.PageBackground ?? look.Background;
        Preview.Foreground = look.Foreground;
        Preview.DisplayColours = look.DisplayColours;
        Preview.ScreenColours = look.ScreenColours;
        Preview.ViewMode = EditorViewMode.Draft;
        Preview.ShowMarginGuides = false;
        Preview.Zoom = 0.7;

        _loading = false;
        Changed();
    }

    private BoxEdges Edges =>
        (TopBox.IsChecked == true ? BoxEdges.Top : 0) | (BottomBox.IsChecked == true ? BoxEdges.Bottom : 0) |
        (LeftBox.IsChecked == true ? BoxEdges.Left : 0) | (RightBox.IsChecked == true ? BoxEdges.Right : 0);

    /// <summary>What the dialog is set to.</summary>
    internal ParagraphBox Chosen => new()
    {
        Edges = Edges,
        Style = (BorderStyle)Math.Max(0, StyleBox.SelectedIndex),
        BorderWidth = Widths[Math.Clamp(WidthBox.SelectedIndex, 0, Widths.Length - 1)],
        Border = _border,
        Fill = _fill,
    };

    private void Changed()
    {
        if (_loading) return;
        ColourText.Text = _border;
        ColourSwatch.Background = new SolidColorBrush(Color.Parse(_border));
        FillText.Text = _fill.Length == 0 ? "No shading" : _fill;
        FillSwatch.Background = _fill.Length == 0 ? Brushes.Transparent : new SolidColorBrush(Color.Parse(_fill));

        var chosen = Chosen;
        var text = CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 11 };
        var grey = text with { Foreground = "#A0A0A0" };
        var inside = ParagraphFormat.Default with { Box = chosen.HasBorder || chosen.Fill.Length > 0 ? chosen : null, IndentLeft = 8, IndentRight = 8 };
        Preview.Document = new TextDocument(new[]
        {
            new Paragraph("The paragraph before.", grey, ParagraphFormat.Default with { SpaceAfter = 6 }),
            new Paragraph("A paragraph in its box, as it will be on the page and in print.", text, inside),
            new Paragraph("And the next, sharing it.", text, inside),
            new Paragraph("The paragraph after.", grey, ParagraphFormat.Default with { SpaceBefore = 6 }),
        });
    }

    // The setting and the sides agree: None clears them, Box sets all four, and a side alone is Custom.
    private bool _syncing;

    private void OnSetting(object? sender, RoutedEventArgs e)
    {
        if (_loading || _syncing || sender is not RadioButton { IsChecked: true } radio) return;
        _syncing = true;
        if (radio == NoneBox) TopBox.IsChecked = BottomBox.IsChecked = LeftBox.IsChecked = RightBox.IsChecked = false;
        if (radio == BoxBox) TopBox.IsChecked = BottomBox.IsChecked = LeftBox.IsChecked = RightBox.IsChecked = true;
        if (radio == CustomBox && Edges is BoxEdges.None or BoxEdges.All)
        {
            TopBox.IsChecked = BottomBox.IsChecked = true;
            LeftBox.IsChecked = RightBox.IsChecked = false;
        }
        _syncing = false;
        Changed();
    }

    private void OnSide(object? sender, RoutedEventArgs e)
    {
        if (_loading || _syncing) return;
        _syncing = true;
        var edges = Edges;
        NoneBox.IsChecked = edges == BoxEdges.None;
        BoxBox.IsChecked = edges == BoxEdges.All;
        CustomBox.IsChecked = edges != BoxEdges.None && edges != BoxEdges.All;
        _syncing = false;
        Changed();
    }

    private void OnPicked(object? sender, SelectionChangedEventArgs e) => Changed();

    private void OnColour(object? sender, RoutedEventArgs e)
    {
        if (_pickerFor == null) return;
        if (_borderPicker == null)
        {
            _borderPicker = _pickerFor("Black");
            _borderPicker.Selected += hex => { _border = hex ?? "#000000"; Changed(); };
        }
        _borderPicker.ShowCurrent(_border);
        _borderPicker.ShowAt(ColourButton);
    }

    private void OnFill(object? sender, RoutedEventArgs e)
    {
        if (_pickerFor == null) return;
        if (_fillPicker == null)
        {
            _fillPicker = _pickerFor("No Shading");
            _fillPicker.Selected += hex => { _fill = hex ?? ""; Changed(); };
        }
        _fillPicker.ShowCurrent(_fill.Length == 0 ? null : _fill);
        _fillPicker.ShowAt(FillButton);
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    /// <summary>The rules as checks and choices; colours as hex, blank for none, since the text screen's palette is its own.</summary>
    private static async Task<ParagraphBox?> ShowTextAsync(ITextScreenHost host, ParagraphBox? shown)
    {
        var start = shown ?? new ParagraphBox { Edges = BoxEdges.None };
        var edges = start.HasBorder ? start.Edges : BoxEdges.None;
        var dialog = new TextDialog("Borders and Shading", 56, 15);
        var top = dialog.Add(new TextCheck("_Top", (edges & BoxEdges.Top) != 0) { Column = 2, Row = 1 });
        var bottom = dialog.Add(new TextCheck("B_ottom", (edges & BoxEdges.Bottom) != 0) { Column = 14, Row = 1 });
        var left = dialog.Add(new TextCheck("_Left", (edges & BoxEdges.Left) != 0) { Column = 28, Row = 1 });
        var right = dialog.Add(new TextCheck("_Right", (edges & BoxEdges.Right) != 0) { Column = 40, Row = 1 });
        dialog.Add(TextLabel.Literal("Style", 2, 3, bright: true));
        var style = dialog.Add(new TextRadioGroup(RuleStyles, (int)start.Style) { Column = 2, Row = 4 });
        dialog.Add(new TextLabel("_Width (pt):") { Column = 20, Row = 4 });
        var width = dialog.Add(new TextField(start.BorderWidth.ToString("0.##", CultureInfo.CurrentCulture)) { Column = 33, Row = 4, Width = 6 });
        dialog.Add(new TextLabel("_Colour:") { Column = 20, Row = 6 });
        var colour = dialog.Add(new TextField(start.Border) { Column = 33, Row = 6, Width = 9 });
        dialog.Add(new TextLabel("_Shading:") { Column = 20, Row = 8 });
        var fill = dialog.Add(new TextField(start.Fill) { Column = 33, Row = 8, Width = 9 });
        dialog.Add(TextLabel.Literal("#RRGGBB; shading blank for none.", 2, 10));
        dialog.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(dialog) != "ok") return null;

        var chosenEdges = (top.IsChecked ? BoxEdges.Top : 0) | (bottom.IsChecked ? BoxEdges.Bottom : 0) |
                          (left.IsChecked ? BoxEdges.Left : 0) | (right.IsChecked ? BoxEdges.Right : 0);
        return new ParagraphBox
        {
            Edges = chosenEdges,
            Style = (BorderStyle)Math.Max(0, style.Selected),
            BorderWidth = double.TryParse(width.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var w) ? Math.Clamp(w, 0.25, 6) : start.BorderWidth,
            Border = ColorPalette.Normalize(colour.Text) ?? start.Border,
            Fill = ColorPalette.Normalize(fill.Text) ?? "",
        };
    }
}

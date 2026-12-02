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

/// <summary>The page border chosen (or none), and whether for the whole document or the caret's section.</summary>
public sealed record PageBorderChoice(PageBorder? Border, bool WholeDocument);

/// <summary>
/// File ▸ Page Borders (Phase 53), as Word's Page Border tab: none, a box,
/// or sides of your own; the rule's style, colour and width; which pages; and
/// its margin, from the edge of the page (Word's 24 points) or from the text.
/// </summary>
public partial class PageBordersWindow : DialogWindowBase
{
    private static readonly string[] Styles = { "Single", "Double", "Dotted", "Dashed" };

    private static readonly string[] Applies =
    {
        "Whole document", "This section", "This section - First page only", "This section - All except first page",
    };

    private bool _settingSides;

    public PageBordersWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<PageBorderChoice?> ShowAsync(Window owner, PageBorder? current, bool sections)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, current);
        var dialog = new PageBordersWindow();
        var shown = current ?? new PageBorder();
        dialog.StyleBox.ItemsSource = Styles;
        dialog.StyleBox.SelectedIndex = (int)shown.Style;
        dialog.ColourBox.ItemsSource = WatermarkWindow.Colours.Select(c => c.Name).Prepend("Automatic").ToList();
        var colour = WatermarkWindow.Colours.Select(c => c.Hex).ToList().IndexOf(shown.Colour.ToUpperInvariant());
        dialog.ColourBox.SelectedIndex = shown.Colour == "#000000" ? 0 : colour + 1;
        dialog.WidthBox.ItemsSource = PageBorder.Widths.Select(w => Fraction(w) + " pt").ToList();
        var width = PageBorder.Widths.ToList().IndexOf(shown.Width);
        dialog.WidthBox.SelectedIndex = width >= 0 ? width : 1;
        // Apply to: the section choices only where there are sections to choose between, or when they are set.
        dialog.ApplyBox.ItemsSource = sections || shown.Pages != PageBorderPages.All ? Applies : Applies.Take(1).Concat(Applies.Skip(2)).ToArray();
        dialog.ApplyBox.SelectedIndex = shown.Pages switch
        {
            PageBorderPages.FirstOnly => sections ? 2 : 1,
            PageBorderPages.AllButFirst => sections ? 3 : 2,
            _ => 0,
        };
        dialog.TopMargin.Value = (decimal)shown.Top;
        dialog.BottomMargin.Value = (decimal)shown.Bottom;
        dialog.LeftMargin.Value = (decimal)shown.Left;
        dialog.RightMargin.Value = (decimal)shown.Right;
        dialog.EdgeOption.IsChecked = !shown.FromText;
        dialog.TextOption.IsChecked = shown.FromText;
        dialog.ShowSides(current?.Edges ?? BoxEdges.None);
        (current == null ? dialog.NoneOption : current.Edges == BoxEdges.All ? dialog.BoxOption : dialog.CustomOption).IsChecked = true;
        return dialog.ShowDialog<PageBorderChoice?>(owner);
    }

    /// <summary>A width as Word lists it: ½, ¾, 1 ½, 2 ¼, 4 ½.</summary>
    private static string Fraction(double width)
    {
        var whole = Math.Floor(width);
        var part = width - whole;
        var fraction = part switch { 0.25 => "¼", 0.5 => "½", 0.75 => "¾", _ => "" };
        return whole == 0 ? fraction : fraction.Length > 0 ? $"{whole.ToString(CultureInfo.InvariantCulture)} {fraction}" : whole.ToString(CultureInfo.InvariantCulture);
    }

    private void ShowSides(BoxEdges edges)
    {
        _settingSides = true;
        TopBox.IsChecked = (edges & BoxEdges.Top) != 0;
        BottomBox.IsChecked = (edges & BoxEdges.Bottom) != 0;
        LeftBox.IsChecked = (edges & BoxEdges.Left) != 0;
        RightBox.IsChecked = (edges & BoxEdges.Right) != 0;
        _settingSides = false;
    }

    private BoxEdges Sides =>
        (TopBox.IsChecked == true ? BoxEdges.Top : 0) | (BottomBox.IsChecked == true ? BoxEdges.Bottom : 0) |
        (LeftBox.IsChecked == true ? BoxEdges.Left : 0) | (RightBox.IsChecked == true ? BoxEdges.Right : 0);

    /// <summary>None clears the sides, Box rules all four, as Word's settings do.</summary>
    private void OnSettingChanged(object? sender, RoutedEventArgs e)
    {
        if (TopBox == null || _settingSides) return;
        if (NoneOption.IsChecked == true) ShowSides(BoxEdges.None);
        else if (BoxOption.IsChecked == true) ShowSides(BoxEdges.All);
        else if (CustomOption.IsChecked == true && Sides == BoxEdges.None) ShowSides(BoxEdges.All);
    }

    /// <summary>A side turned on or off makes the setting Custom (or None, with none left), as Word's preview does.</summary>
    private void OnSideChanged(object? sender, RoutedEventArgs e)
    {
        if (_settingSides || NoneOption == null) return;
        _settingSides = true;
        var sides = Sides;
        (sides == BoxEdges.None ? NoneOption : sides == BoxEdges.All ? BoxOption : CustomOption).IsChecked = true;
        _settingSides = false;
    }

    internal PageBorderChoice Chosen
    {
        get
        {
            var apply = ApplyBox.SelectedItem as string ?? Applies[0];
            var whole = apply == Applies[0];
            var sides = Sides;
            if (sides == BoxEdges.None) return new PageBorderChoice(null, whole);
            return new PageBorderChoice(new PageBorder
            {
                Edges = sides,
                Style = (BorderStyle)Math.Max(0, StyleBox.SelectedIndex),
                Width = PageBorder.Widths[Math.Max(0, WidthBox.SelectedIndex)],
                Colour = ColourBox.SelectedIndex <= 0 ? "#000000" : WatermarkWindow.Colours[ColourBox.SelectedIndex - 1].Hex,
                FromText = TextOption.IsChecked == true,
                Top = (double)(TopMargin.Value ?? 24),
                Bottom = (double)(BottomMargin.Value ?? 24),
                Left = (double)(LeftMargin.Value ?? 24),
                Right = (double)(RightMargin.Value ?? 24),
                Pages = apply == Applies[2] ? PageBorderPages.FirstOnly : apply == Applies[3] ? PageBorderPages.AllButFirst : PageBorderPages.All,
            }, whole);
        }
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<PageBorderChoice?> ShowTextAsync(ITextScreenHost host, PageBorder? current)
    {
        var box = new TextDialog("Page Borders", 52, 11);
        var setting = box.Add(new TextRadioGroup(new[] { "_None", "_Box" }, current == null ? 0 : 1) { Column = 2, Row = 1, Across = true });
        var style = box.Add(new TextRadioGroup(Styles.Select(s => "_" + s).ToList(), (int)(current?.Style ?? BorderStyle.Single)) { Column = 2, Row = 3, Across = true });
        var fromText = box.Add(new TextCheck("Measure from te_xt", current?.FromText ?? false) { Column = 2, Row = 5 });
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        if (setting.Selected == 0) return new PageBorderChoice(null, true);
        var basis = current ?? new PageBorder();
        return new PageBorderChoice(basis with { Edges = BoxEdges.All, Style = (BorderStyle)style.Selected, FromText = fromText.IsChecked }, true);
    }
}

using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// What Page Setup collected: the page, whether it is for every section or the
/// caret's, and whether new documents should start with it.
/// </summary>
public sealed record PageSetupResult(PageSetup Setup, bool WholeDocument, bool MakeDefault);

/// <summary>
/// Paper, orientation and margins, with a live thumbnail so the effect of a
/// change is visible before committing to it.
/// </summary>
public partial class PageSetupWindow : DialogWindowBase
{
    private PageSetup _setup = PageSetup.Default;
    private bool _loading = true;

    public PageSetupWindow()
    {
        InitializeComponent();

        PaperBox.ItemsSource = PaperSize.Standard;
        PaperBox.SelectedItem = PaperSize.Letter;
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// Returns the edited setup, or null if cancelled. With more than one
    /// section, it asks whether the setup is for this section or all of them.
    /// </summary>
    public static Task<PageSetupResult?> ShowAsync(Window owner, PageSetup current, int sectionCount = 1)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, current, sectionCount);

        var dialog = new PageSetupWindow();
        dialog.Load(current);
        dialog.ApplyToPanel.IsVisible = sectionCount > 1;
        return dialog.ShowDialog<PageSetupResult?>(owner);
    }

    /// <summary>
    /// Page Setup on the text screen: paper and orientation as choices, margins
    /// in inches, and the text area recomputed as they change — the same
    /// clamping, and the same warning when margins have to give.
    /// </summary>
    private static async Task<PageSetupResult?> ShowTextAsync(ITextScreenHost host, PageSetup current, int sectionCount)
    {
        var box = new TextDialog("Page Setup", 62, 20);

        string[] paperNames = { "_Letter", "Le_gal", "_Tabloid", "_A4", "A_5", "_Executive" };
        var papers = PaperSize.Standard.ToList();
        var paperLabels = papers.Select((p, i) =>
            $"{(i < paperNames.Length ? paperNames[i] : p.Name),-10} " +
            $"{PageSetup.PointsToInches(p.Width):0.##} × {PageSetup.PointsToInches(p.Height):0.##} in").ToList();

        box.Add(TextLabel.Literal("Paper", 2, 1, bright: true));
        var paper = box.Add(new TextRadioGroup(paperLabels,
            Math.Max(0, papers.FindIndex(p => p.Name == current.Paper.Name))) { Column = 2, Row = 2 });

        box.Add(TextLabel.Literal("Orientation", 34, 1, bright: true));
        var orientation = box.Add(new TextRadioGroup(new[] { "_Portrait", "La_ndscape" },
            current.Orientation == PageOrientation.Landscape ? 1 : 0) { Column = 34, Row = 2 });

        box.Add(TextLabel.Literal("Margins (inches)", 34, 5, bright: true));
        TextField Margin(string label, double points, int row)
        {
            box.Add(new TextLabel(label) { Column = 34, Row = row });
            return box.Add(new TextField(Inches(points)) { Column = 43, Row = row, Width = 7 });
        }
        var top = Margin("T_op:", current.MarginTop, 6);
        var bottom = Margin("_Bottom:", current.MarginBottom, 7);
        var left = Margin("Le_ft:", current.MarginLeft, 8);
        var right = Margin("_Right:", current.MarginRight, 9);

        box.Add(new TextLabel("Colu_mns:") { Column = 34, Row = 11 });
        var columns = box.Add(new TextField(current.Columns.ToString(CultureInfo.CurrentCulture)) { Column = 46, Row = 11, Width = 4 });
        box.Add(new TextLabel("Spac_ing:") { Column = 34, Row = 12 });
        var spacing = box.Add(new TextField(Inches(current.ColumnSpacing)) { Column = 46, Row = 12, Width = 7 });
        var lineBetween = box.Add(new TextCheck("Line between _columns", current.LineBetween) { Column = 34, Row = 13 });

        // Column widths: Word's two-column presets, and any unequal widths a
        // file brought with it, kept as they are.
        var widthChoices = WidthChoices(current);
        box.Add(new TextLabel("Widt_hs:") { Column = 2, Row = 16 });
        var widths = box.Add(new TextRadioGroup(widthChoices, WidthChoice(current)) { Column = 11, Row = 16, Across = true });

        var area = box.Add(TextLabel.Literal("", 2, 10));
        var warning = box.Add(TextLabel.Literal("", 2, 15, bright: true));

        TextRadioGroup? applyTo = null;
        if (sectionCount > 1)
        {
            box.Add(TextLabel.Literal("Apply to", 2, 12, bright: true));
            applyTo = box.Add(new TextRadioGroup(new[] { "This _section", "_Whole document" }) { Column = 12, Row = 12 });
        }
        var makeDefault = box.Add(new TextCheck("Make this the _default for new documents", false) { Column = 2, Row = 14 });

        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));

        PageSetup Proposed()
        {
            static double Read(TextField field, double fallback)
            {
                var text = field.Text.Trim();
                if (text.Length == 0) return fallback;
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var inches) &&
                    !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out inches))
                    return fallback;
                return PageSetup.InchesToPoints(Math.Max(0, inches));
            }

            return new PageSetup
            {
                Paper = papers[paper.Selected],
                Orientation = orientation.Selected == 1 ? PageOrientation.Landscape : PageOrientation.Portrait,
                MarginTop = Read(top, current.MarginTop),
                MarginBottom = Read(bottom, current.MarginBottom),
                MarginLeft = Read(left, current.MarginLeft),
                MarginRight = Read(right, current.MarginRight),
                Columns = int.TryParse(columns.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var count) ? count : current.Columns,
                ColumnSpacing = Read(spacing, current.ColumnSpacing),
                LineBetween = lineBetween.IsChecked,
                ColumnShares = SharesFor(widths.Selected, current),
            };
        }

        void Refresh()
        {
            var proposed = Proposed();
            var clamped = proposed.Sanitized();
            area.Text = $"Text area {PageSetup.PointsToInches(clamped.ContentWidth):0.##} × " +
                        $"{PageSetup.PointsToInches(clamped.ContentHeight):0.##} in" + ColumnsNote(clamped);
            warning.Text = SameMargins(proposed, clamped) ? "" : "Margins were reduced to leave room for text.";
        }

        paper.SelectionChanged += _ => Refresh();
        orientation.SelectionChanged += _ => Refresh();
        widths.SelectionChanged += _ => Refresh();
        foreach (var field in new[] { top, bottom, left, right, columns, spacing }) field.TextChanged += _ => Refresh();
        Refresh();

        return await host.ShowTextDialogAsync(box) == "ok"
            ? new PageSetupResult(Proposed().Sanitized(), applyTo?.Selected == 1, makeDefault.IsChecked)
            : null;
    }

    private void Load(PageSetup setup)
    {
        _loading = true;
        _setup = setup;

        PaperBox.SelectedItem = PaperSize.Standard.FirstOrDefault(
            p => p.Name == setup.Paper.Name) ?? PaperSize.Letter;

        PortraitBox.IsChecked = setup.Orientation == PageOrientation.Portrait;
        LandscapeBox.IsChecked = setup.Orientation == PageOrientation.Landscape;

        MarginTopBox.Text = Inches(setup.MarginTop);
        MarginBottomBox.Text = Inches(setup.MarginBottom);
        MarginLeftBox.Text = Inches(setup.MarginLeft);
        MarginRightBox.Text = Inches(setup.MarginRight);

        ColumnsBox.Value = setup.Columns;
        ColumnSpacingBox.Text = Inches(setup.ColumnSpacing);
        LineBetweenBox.IsChecked = setup.LineBetween;
        _original = setup;
        if (WidthChoices(setup).Length > 3) ColumnWidthsBox.Items.Add(new ComboBoxItem { Content = "As the file had them" });
        ColumnWidthsBox.SelectedIndex = WidthChoice(setup);

        _loading = false;
        Refresh();
    }

    private static string Inches(double points) =>
        PageSetup.PointsToInches(points).ToString("0.##", CultureInfo.CurrentCulture);

    /// <summary>
    /// Reads a margin box. Blank or unparseable text keeps the previous value
    /// rather than snapping to zero while the user is mid-edit.
    /// </summary>
    private static double ReadMargin(TextBox box, double fallbackPoints)
    {
        var text = box.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return fallbackPoints;

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var inches) &&
            !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out inches))
            return fallbackPoints;

        return PageSetup.InchesToPoints(Math.Max(0, inches));
    }

    private void OnPaperChanged(object? sender, SelectionChangedEventArgs e) => Refresh();
    private void OnOrientationChanged(object? sender, RoutedEventArgs e) => Refresh();
    private void OnMarginChanged(object? sender, TextChangedEventArgs e) => Refresh();
    private void OnColumnsChanged(object? sender, NumericUpDownValueChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (_loading) return;

        var paper = PaperBox.SelectedItem as PaperSize ?? PaperSize.Letter;

        var proposed = new PageSetup
        {
            Paper = paper,
            Orientation = LandscapeBox.IsChecked == true
                ? PageOrientation.Landscape
                : PageOrientation.Portrait,
            MarginTop = ReadMargin(MarginTopBox, _setup.MarginTop),
            MarginBottom = ReadMargin(MarginBottomBox, _setup.MarginBottom),
            MarginLeft = ReadMargin(MarginLeftBox, _setup.MarginLeft),
            MarginRight = ReadMargin(MarginRightBox, _setup.MarginRight),
            Columns = (int)Math.Round(ColumnsBox.Value ?? 1),
            ColumnSpacing = ReadMargin(ColumnSpacingBox, _setup.ColumnSpacing),
            LineBetween = LineBetweenBox.IsChecked == true,
            ColumnShares = SharesFor(Math.Max(0, ColumnWidthsBox.SelectedIndex), _original),
        };

        var clamped = proposed.Sanitized();

        WarningText.Text = SameMargins(proposed, clamped)
            ? ""
            : "Margins were reduced to leave room for text.";

        _setup = clamped;

        SizeText.Text =
            $"{PageSetup.PointsToInches(clamped.PageWidth):0.##} × " +
            $"{PageSetup.PointsToInches(clamped.PageHeight):0.##} in";
        AreaText.Text =
            $"Text area {PageSetup.PointsToInches(clamped.ContentWidth):0.##} × " +
            $"{PageSetup.PointsToInches(clamped.ContentHeight):0.##} in" + ColumnsNote(clamped);

        DrawPreview(clamped);
    }

    /// <summary>", in 2 columns of 3 in" when there is more than one; for unequal ones, each width.</summary>
    private static string ColumnsNote(PageSetup setup) =>
        setup.Columns <= 1 ? "" :
        setup.HasUnequalColumns
            ? $", in {setup.Columns} columns of {string.Join(" and ", setup.ColumnWidths().Select(w => PageSetup.PointsToInches(w).ToString("0.##", CultureInfo.CurrentCulture)))} in"
            : $", in {setup.Columns} columns of {PageSetup.PointsToInches(setup.ColumnWidth):0.##} in";

    /// <summary>The page the dialog opened with, whose own unequal widths can be kept.</summary>
    private PageSetup _original = PageSetup.Default;

    /// <summary>
    /// The width choices: equal, Word's two presets (narrow left or right,
    /// for two columns), and — when the page came with other unequal widths —
    /// keeping those.
    /// </summary>
    private static string[] WidthChoices(PageSetup setup) =>
        setup.HasUnequalColumns && WidthChoice(setup) == 3
            ? new[] { "Equal", "Narrow left", "Narrow right", "As the file had them" }
            : new[] { "Equal", "Narrow left", "Narrow right" };

    private static int WidthChoice(PageSetup setup) =>
        !setup.HasUnequalColumns ? 0
        : setup.ColumnShares!.SameProportions(PageSetup.NarrowLeft) ? 1
        : setup.ColumnShares.SameProportions(PageSetup.NarrowRight) ? 2
        : 3;

    /// <summary>The shares for a choice; a preset for anything but two columns falls back to equal when sanitised.</summary>
    private static ColumnShares? SharesFor(int choice, PageSetup original) => choice switch
    {
        1 => PageSetup.NarrowLeft,
        2 => PageSetup.NarrowRight,
        3 => original.ColumnShares,
        _ => null,
    };

    private static bool SameMargins(PageSetup a, PageSetup b) =>
        Math.Abs(a.MarginTop - b.MarginTop) < 0.01 &&
        Math.Abs(a.MarginBottom - b.MarginBottom) < 0.01 &&
        Math.Abs(a.MarginLeft - b.MarginLeft) < 0.01 &&
        Math.Abs(a.MarginRight - b.MarginRight) < 0.01;

    /// <summary>Draws the sheet and its text area to scale inside the thumbnail box.</summary>
    private void DrawPreview(PageSetup setup)
    {
        PreviewCanvas.Children.Clear();

        const double box = 110;
        var scale = Math.Min(box / setup.PageWidth, box / setup.PageHeight);

        var w = setup.PageWidth * scale;
        var h = setup.PageHeight * scale;
        var x = (box - w) / 2;
        var y = (box - h) / 2;

        var sheet = new Rectangle
        {
            Width = w,
            Height = h,
            Fill = Brushes.White,
            Stroke = new SolidColorBrush(Color.Parse("#555555")),
            StrokeThickness = 1,
        };
        Canvas.SetLeft(sheet, x);
        Canvas.SetTop(sheet, y);
        PreviewCanvas.Children.Add(sheet);

        var area = new Rectangle
        {
            Width = Math.Max(1, setup.ContentWidth * scale),
            Height = Math.Max(1, setup.ContentHeight * scale),
            Fill = new SolidColorBrush(Color.Parse("#0078D4"), 0.18),
            Stroke = new SolidColorBrush(Color.Parse("#0078D4"), 0.7),
            StrokeThickness = 1,
            StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 2, 2 },
        };
        Canvas.SetLeft(area, x + setup.MarginLeft * scale);
        Canvas.SetTop(area, y + setup.MarginTop * scale);
        PreviewCanvas.Children.Add(area);

        // The gaps between columns, as white bands down the text area.
        var lefts = setup.ColumnLefts();
        for (var c = 1; c < setup.Columns; c++)
        {
            var gap = new Rectangle
            {
                Width = Math.Max(1, setup.ColumnSpacing * scale),
                Height = Math.Max(1, setup.ContentHeight * scale),
                Fill = Brushes.White,
            };
            Canvas.SetLeft(gap, x + (setup.MarginLeft + lefts[c] - setup.ColumnSpacing) * scale);
            Canvas.SetTop(gap, y + setup.MarginTop * scale);
            PreviewCanvas.Children.Add(gap);
        }
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        Refresh();
        Close(new PageSetupResult(
            _setup,
            ApplyToPanel.IsVisible && WholeDocumentBox.IsChecked == true,
            MakeDefaultBox.IsChecked == true));
    }
}

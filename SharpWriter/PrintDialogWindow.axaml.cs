using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Printer, page range, copies, and how the pages go on the sheet: both sides,
/// colour, pages per sheet, scale. Themed like the rest of the app rather than
/// using the OS dialog, which would not follow the phosphor palettes and would
/// pull WinForms into an Avalonia process. Properties opens the driver's own
/// dialog for whatever else the printer offers (trays, quality, finishing).
/// </summary>
public partial class PrintDialogWindow : DialogWindowBase
{
    private int _pageCount = 1;

    /// <summary>Settings from the driver's Properties dialog, for the printer now chosen.</summary>
    private byte[]? _driverSettings;

    public PrintDialogWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>Returns the chosen job, or null if cancelled.</summary>
    public static Task<PrintJob?> ShowAsync(Window owner, int pageCount)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, owner, pageCount);

        var dialog = new PrintDialogWindow();
        dialog.Load(pageCount);
        return dialog.ShowDialog<PrintJob?>(owner);
    }

    /// <summary>The summary under the options: how many pages, on how many sheets.</summary>
    internal static string Summary(int pageCount, int from, int to, PrintPageSet set, int perSheet)
    {
        var pages = PrintLayout.PagesToPrint(from, to, set).Count;
        var text = pages == pageCount
            ? $"{pageCount} page{(pageCount == 1 ? "" : "s")}"
            : $"{pages} of {pageCount} pages";
        if (perSheet > 1)
        {
            var sheets = (pages + perSheet - 1) / perSheet;
            text += $", on {sheets} sheet{(sheets == 1 ? "" : "s")}";
        }
        return text;
    }

    /// <summary>
    /// Print on the text screen: the printers as a list, the range, the copies,
    /// and the layout options as rows of choices. The same Windows-only rule and
    /// the same messages when printing cannot happen; Print stays disabled then.
    /// </summary>
    private static async Task<PrintJob?> ShowTextAsync(ITextScreenHost host, Window owner, int pageCount)
    {
        pageCount = Math.Max(1, pageCount);
        var box = new TextDialog("Print", 68, 22);

        IReadOnlyList<string> printers = Array.Empty<string>();
        string? problem = null;
        var selected = 0;

        if (!OperatingSystem.IsWindows())
        {
            problem = "Printing is only wired up on Windows. Use Export as PDF.";
        }
        else
        {
            try
            {
                printers = DocumentPrinter.InstalledPrinters();
                var preferred = DocumentPrinter.DefaultPrinter();
                selected = preferred != null ? Math.Max(0, printers.ToList().IndexOf(preferred)) : 0;
                if (printers.Count == 0) problem = "No printers are installed.";
            }
            catch (Exception ex)
            {
                problem = $"Could not list printers: {ex.Message}";
            }
        }

        box.Add(new TextLabel("Prin_ter:") { Column = 2, Row = 1 });
        var list = box.Add(new TextList(printers, selected) { Column = 2, Row = 2, Width = 44, Height = 4 });
        var properties = box.Add(new TextButton("_Properties", "properties") { Column = 48, Row = 2 });

        var range = box.Add(new TextRadioGroup(new[] { "_All pages", "Pa_ges" }) { Column = 2, Row = 7, Across = true });
        box.Add(new TextLabel("_From:") { Column = 33, Row = 7 });
        var from = box.Add(new TextField("1") { Column = 39, Row = 7, Width = 5 });
        box.Add(new TextLabel("T_o:") { Column = 46, Row = 7 });
        var to = box.Add(new TextField(pageCount.ToString(CultureInfo.CurrentCulture)) { Column = 50, Row = 7, Width = 5 });
        box.Add(new TextLabel("_Which:") { Column = 2, Row = 8 });
        var pageSet = box.Add(new TextRadioGroup(new[] { "Every page", "Odd only", "Even only" }) { Column = 13, Row = 8, Across = true });

        box.Add(new TextLabel("_Copies:") { Column = 2, Row = 10 });
        var copies = box.Add(new TextField("1") { Column = 13, Row = 10, Width = 4 });
        var collate = box.Add(new TextCheck("Co_llate", true) { Column = 20, Row = 10 });
        var asImage = box.Add(new TextCheck("As an _image", false) { Column = 36, Row = 10 });

        box.Add(new TextLabel("Two-_sided:") { Column = 2, Row = 12 });
        var duplex = box.Add(new TextRadioGroup(new[] { "One side", "Long edge", "Short edge" }) { Column = 13, Row = 12, Across = true });
        box.Add(new TextLabel("Colo_ur:") { Column = 2, Row = 13 });
        var colour = box.Add(new TextRadioGroup(new[] { "Colour", "Greyscale" }) { Column = 13, Row = 13, Across = true });
        box.Add(new TextLabel("Per s_heet:") { Column = 2, Row = 14 });
        var perSheet = box.Add(new TextRadioGroup(PrintLayout.PagesPerSheetChoices.Select(n => n.ToString(CultureInfo.InvariantCulture)))
                               { Column = 13, Row = 14, Across = true });
        box.Add(new TextLabel("Si_ze:") { Column = 2, Row = 15 });
        var scale = box.Add(new TextRadioGroup(new[] { "Actual", "Fit", "Percent" }) { Column = 13, Row = 15, Across = true });
        var percent = box.Add(new TextField("100") { Column = 47, Row = 15, Width = 4 });
        box.Add(TextLabel.Literal("%", 52, 15));

        var summary = box.Add(TextLabel.Literal("", 2, 17));
        box.Add(TextLabel.Literal(problem ?? "", 2, 18, bright: true));

        var buttons = box.Buttons(("Print", "print", true, false), ("Cancel", "cancel", false, true));
        buttons[0].Enabled = problem == null;
        properties.Enabled = problem == null;

        byte[]? driverSettings = null;

        string Printer() => list.Selected < printers.Count ? printers[list.Selected] : "";

        // What the printer offers, and its own settings as the starting point.
        void ShowCapabilities()
        {
            if (problem != null || !OperatingSystem.IsWindows()) return;
            var caps = DocumentPrinter.Capabilities(Printer(), driverSettings);
            duplex.Enabled = true;
            duplex.Select(caps.CanDuplex ? (int)caps.Duplex : 0);
            duplex.Enabled = caps.CanDuplex;
            colour.Enabled = true;
            colour.Select(caps.Color ? 0 : 1);
            colour.Enabled = caps.SupportsColor;
            collate.IsChecked = caps.Collate;
        }

        int Page(TextField field, int fallback) =>
            int.TryParse(field.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var v)
                ? Math.Clamp(v, 1, pageCount) : fallback;

        (int From, int To) Range()
        {
            if (range.Selected == 0) return (1, pageCount);
            var f = Page(from, 1);
            var t = Page(to, pageCount);
            return (f, Math.Max(f, t));
        }

        void ShowSummary()
        {
            var (f, t) = Range();
            scale.Enabled = perSheet.Selected == 0;   // several to a sheet always fit
            summary.Text = Summary(pageCount, f, t, (PrintPageSet)pageSet.Selected, PrintLayout.PagesPerSheetChoices[perSheet.Selected]);
        }

        range.SelectionChanged += _ => ShowSummary();
        pageSet.SelectionChanged += _ => ShowSummary();
        perSheet.SelectionChanged += _ => ShowSummary();
        from.TextChanged += _ => { if (range.Selected == 0) range.Select(1); ShowSummary(); };
        to.TextChanged += _ => { if (range.Selected == 0) range.Select(1); ShowSummary(); };
        percent.TextChanged += _ => { if (scale.Enabled && scale.Selected != 2) scale.Select(2); };
        list.SelectionChanged += _ => { driverSettings = null; ShowCapabilities(); };

        // Properties opens the driver's own dialog and stays.
        box.OnButton = id =>
        {
            if (id != "properties") return true;
            if (OperatingSystem.IsWindows() && Printer() is { Length: > 0 } name)
            {
                var handle = owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (DocumentPrinter.EditDriverSettings(handle, name, driverSettings) is { } changed)
                {
                    driverSettings = changed;
                    ShowCapabilities();
                }
            }
            return false;
        };

        ShowCapabilities();
        ShowSummary();

        if (await host.ShowTextDialogAsync(box) != "print" || problem != null) return null;

        var (first, last) = Range();
        var count = int.TryParse(copies.Text.Trim(), out var parsed) ? Math.Clamp(parsed, 1, 99) : 1;
        var percentValue = int.TryParse(percent.Text.Trim(), out var p) ? Math.Clamp(p, 10, 400) : 100;
        return new PrintJob
        {
            PrinterName = Printer(),
            Copies = count,
            FromPage = first,
            ToPage = last,
            PageSet = (PrintPageSet)pageSet.Selected,
            Collate = collate.IsChecked,
            Duplex = duplex.Enabled ? (DuplexMode)duplex.Selected : null,
            Greyscale = colour.Selected == 1,
            PagesPerSheet = PrintLayout.PagesPerSheetChoices[perSheet.Selected],
            Scale = (PrintScale)scale.Selected,
            ScalePercent = percentValue,
            DriverSettings = driverSettings,
            AsImage = asImage.IsChecked,
        };
    }

    private void Load(int pageCount)
    {
        _pageCount = Math.Max(1, pageCount);

        ToBox.Text = _pageCount.ToString(CultureInfo.CurrentCulture);
        FromBox.IsEnabled = false;
        ToBox.IsEnabled = false;

        // Tested with OperatingSystem.IsWindows() rather than a wrapper, so the
        // platform-compatibility analyzer can see the guard.
        if (!OperatingSystem.IsWindows())
        {
            PrinterBox.IsEnabled = false;
            PrintButton.IsEnabled = false;
            PropertiesButton.IsEnabled = false;
            WarningText.Text =
                "Printing is only wired up on Windows. Use File ▸ Export as PDF instead.";
            WarningText.IsVisible = true;
        }
        else
        {
            try
            {
                var printers = DocumentPrinter.InstalledPrinters();
                PrinterBox.ItemsSource = printers;

                var preferred = DocumentPrinter.DefaultPrinter();
                PrinterBox.SelectedItem = preferred != null && printers.Contains(preferred)
                    ? preferred
                    : printers.FirstOrDefault();

                if (printers.Count == 0)
                {
                    PrintButton.IsEnabled = false;
                    PropertiesButton.IsEnabled = false;
                    WarningText.Text = "No printers are installed.";
                    WarningText.IsVisible = true;
                }
            }
            catch (Exception ex)
            {
                PrintButton.IsEnabled = false;
                PropertiesButton.IsEnabled = false;
                WarningText.Text = $"Could not list printers: {ex.Message}";
                WarningText.IsVisible = true;
            }
        }

        ShowCapabilities();
        UpdateState();
    }

    private string Printer() => PrinterBox.SelectedItem as string ?? "";

    /// <summary>The chosen printer's duplex and colour, and its own settings as the starting point.</summary>
    private void ShowCapabilities()
    {
        if (!OperatingSystem.IsWindows() || Printer().Length == 0) return;

        try
        {
            var caps = DocumentPrinter.Capabilities(Printer(), _driverSettings);
            DuplexBox.SelectedIndex = caps.CanDuplex ? (int)caps.Duplex : 0;
            DuplexBox.IsEnabled = caps.CanDuplex;
            ToolTip.SetTip(DuplexBox, caps.CanDuplex ? null : "This printer prints on one side only.");
            ColorBox.SelectedIndex = caps.Color ? 0 : 1;
            ColorBox.IsEnabled = caps.SupportsColor;
            CollateBox.IsChecked = caps.Collate;
        }
        catch
        {
            // A printer that cannot be asked keeps the dialog's choices.
        }
    }

    private void OnPrinterChanged(object? sender, SelectionChangedEventArgs e)
    {
        // Driver settings belong to one printer.
        _driverSettings = null;
        ShowCapabilities();
    }

    private void OnProperties(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows() || Printer().Length == 0) return;

        try
        {
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (DocumentPrinter.EditDriverSettings(handle, Printer(), _driverSettings) is { } changed)
            {
                _driverSettings = changed;
                ShowCapabilities();
            }
        }
        catch (Exception ex)
        {
            WarningText.Text = $"Could not open the printer's properties: {ex.Message}";
            WarningText.IsVisible = true;
        }
    }

    private void OnRangeChanged(object? sender, RoutedEventArgs e)
    {
        var custom = RangeBox.IsChecked == true;
        FromBox.IsEnabled = custom;
        ToBox.IsEnabled = custom;
        UpdateState();
    }

    private void OnRangeValueChanged(object? sender, TextChangedEventArgs e) => UpdateState();

    private void OnOptionChanged(object? sender, SelectionChangedEventArgs e) => UpdateState();

    private (int From, int To) Range()
    {
        if (RangeBox.IsChecked != true) return (1, _pageCount);

        var from = ParsePage(FromBox.Text, 1);
        var to = ParsePage(ToBox.Text, _pageCount);

        if (to < from) to = from;
        return (from, to);
    }

    private int ParsePage(string? text, int fallback)
    {
        if (int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var value))
            return Math.Clamp(value, 1, _pageCount);
        return fallback;
    }

    private int PerSheet => PrintLayout.PagesPerSheetChoices[Math.Clamp(PerSheetBox.SelectedIndex, 0, PrintLayout.PagesPerSheetChoices.Count - 1)];

    /// <summary>The summary, and which options apply: several to a sheet always fit, so scale goes.</summary>
    private void UpdateState()
    {
        // Selection events can arrive while the XAML is still loading.
        if (SummaryText == null || ScaleBox == null || PercentBox == null || PageSetBox == null) return;

        ScaleBox.IsEnabled = PerSheet == 1;
        PercentBox.IsEnabled = PerSheet == 1 && ScaleBox.SelectedIndex == (int)PrintScale.Custom;

        var (from, to) = Range();
        SummaryText.Text = Summary(_pageCount, from, to, (PrintPageSet)Math.Max(0, PageSetBox.SelectedIndex), PerSheet);
    }

    private void OnPrint(object? sender, RoutedEventArgs e)
    {
        var (from, to) = Range();

        var copies = 1;
        if (int.TryParse(CopiesBox.Text?.Trim(), out var parsed))
            copies = Math.Clamp(parsed, 1, 99);

        var percent = int.TryParse(PercentBox.Text?.Trim(), out var p) ? Math.Clamp(p, 10, 400) : 100;

        Close(new PrintJob
        {
            PrinterName = Printer(),
            Copies = copies,
            FromPage = from,
            ToPage = to,
            PageSet = (PrintPageSet)Math.Max(0, PageSetBox.SelectedIndex),
            Collate = CollateBox.IsChecked == true,
            Duplex = DuplexBox.IsEnabled ? (DuplexMode)Math.Max(0, DuplexBox.SelectedIndex) : null,
            Greyscale = ColorBox.SelectedIndex == 1,
            PagesPerSheet = PerSheet,
            Scale = (PrintScale)Math.Max(0, ScaleBox.SelectedIndex),
            ScalePercent = percent,
            DriverSettings = _driverSettings,
            AsImage = ImageBox.IsChecked == true,
        });
    }
}

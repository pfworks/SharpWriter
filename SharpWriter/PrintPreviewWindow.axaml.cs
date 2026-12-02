using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>
/// Paged WYSIWYG preview. It drives a second <see cref="DocumentEditor"/> in
/// page view rather than re-implementing pagination, so what it shows is
/// produced by exactly the same layout code as the editor and the printer.
/// </summary>
public partial class PrintPreviewWindow : DialogWindowBase
{
    private int _page = 1;

    public PrintPreviewWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(false);

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    /// <summary>
    /// Shows the preview. Returns true when the user asked to print from it,
    /// so the caller can go straight on to the print dialog.
    /// </summary>
    public static Task<bool> ShowAsync(Window owner, TextDocument document, ThemePalette palette)
    {
        var dialog = new PrintPreviewWindow();
        dialog.Configure(document, palette);
        return dialog.ShowDialog<bool>(owner);
    }

    private void Configure(TextDocument document, ThemePalette palette)
    {
        // The pages are the document's own, section by section.
        Preview.Document = document;
        var sections = document.Sections();
        var setup = sections[0].Setup;

        // Preview shows the printed result, so it uses print colours — black on
        // white — not the editing palette. A phosphor theme is a screen
        // affordance, not something the printer is going to reproduce.
        Preview.Foreground = Brushes.Black;
        Preview.PageBackground = Brushes.White;
        Preview.Background = Brushes.White;
        Preview.DeskBackground = new SolidColorBrush(Color.Parse(palette.Desk));
        Preview.PageBorder = new SolidColorBrush(Color.Parse("#555555"));
        Preview.ShowMarginGuides = false;

        PreviewScroller.Background = Preview.DeskBackground;

        SetupLabel.Text = sections.Count > 1
            ? $"{sections.Count} sections · first: {setup.Paper.Name} {setup.Orientation}"
            : $"{setup.Paper.Name} · {setup.Orientation} · " +
              $"{PageSetup.PointsToInches(setup.MarginLeft):0.##}\" margins";

        Opened += (_, _) =>
        {
            FitPage();
            UpdateLabels();
        };
    }

    // ========================================
    // NAVIGATION
    // ========================================

    private int PageCount => Math.Max(1, Preview.PageCount);

    private void GoTo(int page)
    {
        _page = Math.Clamp(page, 1, PageCount);
        Preview.ScrollToPage(_page);
        UpdateLabels();
    }

    private void OnFirstPage(object? sender, RoutedEventArgs e) => GoTo(1);
    private void OnPreviousPage(object? sender, RoutedEventArgs e) => GoTo(_page - 1);
    private void OnNextPage(object? sender, RoutedEventArgs e) => GoTo(_page + 1);
    private void OnLastPage(object? sender, RoutedEventArgs e) => GoTo(PageCount);

    // ========================================
    // ZOOM
    // ========================================

    private void SetZoom(double zoom)
    {
        Preview.Zoom = Math.Clamp(zoom, 0.1, 5.0);
        UpdateLabels();
    }

    private void OnZoomIn(object? sender, RoutedEventArgs e) => SetZoom(Preview.Zoom + 0.1);
    private void OnZoomOut(object? sender, RoutedEventArgs e) => SetZoom(Preview.Zoom - 0.1);

    private void FitPage() =>
        SetZoom(Preview.ZoomToFitPage(PreviewScroller.Viewport.Width, PreviewScroller.Viewport.Height));

    private void OnFitPage(object? sender, RoutedEventArgs e) => FitPage();

    private void OnFitWidth(object? sender, RoutedEventArgs e) =>
        SetZoom(Preview.ZoomToFitWidth(PreviewScroller.Viewport.Width));

    private void UpdateLabels()
    {
        PageLabel.Text = $"Page {_page} of {PageCount}";
        ZoomLabel.Text = $"{(int)Math.Round(Preview.Zoom * 100)}%";
    }

    /// <summary>Closes with true so the caller opens the print dialog next.</summary>
    private void OnPrint(object? sender, RoutedEventArgs e) => Close(true);
}

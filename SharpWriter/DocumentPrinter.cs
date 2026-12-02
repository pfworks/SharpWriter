using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>What the print dialog collected.</summary>
public sealed record PrintJob
{
    public string PrinterName { get; init; } = "";
    public int Copies { get; init; } = 1;

    /// <summary>1-based, inclusive. Null means the whole document.</summary>
    public int? FromPage { get; init; }
    public int? ToPage { get; init; }

    /// <summary>Every page of the range, or the odd or even ones.</summary>
    public PrintPageSet PageSet { get; init; } = PrintPageSet.All;

    /// <summary>Null leaves the printer's own setting.</summary>
    public DuplexMode? Duplex { get; init; }

    /// <summary>With several copies: each copy whole, rather than each page's copies together.</summary>
    public bool Collate { get; init; } = true;

    public bool Greyscale { get; init; }

    public PrintScale Scale { get; init; } = PrintScale.ActualSize;

    /// <summary>For <see cref="PrintScale.Custom"/>: a percentage of actual size, 10 to 400.</summary>
    public int ScalePercent { get; init; } = 100;

    /// <summary>One of <see cref="PrintLayout.PagesPerSheetChoices"/>.</summary>
    public int PagesPerSheet { get; init; } = 1;

    /// <summary>
    /// The driver's own settings from its Properties dialog (a DEVMODE: tray,
    /// quality, finishing…), for <see cref="PrinterName"/> only. The options
    /// above are applied over them; the document's paper and orientation
    /// over both.
    /// </summary>
    public byte[]? DriverSettings { get; init; }

    /// <summary>
    /// For printing a picture of each page, at <see cref="Dpi"/>: the way #Writer
    /// printed before 0.17, kept for a printer that mishandles text sent as
    /// text. Otherwise the pages go as vectors, and fall back to pictures only
    /// when they must.
    /// </summary>
    public bool AsImage { get; init; }

    public int Dpi { get; init; } = 300;

    /// <summary>
    /// Write the job to this file instead of prompting. Drivers that normally
    /// ask for a filename — "Microsoft Print to PDF" — take it silently.
    /// </summary>
    public string? OutputFile { get; init; }
}

/// <summary>
/// Sends a document to a printer.
///
/// Avalonia has no printing API, so the pages are the editor's own layout —
/// the printout matches the preview — drawn by Skia. They go as vectors (an
/// XPS document, DocumentPrinter.Vector.cs) when they can: text as text, at
/// the printer's own resolution. Otherwise, or when asked, each page is a
/// 300dpi picture handed to System.Drawing.Printing.
/// </summary>
public static partial class DocumentPrinter
{
    /// <summary>Printing is wired up for Windows only; callers fall back elsewhere.</summary>
    public static bool IsSupported => OperatingSystem.IsWindows();

    [SupportedOSPlatform("windows")]
    public static IReadOnlyList<string> InstalledPrinters()
    {
        var names = new List<string>();
        foreach (string name in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
            names.Add(name);
        return names;
    }

    [SupportedOSPlatform("windows")]
    public static string? DefaultPrinter()
    {
        try
        {
            var settings = new System.Drawing.Printing.PrinterSettings();
            return string.IsNullOrEmpty(settings.PrinterName) ? null : settings.PrinterName;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>A control that draws exactly one page of a prepared editor.</summary>
    private sealed class PageVisual : Control
    {
        public DocumentEditor Source = null!;
        public int PageIndex;

        public override void Render(DrawingContext context) =>
            Source.RenderPageForPrint(context, PageIndex);
    }

    /// <summary>
    /// Renders one page to a bitmap at the prepared scale. The caller disposes
    /// it: a Letter sheet at 300dpi is ~33MB, so they cannot be held onto.
    /// </summary>
    private static RenderTargetBitmap RenderPage(DocumentEditor source, int pageIndex, Size pixelSize)
    {
        var visual = new PageVisual { Source = source, PageIndex = pageIndex };

        var width = Math.Max(1, (int)Math.Ceiling(pixelSize.Width));
        var height = Math.Max(1, (int)Math.Ceiling(pixelSize.Height));

        visual.Measure(new Size(width, height));
        visual.Arrange(new Rect(0, 0, width, height));

        var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        bitmap.Render(visual);
        return bitmap;
    }

    /// <summary>
    /// Prints the document. Runs on the UI thread because rendering does.
    /// Returns the number of pages sent.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static int Print(TextDocument document, PrintJob job)
    {
        if (!job.AsImage && PrintVector(document, job) is { } sent) return sent;
        return PrintImages(document, job);
    }

    /// <summary>Each page as a picture at the job's resolution, through System.Drawing.Printing.</summary>
    [SupportedOSPlatform("windows")]
    private static int PrintImages(TextDocument document, PrintJob job)
    {
        // A throwaway editor, so printing never disturbs the one on screen
        // (its zoom, view mode and layout would all be trampled). The page
        // setup is the document's own, section by section.
        var source = new DocumentEditor
        {
            Document = document,
            Foreground = Brushes.Black,
            PageBackground = Brushes.White,
            Background = Brushes.White,
            ShowMarginGuides = false,
        };

        var pageCount = source.PrepareForPrint(job.Dpi);

        var from = Math.Clamp(job.FromPage ?? 1, 1, pageCount);
        var to = Math.Clamp(job.ToPage ?? pageCount, from, pageCount);

        var pages = PrintLayout.PagesToPrint(from, to, job.PageSet);
        if (pages.Count == 0) return 0;

        var perSheet = PrintLayout.PagesPerSheetChoices.Contains(job.PagesPerSheet) ? job.PagesPerSheet : 1;
        var sheets = PrintLayout.Sheets(pages, perSheet);

        using var printDocument = new System.Drawing.Printing.PrintDocument();
        printDocument.DocumentName = "#Writer document";

        var settings = printDocument.PrinterSettings;
        if (!string.IsNullOrEmpty(job.PrinterName))
            settings.PrinterName = job.PrinterName;

        // The driver's own settings first; everything chosen in our dialog over them.
        if (job.DriverSettings is { Length: > 0 } driver)
            ApplyDriverSettings(settings, printDocument.DefaultPageSettings, driver);

        settings.Copies = (short)Math.Clamp(job.Copies, 1, 99);
        settings.Collate = job.Collate;
        if (job.Duplex is { } duplex && settings.CanDuplex)
            settings.Duplex = DriverDuplex(duplex);
        printDocument.DefaultPageSettings.Color = !job.Greyscale && settings.SupportsColor;

        if (!string.IsNullOrEmpty(job.OutputFile))
        {
            settings.PrintToFile = true;
            settings.PrintFileName = job.OutputFile;
        }

        // The rendered bitmap is the whole page, margins included, so the
        // driver must not add its own.
        printDocument.OriginAtMargins = false;

        var sheet = 0;

        // Each sheet in the paper and orientation of its first page's
        // section: asked for before every sheet, since sections can differ.
        // Two or six to a sheet turn the sheet.
        printDocument.QueryPageSettings += (_, e) =>
        {
            var setup = source.PageSetupOf(sheets[sheet][0] - 1);
            e.PageSettings.Landscape = PrintLayout.SheetLandscape(setup.Orientation == PageOrientation.Landscape, perSheet);
            e.PageSettings.Color = !job.Greyscale && settings.SupportsColor;
            if (PaperFor(e.PageSettings.PrinterSettings, setup.Paper) is { } paper)
                e.PageSettings.PaperSize = paper;
        };

        printDocument.PrintPage += (_, e) =>
        {
            var graphics = e.Graphics;
            if (graphics != null)
            {
                // Graphics starts at the printable area, not the paper edge;
                // the sheet's own coordinates are from the paper edge.
                var hardX = e.PageSettings.HardMarginX;
                var hardY = e.PageSettings.HardMarginY;
                var clip = graphics.VisibleClipBounds;
                var printable = new SheetRect(hardX, hardY, clip.Width, clip.Height);
                var paper = (Width: (double)e.PageBounds.Width, Height: (double)e.PageBounds.Height);

                var onSheet = sheets[sheet];
                var sizes = new List<(double Width, double Height)>();
                foreach (var page in onSheet)
                {
                    var setup = source.PageSetupOf(page - 1);
                    sizes.Add((setup.PageWidth * 100 / PageSetup.PointsPerInch, setup.PageHeight * 100 / PageSetup.PointsPerInch));
                }

                var places = PrintLayout.Place(sizes, paper, printable, job.Scale, job.ScalePercent, perSheet);

                // Smooth the 300dpi page as it is scaled to the sheet.
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;

                for (var i = 0; i < places.Count; i++)
                {
                    using var bitmap = RenderPage(source, onSheet[i] - 1, source.PrintPageSizeOf(onSheet[i] - 1));
                    using var stream = new MemoryStream();
                    bitmap.Save(stream);
                    stream.Position = 0;
                    using var image = System.Drawing.Image.FromStream(stream);

                    var place = places[i];
                    var target = new System.Drawing.RectangleF(
                        (float)(place.X - hardX), (float)(place.Y - hardY), (float)place.Width, (float)place.Height);

                    if (job.Greyscale) DrawGreyscale(graphics, image, target);
                    else graphics.DrawImage(image, target);

                    // A thin frame round each page when several share a sheet, to show where one ends.
                    if (perSheet > 1)
                        graphics.DrawRectangle(System.Drawing.Pens.Gray, target.X, target.Y, target.Width, target.Height);
                }
            }

            sheet++;
            e.HasMorePages = sheet < sheets.Count;
        };

        printDocument.Print();
        return pages.Count;
    }

    [SupportedOSPlatform("windows")]
    private static System.Drawing.Printing.Duplex DriverDuplex(DuplexMode mode) => mode switch
    {
        DuplexMode.LongEdge => System.Drawing.Printing.Duplex.Vertical,     // DMDUP_VERTICAL: long-edge binding
        DuplexMode.ShortEdge => System.Drawing.Printing.Duplex.Horizontal,  // DMDUP_HORIZONTAL: short-edge binding
        _ => System.Drawing.Printing.Duplex.Simplex,
    };

    /// <summary>Draws a page in shades of grey, whatever the printer does with colour.</summary>
    [SupportedOSPlatform("windows")]
    private static void DrawGreyscale(System.Drawing.Graphics graphics, System.Drawing.Image image, System.Drawing.RectangleF target)
    {
        // The usual luminance weights, the same in each channel.
        var matrix = new System.Drawing.Imaging.ColorMatrix(new[]
        {
            new[] { 0.299f, 0.299f, 0.299f, 0f, 0f },
            new[] { 0.587f, 0.587f, 0.587f, 0f, 0f },
            new[] { 0.114f, 0.114f, 0.114f, 0f, 0f },
            new[] { 0f, 0f, 0f, 1f, 0f },
            new[] { 0f, 0f, 0f, 0f, 1f },
        });
        using var attributes = new System.Drawing.Imaging.ImageAttributes();
        attributes.SetColorMatrix(matrix);

        var points = new[]
        {
            new System.Drawing.PointF(target.Left, target.Top),
            new System.Drawing.PointF(target.Right, target.Top),
            new System.Drawing.PointF(target.Left, target.Bottom),
        };
        graphics.DrawImage(image, points, new System.Drawing.RectangleF(0, 0, image.Width, image.Height),
                           System.Drawing.GraphicsUnit.Pixel, attributes);
    }

    // ---- the driver's own settings ---------------------------------------

    /// <summary>What a printer offers, and its settings now, for the dialog to show.</summary>
    public sealed record PrinterCapabilities(
        bool CanDuplex, DuplexMode Duplex, bool SupportsColor, bool Color, bool Collate);

    /// <summary>
    /// A printer's capabilities and current settings — its defaults, or the
    /// driver settings given, which a Properties dialog may have changed.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static PrinterCapabilities Capabilities(string printer, byte[]? driverSettings = null)
    {
        var settings = new System.Drawing.Printing.PrinterSettings { PrinterName = printer };
        var page = new System.Drawing.Printing.PageSettings(settings);
        if (driverSettings is { Length: > 0 }) ApplyDriverSettings(settings, page, driverSettings);

        if (!settings.IsValid) return new PrinterCapabilities(false, DuplexMode.OneSided, false, false, true);

        var duplex = settings.Duplex switch
        {
            System.Drawing.Printing.Duplex.Vertical => DuplexMode.LongEdge,
            System.Drawing.Printing.Duplex.Horizontal => DuplexMode.ShortEdge,
            _ => DuplexMode.OneSided,
        };
        var supportsColor = settings.SupportsColor;
        return new PrinterCapabilities(settings.CanDuplex, duplex, supportsColor, supportsColor && page.Color, settings.Collate);
    }

    /// <summary>
    /// Opens the printer driver's own Properties dialog — tray, quality,
    /// stapling, whatever the driver offers — starting from the settings
    /// given, or the printer's defaults. Returns the settings as changed,
    /// or null when cancelled.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static byte[]? EditDriverSettings(IntPtr owner, string printer, byte[]? driverSettings)
    {
        var settings = new System.Drawing.Printing.PrinterSettings { PrinterName = printer };
        var page = new System.Drawing.Printing.PageSettings(settings);
        if (driverSettings is { Length: > 0 }) ApplyDriverSettings(settings, page, driverSettings);
        if (!settings.IsValid) return null;

        if (!NativeMethods.OpenPrinterW(printer, out var handle, IntPtr.Zero)) return null;
        var hDevMode = settings.GetHdevmode(page);
        try
        {
            var size = NativeMethods.DocumentPropertiesW(owner, handle, printer, IntPtr.Zero, IntPtr.Zero, 0);
            if (size <= 0) return null;

            var input = NativeMethods.GlobalLock(hDevMode);
            var output = Marshal.AllocHGlobal(size);
            try
            {
                const int DM_OUT_BUFFER = 2, DM_IN_PROMPT = 4, DM_IN_BUFFER = 8, IDOK = 1;
                var result = NativeMethods.DocumentPropertiesW(
                    owner, handle, printer, output, input, DM_IN_BUFFER | DM_IN_PROMPT | DM_OUT_BUFFER);
                if (result != IDOK) return null;

                // A DEVMODEW: dmSize at byte 68 and dmDriverExtra at 70, after the 32-character device name.
                var length = (ushort)Marshal.ReadInt16(output, 68) + (ushort)Marshal.ReadInt16(output, 70);
                var bytes = new byte[Math.Min(length, size)];
                Marshal.Copy(output, bytes, 0, bytes.Length);
                return bytes;
            }
            finally
            {
                Marshal.FreeHGlobal(output);
                NativeMethods.GlobalUnlock(hDevMode);
            }
        }
        finally
        {
            NativeMethods.GlobalFree(hDevMode);
            NativeMethods.ClosePrinter(handle);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void ApplyDriverSettings(
        System.Drawing.Printing.PrinterSettings settings, System.Drawing.Printing.PageSettings page, byte[] devMode)
    {
        const uint GMEM_MOVEABLE = 2;
        var handle = NativeMethods.GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)devMode.Length);
        if (handle == IntPtr.Zero) return;
        try
        {
            var pointer = NativeMethods.GlobalLock(handle);
            Marshal.Copy(devMode, 0, pointer, devMode.Length);
            NativeMethods.GlobalUnlock(handle);

            // Both copy the block; it is freed here.
            settings.SetHdevmode(handle);
            page.SetHdevmode(handle);
        }
        catch
        {
            // Settings from another driver, or a damaged block: the printer's own stand.
        }
        finally
        {
            NativeMethods.GlobalFree(handle);
        }
    }

    private static class NativeMethods
    {
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool OpenPrinterW(string name, out IntPtr handle, IntPtr defaults);

        [DllImport("winspool.drv", SetLastError = true)]
        public static extern bool ClosePrinter(IntPtr handle);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int DocumentPropertiesW(
            IntPtr owner, IntPtr printer, string deviceName, IntPtr output, IntPtr input, int mode);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalLock(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalUnlock(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalFree(IntPtr handle);
    }

    /// <summary>
    /// The printer's own paper of a size, matched by name (Letter, A4…), or
    /// null to leave the printer's choice — a custom size is not something
    /// every driver will honour.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static System.Drawing.Printing.PaperSize? PaperFor(
        System.Drawing.Printing.PrinterSettings printer, Model.PaperSize paper)
    {
        try
        {
            foreach (System.Drawing.Printing.PaperSize candidate in printer.PaperSizes)
                if (string.Equals(candidate.Kind.ToString(), paper.Name, StringComparison.OrdinalIgnoreCase) ||
                    candidate.PaperName.StartsWith(paper.Name, StringComparison.OrdinalIgnoreCase))
                    return candidate;
        }
        catch
        {
            // A printer that cannot list its papers keeps its own.
        }
        return null;
    }
}

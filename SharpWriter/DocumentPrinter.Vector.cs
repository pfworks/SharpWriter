using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using Avalonia;
using Avalonia.Skia.Helpers;
using SharpWriter.Model;
using SkiaSharp;

namespace SharpWriter;

// Vector printing: each sheet drawn by Skia into an XPS document — text as
// text in its own fonts, lines as lines — and sent to the printer through
// Windows' XPS print API, so the printer draws it at its own resolution.
// The printer's settings are built exactly as for printing a picture of each
// page (PrinterSettings and PageSettings over the driver's own DEVMODE), then
// turned into a print ticket by Windows (PTConvertDevModeToPrintTicket), so
// copies, collation, duplex, colour, paper and the Properties dialog's
// choices all go with the job. The pages are the editor's own layout, as on
// screen and in Print Preview, recorded into a picture each and played back
// onto the sheet where PrintLayout places them.
public static partial class DocumentPrinter
{
    /// <summary>
    /// Prints with vectors: the pages sent, or null, having sent nothing, when
    /// this job cannot go that way — sheets that differ in paper or
    /// orientation (one print ticket cannot change them mid-job), or a printer
    /// that will not take XPS or make a print ticket — and the caller prints
    /// pictures instead.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static int? PrintVector(TextDocument document, PrintJob job)
    {
        // The editor laid out at 72 to the inch: one unit, one point.
        var source = new DocumentEditor
        {
            Document = document,
            Foreground = Avalonia.Media.Brushes.Black,
            PageBackground = Avalonia.Media.Brushes.White,
            Background = Avalonia.Media.Brushes.White,
            ShowMarginGuides = false,
        };
        var pageCount = source.PrepareForPrint(PageSetup.PointsPerInch);

        var from = Math.Clamp(job.FromPage ?? 1, 1, pageCount);
        var to = Math.Clamp(job.ToPage ?? pageCount, from, pageCount);
        var pages = PrintLayout.PagesToPrint(from, to, job.PageSet);
        if (pages.Count == 0) return 0;
        var perSheet = PrintLayout.PagesPerSheetChoices.Contains(job.PagesPerSheet) ? job.PagesPerSheet : 1;
        var sheets = PrintLayout.Sheets(pages, perSheet);

        // One paper and orientation for the whole job, or pictures.
        var setups = sheets.Select(s => source.PageSetupOf(s[0] - 1)).ToList();
        var landscape = PrintLayout.SheetLandscape(setups[0].Orientation == PageOrientation.Landscape, perSheet);
        if (setups.Any(s => s.Paper.Name != setups[0].Paper.Name ||
                            PrintLayout.SheetLandscape(s.Orientation == PageOrientation.Landscape, perSheet) != landscape))
            return null;

        var settings = new System.Drawing.Printing.PrinterSettings();
        if (!string.IsNullOrEmpty(job.PrinterName)) settings.PrinterName = job.PrinterName;
        var page = new System.Drawing.Printing.PageSettings(settings);
        if (job.DriverSettings is { Length: > 0 } driver) ApplyDriverSettings(settings, page, driver);
        if (!settings.IsValid) return null;
        settings.Copies = (short)Math.Clamp(job.Copies, 1, 99);
        settings.Collate = job.Collate;
        if (job.Duplex is { } duplex && settings.CanDuplex) settings.Duplex = DriverDuplex(duplex);
        page.Color = !job.Greyscale && settings.SupportsColor;
        page.Landscape = landscape;
        if (PaperFor(settings, setups[0].Paper) is { } paper) page.PaperSize = paper;

        // The sheet, and the part of it the printer reaches, in hundredths of an inch from the paper's edge.
        var sheetWidth = (double)(landscape ? page.PaperSize.Height : page.PaperSize.Width);
        var sheetHeight = (double)(landscape ? page.PaperSize.Width : page.PaperSize.Height);
        var area = page.PrintableArea;
        var (areaWidth, areaHeight) = landscape == area.Width > area.Height ? ((double)area.Width, (double)area.Height) : (area.Height, area.Width);
        var printable = new SheetRect(page.HardMarginX, page.HardMarginY, Math.Min(areaWidth, sheetWidth), Math.Min(areaHeight, sheetHeight));

        byte[] ticket;
        try { ticket = PrintTicket(settings, page); }
        catch (Exception exception) when (exception is COMException or ExternalException or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;   // a driver with no print ticket support: pictures, as before
        }
        var xps = Sheets(source, sheets, perSheet, (sheetWidth, sheetHeight), printable, job);
        return SendXps(settings.PrinterName, "#Writer document", job.OutputFile, ticket, xps) ? pages.Count : null;
    }

    /// <summary>The sheets as an XPS document: each page recorded once as a picture, placed, scaled, framed when several share a sheet.</summary>
    private static byte[] Sheets(DocumentEditor source, IReadOnlyList<IReadOnlyList<int>> sheets, int perSheet,
                                 (double Width, double Height) paper, SheetRect printable, PrintJob job)
    {
        const float PointsPerHundredth = 0.72f;
        var pictures = new Dictionary<int, SKPicture>();
        using var stream = new MemoryStream();
        try
        {
            using (var document = SKDocument.CreateXps(stream))
            {
                foreach (var sheet in sheets)
                {
                    var canvas = document.BeginPage((float)(paper.Width * PointsPerHundredth), (float)(paper.Height * PointsPerHundredth));
                    var sizes = sheet.Select(p => source.PageSetupOf(p - 1))
                                     .Select(s => (s.PageWidth * 100 / PageSetup.PointsPerInch, s.PageHeight * 100 / PageSetup.PointsPerInch)).ToList();
                    var places = PrintLayout.Place(sizes, paper, printable, job.Scale, job.ScalePercent, perSheet);
                    for (var i = 0; i < places.Count; i++)
                    {
                        var index = sheet[i] - 1;
                        if (!pictures.TryGetValue(index, out var picture)) pictures[index] = picture = Record(source, index);
                        var place = places[i];
                        var size = source.PrintPageSizeOf(index);
                        canvas.Save();
                        canvas.Translate((float)place.X * PointsPerHundredth, (float)place.Y * PointsPerHundredth);
                        canvas.Scale((float)(place.Width * PointsPerHundredth / size.Width), (float)(place.Height * PointsPerHundredth / size.Height));
                        canvas.DrawPicture(picture);
                        canvas.Restore();

                        // A thin frame round each page when several share a sheet, to show where one ends.
                        if (perSheet > 1)
                        {
                            using var frame = new SKPaint { Color = SKColors.Gray, Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f, IsAntialias = true };
                            canvas.DrawRect((float)place.X * PointsPerHundredth, (float)place.Y * PointsPerHundredth,
                                            (float)place.Width * PointsPerHundredth, (float)place.Height * PointsPerHundredth, frame);
                        }
                    }
                    document.EndPage();
                }
                document.Close();
            }
            return job.Greyscale ? Greyscale(stream.ToArray()) : stream.ToArray();
        }
        finally
        {
            foreach (var picture in pictures.Values) picture.Dispose();
        }
    }

    // The usual luminance weights, as the picture path greys a page.
    private static readonly float[] GreyMatrix =
    {
        0.299f, 0.587f, 0.114f, 0, 0,
        0.299f, 0.587f, 0.114f, 0, 0,
        0.299f, 0.587f, 0.114f, 0, 0,
        0, 0, 0, 1, 0,
    };

    private static readonly System.Text.RegularExpressions.Regex XpsColour =
        new(@"(?<=\b(?:Fill|Stroke|Color)="")#([0-9A-Fa-f]{8}|[0-9A-Fa-f]{6})(?="")");

    /// <summary>
    /// The XPS document in shades of grey, whatever the printer does with
    /// colour: every colour in its pages' XML made its grey, and its pictures
    /// greyed. (Skia's XPS writer drops colour filters, so the grey cannot be
    /// drawn in; and this way the text stays text.)
    /// </summary>
    private static byte[] Greyscale(byte[] xps)
    {
        using var output = new MemoryStream();
        using (var source = new System.IO.Compression.ZipArchive(new MemoryStream(xps), System.IO.Compression.ZipArchiveMode.Read))
        using (var target = new System.IO.Compression.ZipArchive(output, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var from = entry.Open();
                using var read = new MemoryStream();
                from.CopyTo(read);
                var bytes = read.ToArray();
                var name = entry.FullName.ToLowerInvariant();
                if (name.EndsWith(".fpage"))
                    bytes = System.Text.Encoding.UTF8.GetBytes(XpsColour.Replace(System.Text.Encoding.UTF8.GetString(bytes), m => GreyHex(m.Groups[1].Value)));
                else if (name.EndsWith(".png") || name.EndsWith(".jpg") || name.EndsWith(".jpeg"))
                    bytes = GreyImage(bytes, name.EndsWith(".png") ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg) ?? bytes;

                using var to = target.CreateEntry(entry.FullName, System.IO.Compression.CompressionLevel.Optimal).Open();
                to.Write(bytes);
            }
        }
        return output.ToArray();
    }

    /// <summary>"#D01010" as its grey, "#3E3E3E"; an alpha in front ("#80D01010") kept.</summary>
    private static string GreyHex(string hex)
    {
        var alpha = hex.Length == 8 ? hex[..2] : "";
        var rgb = hex[^6..];
        int Channel(int at) => int.Parse(rgb.Substring(at, 2), System.Globalization.NumberStyles.HexNumber);
        var grey = (int)Math.Round(0.299 * Channel(0) + 0.587 * Channel(2) + 0.114 * Channel(4));
        return $"#{alpha}{grey:X2}{grey:X2}{grey:X2}";
    }

    /// <summary>A picture in grey, encoded as it was; null when it cannot be read.</summary>
    private static byte[]? GreyImage(byte[] encoded, SKEncodedImageFormat format)
    {
        using var bitmap = SKBitmap.Decode(encoded);
        if (bitmap == null) return null;
        using var surface = SKSurface.Create(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var paint = new SKPaint { ColorFilter = SKColorFilter.CreateColorMatrix(GreyMatrix) })
            surface.Canvas.DrawBitmap(bitmap, 0, 0, paint);
        using var image = surface.Snapshot();
        using var data = image.Encode(format, 92);
        return data?.ToArray();
    }

    /// <summary>
    /// One page's drawing as a picture: what the editor draws, recorded as
    /// Skia commands, so it plays back as vectors wherever it is put.
    /// (Avalonia draws a visual from the canvas's origin, so the placing is
    /// the picture's, not the canvas's.) PDF export records its pages so too.
    /// </summary>
    internal static SKPicture Record(DocumentEditor source, int pageIndex)
    {
        var size = source.PrintPageSizeOf(pageIndex);
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(new SKRect(0, 0, (float)size.Width, (float)size.Height));
        var visual = new PageVisual { Source = source, PageIndex = pageIndex, Width = size.Width, Height = size.Height };
        visual.Measure(size);
        visual.Arrange(new Rect(size));
        DrawingContextHelper.RenderAsync(canvas, visual, new Rect(size), new Vector(96, 96)).GetAwaiter().GetResult();
        return recorder.EndRecording();
    }

    // ---- the print ticket --------------------------------------------------

    /// <summary>The settings as Windows' job print ticket, by way of the DEVMODE they make.</summary>
    [SupportedOSPlatform("windows")]
    private static byte[] PrintTicket(System.Drawing.Printing.PrinterSettings settings, System.Drawing.Printing.PageSettings page)
    {
        const int JobScope = 2;   // kPTJobScope: the job's, its documents' and its pages' settings
        var hDevMode = settings.GetHdevmode(page);
        var devMode = NativeMethods.GlobalLock(hDevMode);
        try
        {
            // A DEVMODEW: dmSize at byte 68 and dmDriverExtra at 70.
            var size = (uint)((ushort)Marshal.ReadInt16(devMode, 68) + (ushort)Marshal.ReadInt16(devMode, 70));
            Marshal.ThrowExceptionForHR(Ticket.PTOpenProvider(settings.PrinterName, 1, out var provider));
            try
            {
                Marshal.ThrowExceptionForHR(Ticket.CreateStreamOnHGlobal(IntPtr.Zero, true, out var stream));
                Marshal.ThrowExceptionForHR(Ticket.PTConvertDevModeToPrintTicket(provider, size, devMode, JobScope, stream));
                stream.Seek(0, 0, IntPtr.Zero);
                using var result = new MemoryStream();
                var buffer = new byte[65536];
                var read = Marshal.AllocHGlobal(sizeof(int));
                try
                {
                    while (true)
                    {
                        stream.Read(buffer, buffer.Length, read);
                        var count = Marshal.ReadInt32(read);
                        if (count <= 0) break;
                        result.Write(buffer, 0, count);
                    }
                }
                finally { Marshal.FreeHGlobal(read); }
                return result.ToArray();
            }
            finally { Ticket.PTCloseProvider(provider); }
        }
        finally
        {
            NativeMethods.GlobalUnlock(hDevMode);
            NativeMethods.GlobalFree(hDevMode);
        }
    }

    private static class Ticket
    {
        [DllImport("prntvpt.dll", CharSet = CharSet.Unicode)]
        public static extern int PTOpenProvider(string printerName, int version, out IntPtr provider);

        [DllImport("prntvpt.dll")]
        public static extern int PTCloseProvider(IntPtr provider);

        [DllImport("prntvpt.dll")]
        public static extern int PTConvertDevModeToPrintTicket(IntPtr provider, uint devModeSize, IntPtr devMode, int scope,
                                                               System.Runtime.InteropServices.ComTypes.IStream printTicket);

        [DllImport("ole32.dll")]
        public static extern int CreateStreamOnHGlobal(IntPtr global, bool deleteOnRelease, out System.Runtime.InteropServices.ComTypes.IStream stream);
    }

    // ---- sending it --------------------------------------------------------

    /// <summary>
    /// The XPS document and its ticket to the printer, waiting until the
    /// spooler has it. False when the printer will not start an XPS job
    /// (nothing has been sent); an IOException when a started job fails.
    /// </summary>
    private static bool SendXps(string printer, string jobName, string? outputFile, byte[] ticket, byte[] xps)
    {
        using var done = new EventWaitHandle(false, EventResetMode.ManualReset);
        var started = XpsPrint.StartXpsPrintJob(printer, jobName, string.IsNullOrEmpty(outputFile) ? null : outputFile,
            IntPtr.Zero, done.SafeWaitHandle.DangerousGetHandle(), null, 0, out var printJob, out var documentStream, out var ticketStream);
        if (started < 0) return false;

        try
        {
            XpsPrint.Write(ticketStream, ticket);
            XpsPrint.Close(ticketStream);
            XpsPrint.Write(documentStream, xps);
            XpsPrint.Close(documentStream);

            if (!done.WaitOne(TimeSpan.FromMinutes(5))) throw new IOException("The printer did not take the document within five minutes.");
            var status = XpsPrint.Status(printJob);
            if (status.Completion == XpsPrint.Failed)
                throw new IOException($"The printer could not print the document ({Marshal.GetExceptionForHR(status.Result)?.Message ?? $"0x{status.Result:X8}"}).");
            return true;
        }
        finally
        {
            Marshal.Release(documentStream);
            Marshal.Release(ticketStream);
            Marshal.Release(printJob);
        }
    }

    /// <summary>
    /// Windows' XPS print API (XpsPrint.dll). Its job and stream objects are
    /// called through their function tables, by slot, so nothing here hangs
    /// on their interface identifiers.
    /// </summary>
    private static class XpsPrint
    {
        public const int Failed = 3;   // XPS_JOB_FAILED

        [DllImport("XpsPrint.dll", CharSet = CharSet.Unicode)]
        public static extern int StartXpsPrintJob(string printerName, string jobName, string? outputFileName, IntPtr progressEvent, IntPtr completionEvent,
            byte[]? printablePagesOn, uint printablePagesOnCount, out IntPtr xpsPrintJob, out IntPtr documentStream, out IntPtr printTicketStream);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int WriteSlot(IntPtr self, byte[] data, uint count, out uint written);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CloseSlot(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int StatusSlot(IntPtr self, out JobState status);

        /// <summary>XPS_JOB_STATUS.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct JobState
        {
            public uint JobId;
            public int CurrentDocument;
            public int CurrentPage;
            public int CurrentPageTotal;
            public int Completion;
            public int Result;
        }

        private static T Slot<T>(IntPtr com, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), slot * IntPtr.Size));

        /// <summary>IXpsPrintJobStream is ISequentialStream (Read 3, Write 4) and Close (5).</summary>
        public static void Write(IntPtr stream, byte[] data)
        {
            var write = Slot<WriteSlot>(stream, 4);
            var chunk = new byte[65536];
            for (var at = 0; at < data.Length;)
            {
                var count = Math.Min(chunk.Length, data.Length - at);
                Array.Copy(data, at, chunk, 0, count);
                Marshal.ThrowExceptionForHR(write(stream, chunk, (uint)count, out var written));
                if (written == 0) throw new IOException("The printer stopped taking the document.");
                at += (int)written;
            }
        }

        public static void Close(IntPtr stream) => Marshal.ThrowExceptionForHR(Slot<CloseSlot>(stream, 5)(stream));

        /// <summary>IXpsPrintJob: Cancel (3), GetJobStatus (4).</summary>
        public static JobState Status(IntPtr job)
        {
            Marshal.ThrowExceptionForHR(Slot<StatusSlot>(job, 4)(job, out var state));
            return state;
        }
    }
}

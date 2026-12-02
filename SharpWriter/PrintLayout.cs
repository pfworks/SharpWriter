using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter;

/// <summary>How a page is sized on the sheet.</summary>
public enum PrintScale
{
    /// <summary>As laid out: a Letter page fills a Letter sheet.</summary>
    ActualSize,

    /// <summary>Shrunk or grown to the part of the sheet the printer can reach.</summary>
    FitToPrintableArea,

    /// <summary>A percentage of actual size.</summary>
    Custom,
}

/// <summary>Which pages of the range to print: all, or every other one for printing by hand on both sides.</summary>
public enum PrintPageSet { All, Odd, Even }

/// <summary>One side or both; the edge named is the one the sheet turns over on.</summary>
public enum DuplexMode { OneSided, LongEdge, ShortEdge }

/// <summary>A rectangle in hundredths of an inch, the unit System.Drawing.Printing measures in.</summary>
public readonly record struct SheetRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>
/// Where each page goes on each sheet: which pages print, how they are grouped
/// when several share a sheet, and the rectangle each is drawn into.
/// UI- and printer-free, so it can be tested without either.
/// </summary>
public static class PrintLayout
{
    /// <summary>The sheet counts offered for several pages to a sheet.</summary>
    public static readonly IReadOnlyList<int> PagesPerSheetChoices = new[] { 1, 2, 4, 6 };

    /// <summary>Space between pages that share a sheet, in hundredths of an inch.</summary>
    public const double Gutter = 20;

    /// <summary>The 1-based pages to print, in order, from an inclusive range.</summary>
    public static IReadOnlyList<int> PagesToPrint(int from, int to, PrintPageSet set) =>
        Enumerable.Range(from, Math.Max(0, to - from + 1))
                  .Where(p => set switch
                  {
                      PrintPageSet.Odd => p % 2 == 1,
                      PrintPageSet.Even => p % 2 == 0,
                      _ => true,
                  })
                  .ToList();

    /// <summary>The pages grouped into sheets, <paramref name="perSheet"/> at a time.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> Sheets(IReadOnlyList<int> pages, int perSheet)
    {
        perSheet = Math.Max(1, perSheet);
        var sheets = new List<IReadOnlyList<int>>();
        for (var i = 0; i < pages.Count; i += perSheet)
            sheets.Add(pages.Skip(i).Take(perSheet).ToList());
        return sheets;
    }

    /// <summary>
    /// Whether a sheet carrying pages of this orientation is turned. Two or six
    /// pages sit side by side best on a sheet turned the other way, as Word lays them;
    /// one or four keep the page's own orientation.
    /// </summary>
    public static bool SheetLandscape(bool pageLandscape, int perSheet) =>
        perSheet is 2 or 6 ? !pageLandscape : pageLandscape;

    /// <summary>Columns and rows of pages on a sheet, filled across then down.</summary>
    public static (int Columns, int Rows) Grid(int perSheet, bool sheetLandscape) => perSheet switch
    {
        2 => sheetLandscape ? (2, 1) : (1, 2),
        4 => (2, 2),
        6 => sheetLandscape ? (3, 2) : (2, 3),
        _ => (1, 1),
    };

    /// <summary>
    /// The rectangle each page of a sheet is drawn into, in the sheet's own
    /// coordinates (hundredths of an inch from the paper's top-left).
    ///
    /// One page to a sheet: actual size and a percentage are centred on the
    /// paper, so a page the size of the paper lands exactly on it; fitting
    /// scales the page, keeping its shape, to the printable area and centres
    /// it there. Several to a sheet: the printable area is divided into a grid
    /// and each page fits its cell, whatever the scale.
    /// </summary>
    /// <param name="pages">Each page's size, in hundredths of an inch.</param>
    /// <param name="paper">The sheet's size, as the printer has it, in its orientation.</param>
    /// <param name="printable">The part of the sheet the printer can reach.</param>
    public static IReadOnlyList<SheetRect> Place(
        IReadOnlyList<(double Width, double Height)> pages,
        (double Width, double Height) paper,
        SheetRect printable,
        PrintScale scale,
        int percent,
        int perSheet)
    {
        if (pages.Count == 0) return Array.Empty<SheetRect>();

        if (Math.Max(1, perSheet) == 1)
        {
            var (width, height) = pages[0];
            if (scale == PrintScale.FitToPrintableArea)
                return new[] { Fit(width, height, printable) };

            var factor = scale == PrintScale.Custom ? Math.Clamp(percent, 10, 400) / 100.0 : 1.0;
            var w = width * factor;
            var h = height * factor;
            return new[] { new SheetRect((paper.Width - w) / 2, (paper.Height - h) / 2, w, h) };
        }

        var (columns, rows) = Grid(perSheet, paper.Width > paper.Height);
        var cellWidth = (printable.Width - Gutter * (columns - 1)) / columns;
        var cellHeight = (printable.Height - Gutter * (rows - 1)) / rows;

        var placed = new List<SheetRect>();
        for (var i = 0; i < pages.Count && i < columns * rows; i++)
        {
            var cell = new SheetRect(
                printable.X + (i % columns) * (cellWidth + Gutter),
                printable.Y + (i / columns) * (cellHeight + Gutter),
                cellWidth, cellHeight);
            placed.Add(Fit(pages[i].Width, pages[i].Height, cell));
        }
        return placed;
    }

    /// <summary>A page scaled to fit a box, keeping its shape, centred in it.</summary>
    private static SheetRect Fit(double width, double height, SheetRect box)
    {
        if (width <= 0 || height <= 0) return new SheetRect(box.X, box.Y, 0, 0);
        var factor = Math.Min(box.Width / width, box.Height / height);
        var w = width * factor;
        var h = height * factor;
        return new SheetRect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }
}

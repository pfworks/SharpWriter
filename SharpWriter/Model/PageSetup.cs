using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace SharpWriter.Model;

public enum PageOrientation
{
    Portrait,
    Landscape,
}

/// <summary>
/// A named paper size in points (1/72 inch), the unit the rest of the document
/// model already uses for font sizes, indents and spacing.
/// </summary>
public sealed record PaperSize(string Name, double Width, double Height)
{
    public static readonly PaperSize Letter = new("Letter", 612, 792);        //  8.5 x 11 in
    public static readonly PaperSize Legal = new("Legal", 612, 1008);         //  8.5 x 14 in
    public static readonly PaperSize Tabloid = new("Tabloid", 792, 1224);     // 11 x 17 in
    public static readonly PaperSize A4 = new("A4", 595.28, 841.89);
    public static readonly PaperSize A5 = new("A5", 419.53, 595.28);
    public static readonly PaperSize Executive = new("Executive", 522, 756);

    public static readonly IReadOnlyList<PaperSize> Standard = new[]
    {
        Letter, Legal, Tabloid, A4, A5, Executive,
    };

    public static PaperSize ByName(string name)
    {
        foreach (var size in Standard)
            if (string.Equals(size.Name, name, StringComparison.OrdinalIgnoreCase))
                return size;
        return Letter;
    }

    public override string ToString() => Name;
}

/// <summary>
/// Page geometry for a document: paper, orientation and margins, all in points.
///
/// This is what turns an endless scroll of text into pages — pagination, the
/// page view, print preview and printing all measure against it.
/// </summary>
public sealed record PageSetup
{
    /// <summary>Points per inch, and DIPs per inch — the two units in play.</summary>
    public const double PointsPerInch = 72.0;
    public const double DipsPerInch = 96.0;

    /// <summary>
    /// Points to device-independent pixels. Font sizes, margins and indents are
    /// stored in points (what Word, PDF, DOCX and RTF all use); Avalonia draws
    /// in DIPs. Everything on screen is scaled by this.
    /// </summary>
    public const double PointsToDips = DipsPerInch / PointsPerInch;

    public static readonly PageSetup Default = new();

    public PaperSize Paper { get; init; } = PaperSize.Letter;
    public PageOrientation Orientation { get; init; } = PageOrientation.Portrait;

    public double MarginLeft { get; init; } = 72;     // 1 inch
    public double MarginRight { get; init; } = 72;
    public double MarginTop { get; init; } = 72;
    public double MarginBottom { get; init; } = 72;

    [JsonIgnore]
    public double PageWidth =>
        Orientation == PageOrientation.Portrait ? Paper.Width : Paper.Height;

    [JsonIgnore]
    public double PageHeight =>
        Orientation == PageOrientation.Portrait ? Paper.Height : Paper.Width;

    /// <summary>Width available to text, in points. Never less than 1.</summary>
    [JsonIgnore]
    public double ContentWidth => Math.Max(1, PageWidth - MarginLeft - MarginRight);

    /// <summary>
    /// Newspaper columns: text runs down the first, then the next, then onto
    /// the next page. One is ordinary text.
    /// </summary>
    public int Columns { get; init; } = 1;

    /// <summary>The gap between columns, in points. Word's default is half an inch.</summary>
    public double ColumnSpacing { get; init; } = 36;

    /// <summary>A vertical rule down the middle of each gap between columns that have text.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LineBetween { get; init; }

    /// <summary>
    /// Width of one column, in points: the text width shared out, less the
    /// gaps — for unequal columns, the narrowest.
    /// </summary>
    [JsonIgnore]
    public double ColumnWidth => HasUnequalColumns ? ColumnWidths().Min() : EqualColumnWidth;

    private double EqualColumnWidth => Math.Max(1, (ContentWidth - (Columns - 1) * ColumnSpacing) / Math.Max(1, Columns));

    /// <summary>
    /// Unequal columns: each column's share of the text width left after the
    /// gaps, as relative weights — so they follow the page when its size or
    /// margins change, as Word's Left and Right presets do. Null for equal
    /// columns, or when the shares do not fit the columns.
    /// </summary>
    public ColumnShares? ColumnShares { get; init; }

    /// <summary>Whether this page has columns of different widths.</summary>
    [JsonIgnore]
    public bool HasUnequalColumns => ColumnShares is { } shares && shares.Fits(Columns);

    /// <summary>Each column's width, in points, left to right.</summary>
    public double[] ColumnWidths()
    {
        var columns = Math.Max(1, Columns);
        if (!HasUnequalColumns) return Enumerable.Repeat(EqualColumnWidth, columns).ToArray();

        var room = Math.Max(1, ContentWidth - (columns - 1) * ColumnSpacing);
        var total = ColumnShares!.Values.Sum();
        return ColumnShares.Values.Select(share => room * share / total).ToArray();
    }

    /// <summary>Where each column starts, in points from the left of the text area.</summary>
    public double[] ColumnLefts()
    {
        var widths = ColumnWidths();
        var lefts = new double[widths.Length];
        for (var c = 1; c < widths.Length; c++) lefts[c] = lefts[c - 1] + widths[c - 1] + ColumnSpacing;
        return lefts;
    }

    /// <summary>Narrowest a column may be, in points: half an inch.</summary>
    public const double MinimumColumnWidth = 36;

    /// <summary>Height available to text, in points. Never less than 1.</summary>
    [JsonIgnore]
    public double ContentHeight => Math.Max(1, PageHeight - MarginTop - MarginBottom);

    /// <summary>
    /// Clamps margins so they cannot swallow the page. A setup with no room for
    /// text would make pagination loop forever looking for a line that fits.
    /// </summary>
    public PageSetup Sanitized()
    {
        var maxH = PageWidth * 0.45;
        var maxV = PageHeight * 0.45;

        var page = this with
        {
            MarginLeft = Math.Clamp(MarginLeft, 0, maxH),
            MarginRight = Math.Clamp(MarginRight, 0, maxH),
            MarginTop = Math.Clamp(MarginTop, 0, maxV),
            MarginBottom = Math.Clamp(MarginBottom, 0, maxV),
            ColumnSpacing = Math.Clamp(ColumnSpacing, 0, 144),
        };

        // As many columns as fit at half an inch each, and no more than nine.
        var fit = (int)Math.Floor((page.ContentWidth + page.ColumnSpacing) / (MinimumColumnWidth + page.ColumnSpacing));
        page = page with { Columns = Math.Clamp(Columns, 1, Math.Clamp(fit, 1, 9)) };

        // Unequal widths only where they still fit: one share per column, and
        // none so small its column would fall under half an inch.
        if (page.ColumnShares != null &&
            (!page.ColumnShares.Fits(page.Columns) || page.ColumnWidths().Min() < MinimumColumnWidth - 0.01))
            page = page with { ColumnShares = null };
        return page;
    }

    /// <summary>Word's two-column presets: a narrow column on the left, or on the right.</summary>
    public static readonly ColumnShares NarrowLeft = new(new double[] { 1, 2 });
    public static readonly ColumnShares NarrowRight = new(new double[] { 2, 1 });

    public static double InchesToPoints(double inches) => inches * PointsPerInch;
    public static double PointsToInches(double points) => points / PointsPerInch;
}

/// <summary>
/// The relative widths of unequal newspaper columns. A record of its own so
/// two page setups with the same shares compare equal, which a bare list would
/// not.
/// </summary>
public sealed record ColumnShares(IReadOnlyList<double> Values)
{
    /// <summary>Whether these shares describe this many columns: one each, all positive.</summary>
    public bool Fits(int columns) => columns > 1 && Values.Count == columns && Values.All(v => v > 0);

    public bool Equals(ColumnShares? other) => other is not null && Values.SequenceEqual(other.Values);

    /// <summary>
    /// Whether two sets of shares divide the width the same way, to within a
    /// percent — so widths a file gave in points still read as Word's preset.
    /// </summary>
    public bool SameProportions(ColumnShares? other)
    {
        if (other is null || other.Values.Count != Values.Count) return false;
        var (mine, theirs) = (Values.Sum(), other.Values.Sum());
        return Values.Zip(other.Values).All(p => Math.Abs(p.First / mine - p.Second / theirs) < 0.01);
    }

    public override int GetHashCode() => Values.Aggregate(17, (hash, value) => hash * 31 + value.GetHashCode());
}
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// A sheet of labels (Phase 60), as Word's Label Options and its Details
/// describe one, in points: the paper, the margins at the top and the left,
/// each label's size, the pitch from one label's start to the next, and how
/// many go across and down.
/// </summary>
public sealed record LabelProduct
{
    public string Vendor { get; init; } = "Custom";
    public string Number { get; init; } = "";
    public string Kind { get; init; } = "Address Labels";
    public PaperSize Paper { get; init; } = PaperSize.Letter;
    public double Width { get; init; } = 189;
    public double Height { get; init; } = 72;
    public double TopMargin { get; init; } = 36;
    public double SideMargin { get; init; } = 13.5;
    public double HorizontalPitch { get; init; } = 198;
    public double VerticalPitch { get; init; } = 72;
    public int Across { get; init; } = 3;
    public int Down { get; init; } = 10;

    public string Display => Vendor == "Custom" ? "Custom label" : $"{Vendor} {Number} {Kind}";

    /// <summary>The room between labels across and down: the pitch less the label.</summary>
    public double GapAcross => Math.Max(0, HorizontalPitch - Width);
    public double GapDown => Math.Max(0, VerticalPitch - Height);

    public int PerSheet => Across * Down;

    /// <summary>
    /// Why the sheet cannot be made, or null when it can, as Word's Details
    /// checks: each size at least a little, at least one each way, the
    /// pitches no less than the labels, and the labels on the paper.
    /// </summary>
    public string? Problem()
    {
        if (Width < 9 || Height < 9) return "A label must be at least an eighth of an inch each way.";
        if (Across < 1 || Down < 1 || Across > 14 || Down > 99) return "Number across must be 1 to 14, and number down 1 to 99.";
        if (Across > 1 && HorizontalPitch < Width - 0.01) return "The horizontal pitch cannot be less than the label's width.";
        if (Down > 1 && VerticalPitch < Height - 0.01) return "The vertical pitch cannot be less than the label's height.";
        if (TopMargin < 0 || SideMargin < 0) return "The margins cannot be negative.";
        var right = SideMargin + (Across - 1) * HorizontalPitch + Width;
        var bottom = TopMargin + (Down - 1) * VerticalPitch + Height;
        if (right > Paper.Width + 0.5 || bottom > Paper.Height + 0.5)
            return "The labels do not fit on the page: change the margins, sizes, pitches or numbers.";
        return null;
    }

    /// <summary>
    /// A sheet from Avery's published measurements, in inches: label width and
    /// height, top and side margins, horizontal and vertical pitch, across, down.
    /// </summary>
    private static LabelProduct UsLetter(string number, string kind, double w, double h, double top, double side, double hPitch, double vPitch, int across, int down) => new()
    {
        Vendor = "Avery US Letter", Number = number, Kind = kind, Paper = PaperSize.Letter,
        Width = w * 72, Height = h * 72, TopMargin = top * 72, SideMargin = side * 72,
        HorizontalPitch = hPitch * 72, VerticalPitch = vPitch * 72, Across = across, Down = down,
    };

    /// <summary>A sheet in points, as Word lays out Avery's A4 products (hidden Word, MailingLabel.CreateNewDocument).</summary>
    private static LabelProduct A4(string number, string kind, double w, double h, double top, double side, double hPitch, int across, int down) => new()
    {
        Vendor = "Avery A4/A5", Number = number, Kind = kind, Paper = PaperSize.A4,
        Width = w, Height = h, TopMargin = top, SideMargin = side,
        HorizontalPitch = hPitch, VerticalPitch = h, Across = across, Down = down,
    };

    /// <summary>The products offered, US Letter then A4. 5160 is first, as Word offers it.</summary>
    public static readonly IReadOnlyList<LabelProduct> Products = new[]
    {
        UsLetter("5160", "Address Labels", 2.625, 1, 0.5, 0.1875, 2.75, 1, 3, 10),
        UsLetter("5161", "Address Labels", 4, 1, 0.5, 0.15625, 4.1875, 1, 2, 10),
        UsLetter("5162", "Address Labels", 4, 4.0 / 3, 5.0 / 6, 0.15625, 4.1875, 4.0 / 3, 2, 7),
        UsLetter("5163", "Shipping Labels", 4, 2, 0.5, 0.15625, 4.1875, 2, 2, 5),
        UsLetter("5164", "Shipping Labels", 4, 10.0 / 3, 0.5, 0.15625, 4.1875, 10.0 / 3, 2, 3),
        UsLetter("5167", "Return Address Labels", 1.75, 0.5, 0.5, 0.3, 2.05, 0.5, 4, 20),
        UsLetter("5168", "Shipping Labels", 3.5, 5, 0.5, 0.5, 4, 5, 2, 2),
        UsLetter("5126", "Shipping Labels", 8.5, 5.5, 0, 0, 8.5, 5.5, 1, 2),
        UsLetter("5165", "Full-Sheet Labels", 8.5, 11, 0, 0, 8.5, 11, 1, 1),
        UsLetter("5371", "Business Cards", 3.5, 2, 0.5, 0.75, 3.5, 2, 2, 5),
        A4("L7159", "Address Labels", 180, 95.95, 37, 20.4, 187.2, 3, 8),
        A4("L7160", "Address Labels", 180, 108, 42.9, 20.4, 187.2, 3, 7),
        A4("L7161", "Address Labels", 180, 131.95, 25, 20.4, 187.2, 3, 6),
        A4("L7162", "Address Labels", 280.8, 96, 36.9, 13.2, 288, 2, 8),
        A4("L7163", "Address Labels", 280.8, 108, 42.9, 13.2, 288, 2, 7),
        A4("L7165", "Parcel Labels", 280.8, 191.95, 36.75, 13.2, 288, 2, 4),
        A4("L7173", "Shipping Labels", 280.8, 161.55, 17, 13.2, 288, 2, 5),
        A4("L7651", "Mini Labels", 108, 60, 30.85, 13.2, 115.2, 5, 13),
    };

    public static LabelProduct Default => Products[0];

    /// <summary>A product by its number ("5160", "L7163"), or null.</summary>
    public static LabelProduct? Numbered(string? number) =>
        Products.FirstOrDefault(p => string.Equals(p.Number, number, StringComparison.OrdinalIgnoreCase));

    /// <summary>The measurements as Word's Information box gives them.</summary>
    public string Information
    {
        get
        {
            static string In(double points) => (points / 72).ToString("0.##", CultureInfo.CurrentCulture) + "\"";
            return $"Type: {Kind}\nHeight: {In(Height)}\nWidth: {In(Width)}\nPage size: {In(Paper.Width)} x {In(Paper.Height)}\n{Across} across, {Down} down ({PerSheet} a sheet)";
        }
    }
}

/// <summary>What Tools ▸ Envelopes and Labels ▸ Labels makes: the text, the sheet, and a full page or one label.</summary>
public sealed record LabelOptions
{
    public string Text { get; init; } = "";
    public LabelProduct Product { get; init; } = LabelProduct.Default;

    /// <summary>One label only, at <see cref="Row"/> and <see cref="Column"/> (from 1), for a sheet partly used.</summary>
    public bool Single { get; init; }
    public int Row { get; init; } = 1;
    public int Column { get; init; } = 1;
}

/// <summary>
/// Sheets of labels as Word makes them (Phase 60): one table on a page of
/// the sheet's paper, its margins the sheet's top and side, none at the
/// foot. A column for each label and, where the labels have room between
/// them, a narrow one between each pair; a row exactly the label's height
/// for each label down and, where there is room, one of the gap between.
/// No borders, almost no room in the cells (¾ point at each side), and the
/// text in each label 4½ points in from both sides, 5 points below its top.
/// After the table an empty paragraph, its mark hidden.
/// </summary>
public static class Labels
{
    /// <summary>Word's cell margins, the text's indents and the space above a label's first paragraph, in points.</summary>
    public const double CellSide = 0.75, TextIndent = 4.5, TextAbove = 5;

    /// <summary>The page the labels go on.</summary>
    public static PageSetup Page(LabelProduct product) => new()
    {
        Paper = product.Paper,
        Orientation = PageOrientation.Portrait,
        MarginTop = product.TopMargin,
        MarginLeft = product.SideMargin,
        MarginRight = Math.Max(0, Math.Min(product.SideMargin,
            product.Paper.Width - product.SideMargin - (product.Across - 1) * product.HorizontalPitch - product.Width)),
        MarginBottom = 0,
    };

    /// <summary>
    /// The labels as a document: the text on every label, or on one, the rest
    /// empty. Its body lettering is <paramref name="body"/>.
    /// </summary>
    public static TextDocument Document(LabelOptions options, StyleSheet? styles = null)
    {
        var sheet = styles ?? StyleSheet.CreateDefault();
        var body = sheet.Get(StyleSheet.NormalStyle);
        var product = options.Product;
        var lines = Envelopes.Lines(options.Text);

        var gapAcross = product.Across > 1 && product.GapAcross > 0.01;
        var gapDown = product.Down > 1 && product.GapDown > 0.01;
        var columns = gapAcross ? product.Across * 2 - 1 : product.Across;
        var rows = gapDown ? product.Down * 2 - 1 : product.Down;

        var widths = new List<double>();
        for (var c = 0; c < columns; c++) widths.Add(gapAcross && c % 2 == 1 ? product.GapAcross : product.Width);
        var heights = new List<double>();
        for (var r = 0; r < rows; r++) heights.Add(-(gapDown && r % 2 == 1 ? product.GapDown : product.Height));

        var table = new TableFormat
        {
            Id = 1,
            RowCount = rows,
            ColumnCount = columns,
            ColumnWidths = widths,
            RowHeights = heights,
            BorderWidth = 0,
            CellPadding = CellSide,
            CellPaddingVertical = 0,
        };

        // Single-spaced, nothing before or after, as Word's Table Grid style gives a label's paragraphs.
        var plain = StyleSheet.ApplyTo(ParagraphFormat.Default, body) with
        {
            IndentLeft = TextIndent, IndentRight = TextIndent, SpaceBefore = 0, SpaceAfter = 0,
            LineSpacing = 1, LineRule = LineSpacingRule.Multiple, LinePoints = 0,
        };
        var paragraphs = new List<Paragraph>();
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                var cell = plain with { Table = table, Cell = new TableCellRef { Row = r, Column = c } };
                var isLabel = !(gapAcross && c % 2 == 1) && !(gapDown && r % 2 == 1);
                var (labelRow, labelColumn) = (gapDown ? r / 2 + 1 : r + 1, gapAcross ? c / 2 + 1 : c + 1);
                var filled = isLabel && lines.Count > 0 && (!options.Single || (labelRow == options.Row && labelColumn == options.Column));
                if (!filled)
                {
                    paragraphs.Add(new Paragraph(Array.Empty<Run>(), cell));
                    continue;
                }
                for (var l = 0; l < lines.Count; l++)
                    paragraphs.Add(new Paragraph(lines[l], body.Character, l == 0 ? cell with { SpaceBefore = TextAbove } : cell));
            }
        }

        // The paragraph a table must have after it, hidden so it makes no page of its own.
        paragraphs.Add(new Paragraph(Array.Empty<Run>(), StyleSheet.ApplyTo(ParagraphFormat.Default, body) with
        {
            MarkFormat = body.Character with { Hidden = true, FontSize = 1 },
            SpaceBefore = 0,
            SpaceAfter = 0,
        }));

        var document = new TextDocument(paragraphs) { Styles = sheet };
        document.FinalSection = SectionFormat.Default with { Setup = Page(product) };
        return document;
    }
}

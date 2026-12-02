using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

namespace SharpWriter.Model;

/// <summary>One rule of a table style: its width in points (0 for none), colour and kind.</summary>
public sealed record StyleBorder(double Width, string Colour, BorderStyle Kind = BorderStyle.Single)
{
    public static readonly StyleBorder None = new(0, "", BorderStyle.Single);
    [System.Text.Json.Serialization.JsonIgnore] public bool Shown => Width > 0;
}

/// <summary>The edges a style or one of its parts says: null for an edge it leaves to what is under it.</summary>
public sealed record StyleEdges
{
    public StyleBorder? Top { get; init; }
    public StyleBorder? Left { get; init; }
    public StyleBorder? Bottom { get; init; }
    public StyleBorder? Right { get; init; }
    public StyleBorder? InsideH { get; init; }
    public StyleBorder? InsideV { get; init; }
}

/// <summary>The parts of a table a style can letter apart, in Word's order of precedence, the last over the rest.</summary>
public enum TablePart
{
    WholeTable,
    Band1Vert,
    Band2Vert,
    Band1Horz,
    Band2Horz,
    FirstCol,
    LastCol,
    FirstRow,
    LastRow,
    NeCell,
    NwCell,
    SeCell,
    SwCell,
}

/// <summary>What one part of a style does: its cells' rules and fill, its text's emphasis and colour.</summary>
public sealed record StylePartLook
{
    public StyleEdges? Borders { get; init; }
    public string? Fill { get; init; }
    public bool? Bold { get; init; }
    public bool? Italic { get; init; }
    public bool? Caps { get; init; }
    public string? Colour { get; init; }
}

/// <summary>
/// A table style (Phase 61.2), as Word's w:style of type table: the table's
/// rules, and the look of each part (first row, banded rows, first column…)
/// that the table's look options switch on.
/// </summary>
public sealed record TableStyleDefinition
{
    public string Name { get; init; } = "";
    public StyleEdges Borders { get; init; } = new();
    public Dictionary<TablePart, StylePartLook> Parts { get; init; } = new();
    public int RowBand { get; init; } = 1;
    public int ColumnBand { get; init; } = 1;
}

/// <summary>Which of a style's parts a table shows, as Word's Table Style Options (its w:tblLook).</summary>
public sealed record TableLook
{
    public bool HeaderRow { get; init; } = true;
    public bool TotalRow { get; init; }
    public bool BandedRows { get; init; } = true;
    public bool FirstColumn { get; init; } = true;
    public bool LastColumn { get; init; }
    public bool BandedColumns { get; init; }

    /// <summary>Word's look of a new table: 04A0.</summary>
    public static readonly TableLook Default = new();
}

/// <summary>One cell's look under a style: its four rules, its fill, its text's emphasis.</summary>
public sealed record CellLook(StyleBorder Top, StyleBorder Left, StyleBorder Bottom, StyleBorder Right, string? Fill,
                              bool? Bold, bool? Italic, bool? Caps, string? Colour)
{
    public static readonly CellLook Plain = new(StyleBorder.None, StyleBorder.None, StyleBorder.None, StyleBorder.None, null, null, null, null, null);
}

/// <summary>
/// Word's table styles (Phase 61.2): the gallery's 105 (Table Grid, Table
/// Grid Light, Plain Table 1 to 5, Grid Table and List Table 1 to 7, each
/// plain and in six accents), from Assets/table-styles.json; a style read
/// from Word's XML; and a cell's look worked out as Word works it.
/// </summary>
public static class TableStyles
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static readonly Lazy<IReadOnlyList<TableStyleDefinition>> _gallery = new(LoadGallery);

    /// <summary>The gallery's styles, in Word's order.</summary>
    public static IReadOnlyList<TableStyleDefinition> Gallery => _gallery.Value;

    /// <summary>A style by name: the document's own first, then the gallery's; null for none.</summary>
    public static TableStyleDefinition? Find(string? name, IReadOnlyList<TableStyleDefinition>? own = null)
    {
        if (string.IsNullOrEmpty(name)) return null;
        return own?.FirstOrDefault(s => Same(s.Name, name)) ?? Gallery.FirstOrDefault(s => Same(s.Name, name));
    }

    /// <summary>Word names a style "Grid Table 4 - Accent 1" in its gallery and "Grid Table 4 Accent 1" in its XML: the same.</summary>
    public static bool Same(string a, string b) =>
        string.Equals(a.Replace(" - ", " "), b.Replace(" - ", " "), StringComparison.OrdinalIgnoreCase);

    /// <summary>Word's style id for a name: its letters and digits, the spaces dropped, as Word makes "GridTable4-Accent1".</summary>
    public static string IdOf(string name) =>
        new string(name.Replace(" - ", "-").Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());

    private static IReadOnlyList<TableStyleDefinition> LoadGallery()
    {
        var stream = typeof(TableStyles).Assembly.GetManifestResourceStream("SharpWriter.table-styles.json");
        if (stream == null) return Array.Empty<TableStyleDefinition>();
        using (stream) return Deserialize(stream);
    }

    // ---- reading Word's XML ----

    /// <summary>A style from Word's w:style element of type table; the colours as Word resolved them, its theme set aside.</summary>
    public static TableStyleDefinition Parse(XElement style)
    {
        var name = (string?)style.Element(W + "name")?.Attribute(W + "val") ?? (string?)style.Attribute(W + "styleId") ?? "";
        var tblPr = style.Element(W + "tblPr");
        var parts = new Dictionary<TablePart, StylePartLook>();
        var whole = PartOf(style);
        if (whole.Fill != null || whole.Bold != null || whole.Italic != null || whole.Colour != null || whole.Caps != null)
            parts[TablePart.WholeTable] = whole with { Borders = null };
        foreach (var part in style.Elements(W + "tblStylePr"))
        {
            var kind = (string?)part.Attribute(W + "type") switch
            {
                "wholeTable" => TablePart.WholeTable,
                "firstRow" => TablePart.FirstRow,
                "lastRow" => TablePart.LastRow,
                "firstCol" => TablePart.FirstCol,
                "lastCol" => TablePart.LastCol,
                "band1Vert" => TablePart.Band1Vert,
                "band2Vert" => TablePart.Band2Vert,
                "band1Horz" => TablePart.Band1Horz,
                "band2Horz" => TablePart.Band2Horz,
                "neCell" => TablePart.NeCell,
                "nwCell" => TablePart.NwCell,
                "seCell" => TablePart.SeCell,
                "swCell" => TablePart.SwCell,
                _ => (TablePart?)null,
            };
            if (kind is { } k) parts[k] = PartOf(part);
        }
        return new TableStyleDefinition
        {
            Name = name,
            Borders = EdgesOf(tblPr?.Element(W + "tblBorders")) ?? new StyleEdges(),
            Parts = parts,
            RowBand = Math.Max(1, (int?)tblPr?.Element(W + "tblStyleRowBandSize")?.Attribute(W + "val") ?? 1),
            ColumnBand = Math.Max(1, (int?)tblPr?.Element(W + "tblStyleColBandSize")?.Attribute(W + "val") ?? 1),
        };
    }

    private static StylePartLook PartOf(XElement part)
    {
        var rPr = part.Element(W + "rPr");
        var tcPr = part.Element(W + "tcPr");
        var fill = (string?)tcPr?.Element(W + "shd")?.Attribute(W + "fill");
        return new StylePartLook
        {
            Borders = EdgesOf(tcPr?.Element(W + "tcBorders")),
            Fill = fill is { Length: 6 } && !fill.Equals("auto", StringComparison.OrdinalIgnoreCase) ? "#" + fill.ToUpperInvariant() : null,
            Bold = OnOff(rPr?.Element(W + "b")),
            Italic = OnOff(rPr?.Element(W + "i")),
            Caps = OnOff(rPr?.Element(W + "caps")),
            Colour = (string?)rPr?.Element(W + "color")?.Attribute(W + "val") is { Length: 6 } colour && !colour.Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? "#" + colour.ToUpperInvariant() : null,
        };
    }

    private static bool? OnOff(XElement? element) =>
        element == null ? null : (string?)element.Attribute(W + "val") is not ("0" or "false" or "off");

    private static StyleEdges? EdgesOf(XElement? borders)
    {
        if (borders == null) return null;
        StyleBorder? Edge(string name)
        {
            var e = borders.Element(W + name) ?? (name == "left" ? borders.Element(W + "start") : name == "right" ? borders.Element(W + "end") : null);
            if (e == null) return null;
            var kind = (string?)e.Attribute(W + "val");
            if (kind is null or "nil" or "none") return StyleBorder.None;
            var size = double.TryParse((string?)e.Attribute(W + "sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s / 8 : 0.5;
            var colour = (string?)e.Attribute(W + "color") is { Length: 6 } c && !c.Equals("auto", StringComparison.OrdinalIgnoreCase) ? "#" + c.ToUpperInvariant() : "#000000";
            return new StyleBorder(Math.Max(0.25, size), colour, kind == "double" ? BorderStyle.Double : kind is "dotted" ? BorderStyle.Dotted : kind is "dashed" ? BorderStyle.Dashed : BorderStyle.Single);
        }
        return new StyleEdges { Top = Edge("top"), Left = Edge("left"), Bottom = Edge("bottom"), Right = Edge("right"), InsideH = Edge("insideH"), InsideV = Edge("insideV") };
    }

    // ---- a cell's look ----

    /// <summary>
    /// A cell's look, as Word works it out: the table's rules at its edges
    /// (inside rules between cells), then each part that covers it and the
    /// look switches on, in precedence, a later part's rules, fill and text
    /// over an earlier's. Bands count from the first row (or column) after
    /// the header row (or first column) when those are on.
    /// </summary>
    public static CellLook LookOf(TableStyleDefinition style, TableLook look, int rows, int columns, TableCellRef cell)
    {
        var (row, lastRow, column, lastColumn) = (cell.Row, cell.LastRow, cell.Column, cell.LastColumn);
        var t = style.Borders;
        StyleBorder Or(StyleBorder? b) => b ?? StyleBorder.None;
        var top = Or(row == 0 ? t.Top : t.InsideH);
        var bottom = Or(lastRow == rows - 1 ? t.Bottom : t.InsideH);
        var left = Or(column == 0 ? t.Left : t.InsideV);
        var right = Or(lastColumn == columns - 1 ? t.Right : t.InsideV);
        string? fill = null;
        bool? bold = null, italic = null, caps = null;
        string? colour = null;

        var header = look.HeaderRow && row == 0;
        var total = look.TotalRow && lastRow == rows - 1 && rows > 1;
        var first = look.FirstColumn && column == 0;
        var last = look.LastColumn && lastColumn == columns - 1 && columns > 1;
        var bandRow = row - (look.HeaderRow ? 1 : 0);
        var bandColumn = column - (look.FirstColumn ? 1 : 0);
        var covers = new List<TablePart> { TablePart.WholeTable };
        if (look.BandedColumns && !first && !last && bandColumn >= 0)
            covers.Add(bandColumn / style.ColumnBand % 2 == 0 ? TablePart.Band1Vert : TablePart.Band2Vert);
        if (look.BandedRows && !header && !total && bandRow >= 0)
            covers.Add(bandRow / style.RowBand % 2 == 0 ? TablePart.Band1Horz : TablePart.Band2Horz);
        if (first) covers.Add(TablePart.FirstCol);
        if (last) covers.Add(TablePart.LastCol);
        if (header) covers.Add(TablePart.FirstRow);
        if (total) covers.Add(TablePart.LastRow);
        if (header && last) covers.Add(TablePart.NeCell);
        if (header && first) covers.Add(TablePart.NwCell);
        if (total && last) covers.Add(TablePart.SeCell);
        if (total && first) covers.Add(TablePart.SwCell);

        foreach (var kind in covers)
        {
            if (!style.Parts.TryGetValue(kind, out var part)) continue;
            if (part.Borders is { } b)
            {
                var rowPart = kind is TablePart.FirstRow or TablePart.LastRow or TablePart.Band1Horz or TablePart.Band2Horz;
                var columnPart = kind is TablePart.FirstCol or TablePart.LastCol or TablePart.Band1Vert or TablePart.Band2Vert;
                // A row's part rules the row's top and foot, its own inside rules between its cells; a column's, the other way.
                top = (columnPart && row > 0 ? b.InsideH : b.Top) ?? top;
                bottom = (columnPart && lastRow < rows - 1 ? b.InsideH : b.Bottom) ?? bottom;
                left = (rowPart && column > 0 ? b.InsideV : b.Left) ?? left;
                right = (rowPart && lastColumn < columns - 1 ? b.InsideV : b.Right) ?? right;
            }
            fill = part.Fill ?? fill;
            bold = part.Bold ?? bold;
            italic = part.Italic ?? italic;
            caps = part.Caps ?? caps;
            colour = part.Colour ?? colour;
        }
        return new CellLook(top, left, bottom, right, fill, bold, italic, caps, colour);
    }

    /// <summary>
    /// A cell's run lettered as its table's style says, where the run has its
    /// paragraph style's own lettering (direct formatting stands, as in Word).
    /// </summary>
    public static CharacterFormat Shown(CharacterFormat run, CharacterFormat paragraphStyle, CellLook look) => run with
    {
        Bold = look.Bold is { } b && run.Bold == paragraphStyle.Bold ? b : run.Bold,
        Italic = look.Italic is { } i && run.Italic == paragraphStyle.Italic ? i : run.Italic,
        AllCaps = look.Caps is { } c && run.AllCaps == paragraphStyle.AllCaps ? c : run.AllCaps,
        Foreground = look.Colour is { } colour && run.Foreground == paragraphStyle.Foreground ? colour : run.Foreground,
    };

    // ---- the gallery's file ----

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static void Serialize(IEnumerable<TableStyleDefinition> styles, Stream output) =>
        JsonSerializer.Serialize(output, styles.ToList(), Json);

    public static IReadOnlyList<TableStyleDefinition> Deserialize(Stream input) =>
        JsonSerializer.Deserialize<List<TableStyleDefinition>>(input, Json) ?? new List<TableStyleDefinition>();
}

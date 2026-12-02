using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>Where Convert Text to Table and Table to Text cut, as Word's "Separate text at".</summary>
public enum TableSeparator
{
    Paragraphs,
    Tabs,
    Commas,
    Other,
}

/// <summary>How a table's columns take their widths (Phase 61), as Word's AutoFit.</summary>
public enum TableFit
{
    /// <summary>The widths it has: even across the text when none are set ("Fixed column width: Auto").</summary>
    Fixed,
    /// <summary>As wide as its text needs, up to the text's width (AutoFit to Contents).</summary>
    Contents,
    /// <summary>The text's full width, its columns in proportion (AutoFit to Window).</summary>
    Window,
}

/// <summary>
/// Table ▸ Convert (Phase 61), as Word's: Text to Table cuts each paragraph
/// into cells at a separator (or makes each paragraph a cell, filling rows of
/// so many columns), padding short rows with empty cells; Table to Text puts
/// each row back as a paragraph, its cells joined by the separator (or each
/// cell a paragraph). Lettering is kept, run by run.
/// </summary>
public static class TableConversion
{
    /// <summary>The character a separator cuts at; '\0' for paragraphs.</summary>
    public static char CharacterOf(TableSeparator separator, char other) => separator switch
    {
        TableSeparator.Tabs => '\t',
        TableSeparator.Commas => ',',
        TableSeparator.Other => other,
        _ => '\0',
    };

    /// <summary>
    /// What the dialog offers first, as Word's does: tabs when the text has
    /// any, else paragraphs; and as many columns as the most fields in a paragraph.
    /// </summary>
    public static (TableSeparator Separator, int Columns) Guess(IReadOnlyList<Paragraph> paragraphs)
    {
        if (paragraphs.Any(p => p.Text.Contains('\t')))
            return (TableSeparator.Tabs, Math.Max(1, paragraphs.Max(p => p.Text.Split('\t').Length)));
        return (TableSeparator.Paragraphs, 1);
    }

    /// <summary>How many columns the text makes when cut at a separator: its widest paragraph's fields.</summary>
    public static int ColumnsFor(IReadOnlyList<Paragraph> paragraphs, TableSeparator separator, char other)
    {
        var cut = CharacterOf(separator, other);
        if (cut == '\0') return 1;
        return Math.Clamp(paragraphs.Count == 0 ? 1 : paragraphs.Max(p => p.Text.Split(cut).Length), 1, TableOperations.MaxColumns);
    }

    /// <summary>How many rows the table will have.</summary>
    public static int RowsFor(IReadOnlyList<Paragraph> paragraphs, TableSeparator separator, char other, int columns)
    {
        columns = Math.Clamp(columns, 1, TableOperations.MaxColumns);
        var cut = CharacterOf(separator, other);
        if (cut == '\0') return (paragraphs.Count + columns - 1) / columns;
        return paragraphs.Sum(p => Math.Max(1, (p.Text.Split(cut).Length + columns - 1) / columns));
    }

    /// <summary>A paragraph cut at a character into pieces, each with its runs' lettering.</summary>
    public static List<Paragraph> Split(Paragraph paragraph, char cut)
    {
        var pieces = new List<List<Run>> { new() };
        foreach (var run in paragraph.Runs)
        {
            // Objects (pictures, equations, fields) are one character and never a separator.
            if (run.Length != run.Text.Length || !run.Text.Contains(cut)) { pieces[^1].Add(run); continue; }
            var parts = run.Text.Split(cut);
            for (var k = 0; k < parts.Length; k++)
            {
                if (k > 0) pieces.Add(new List<Run>());
                if (parts[k].Length > 0) pieces[^1].Add(new Run(parts[k], run.Format));
            }
        }
        return pieces.Select(runs => new Paragraph(runs, paragraph.Format)).ToList();
    }

    /// <summary>
    /// The paragraphs as a table: tagged cells in a new table, with an empty
    /// paragraph before it when it would start the document and after it when
    /// it would end it, as the model keeps. Each cell keeps its text's
    /// paragraph format, less list and frame.
    /// </summary>
    public static List<Paragraph> ToTable(
        IReadOnlyList<Paragraph> paragraphs, TableSeparator separator, char other, int columns,
        TableFit fit, int id, bool atStart, bool atEnd, TableFormat? template = null)
    {
        columns = Math.Clamp(columns, 1, TableOperations.MaxColumns);
        var cut = CharacterOf(separator, other);

        // The cells, row by row: a paragraph cut at the separator starts a row of its own.
        var rows = new List<List<Paragraph>>();
        if (cut == '\0')
        {
            for (var i = 0; i < paragraphs.Count; i += columns)
                rows.Add(paragraphs.Skip(i).Take(columns).ToList());
        }
        else
        {
            foreach (var paragraph in paragraphs)
            {
                var fields = Split(paragraph, cut);
                for (var i = 0; i < fields.Count; i += columns)
                    rows.Add(fields.Skip(i).Take(columns).ToList());
            }
        }
        rows = rows.Take(TableOperations.MaxRows).ToList();
        if (rows.Count == 0) rows.Add(new List<Paragraph>());

        var format = (template ?? new TableFormat()) with
        {
            Id = id,
            RowCount = rows.Count,
            ColumnCount = columns,
            ColumnWidths = Array.Empty<double>(),
            RowHeights = Array.Empty<double>(),
            Fit = fit,
        };

        static ParagraphFormat Plain(ParagraphFormat f) => f with
        {
            List = ListKind.None, ListLevel = 0, ListId = null, ListStartAt = null, ListTextAt = null, ListFromStyle = false,
            Frame = null, SectionEnd = null, BreakBefore = BreakKind.None, Table = null, Cell = null, Nested = null,
        };

        var result = new List<Paragraph>();
        if (atStart) result.Add(new Paragraph(Array.Empty<Run>(), Plain(paragraphs.FirstOrDefault()?.Format ?? ParagraphFormat.Default)));
        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < columns; c++)
            {
                var source = c < rows[r].Count ? rows[r][c] : null;
                var cell = Plain(source?.Format ?? paragraphs.FirstOrDefault()?.Format ?? ParagraphFormat.Default) with
                {
                    Table = format,
                    Cell = new TableCellRef { Row = r, Column = c },
                };
                result.Add(new Paragraph(source?.Runs ?? Array.Empty<Run>(), cell));
            }
        if (atEnd) result.Add(new Paragraph(Array.Empty<Run>(), Plain(paragraphs.LastOrDefault()?.Format ?? ParagraphFormat.Default)));
        return result;
    }

    /// <summary>
    /// A table's rows as paragraphs: a row's cells joined by the separator
    /// into one paragraph (a cell of several paragraphs breaks it there), or,
    /// with paragraphs, every cell's paragraphs one after another. A table
    /// nested in a cell becomes text too. In the tables the table was in, if any.
    /// </summary>
    public static List<Paragraph> ToText(TableRegion region, IReadOnlyList<Paragraph> paragraphs, TableSeparator separator, char other)
    {
        var cut = CharacterOf(separator, other);
        ParagraphFormat Outside(ParagraphFormat f) => (f with { Table = null, Cell = null, Nested = null }).WithTableLevels(region.Outer);

        var result = new List<Paragraph>();
        for (var row = 0; row < region.RowCount; row++)
        {
            List<Run>? line = null;
            ParagraphFormat? lineFormat = null;
            var first = true;
            foreach (var cell in region.Cells().Where(c => c.Row == row).OrderBy(c => c.Column))
            {
                var contents = region.Cell(cell.Row, cell.Column).Select(i => paragraphs[i]).ToList();
                if (contents.Count == 0) contents.Add(Paragraph.Empty);
                if (cut == '\0')
                {
                    result.AddRange(contents.Select(p => new Paragraph(p.Runs, Outside(p.Format))));
                    continue;
                }
                for (var k = 0; k < contents.Count; k++)
                {
                    var p = contents[k];
                    if (k == 0 && line != null)
                    {
                        // The next cell on the same line, after the separator.
                        if (!first) line.Add(new Run(cut.ToString(), p.Runs.FirstOrDefault()?.Format ?? line.LastOrDefault()?.Format));
                        line.AddRange(p.Runs);
                    }
                    else
                    {
                        if (line != null) result.Add(new Paragraph(line, lineFormat));
                        line = p.Runs.ToList();
                        lineFormat = Outside(p.Format);
                    }
                    first = false;
                }
            }
            if (line != null) result.Add(new Paragraph(line, lineFormat));
        }
        if (result.Count == 0) result.Add(new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default.WithTableLevels(region.Outer)));
        return result;
    }
}

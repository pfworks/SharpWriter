using System;
using System.Text;

namespace SharpWriter.TextMode;

/// <summary>One character cell: a character in a foreground colour on a background.</summary>
public readonly record struct Cell(char Char, string Foreground, string Background);

/// <summary>
/// A screen's worth of character cells — what a text-mode program wrote into
/// video memory. The menu bar, status line, function-key row, menus and dialogs
/// all draw into one of these, and <c>CellCanvas</c> paints it.
///
/// A cell can also be empty, meaning "nothing here": an overlay buffer leaves
/// most of the screen empty so the document shows through around a menu.
///
/// UI-free, so what a menu or dialog draws can be asserted cell by cell.
/// </summary>
public sealed class CellBuffer
{
    private readonly Cell?[,] _cells;

    public int Columns { get; }
    public int Rows { get; }

    public CellBuffer(int columns, int rows)
    {
        Columns = Math.Max(1, columns);
        Rows = Math.Max(1, rows);
        _cells = new Cell?[Columns, Rows];
    }

    public Cell? this[int column, int row] =>
        InBounds(column, row) ? _cells[column, row] : null;

    public bool InBounds(int column, int row) =>
        column >= 0 && column < Columns && row >= 0 && row < Rows;

    /// <summary>Raised when anything is written, so the canvas knows to repaint.</summary>
    public event Action? Changed;

    private int _batch;

    /// <summary>Groups many writes into one repaint.</summary>
    public IDisposable Batch()
    {
        _batch++;
        return new EndBatch(this);
    }

    private sealed class EndBatch(CellBuffer buffer) : IDisposable
    {
        private bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            if (--buffer._batch == 0) buffer.Changed?.Invoke();
        }
    }

    private void Touch()
    {
        if (_batch == 0) Changed?.Invoke();
    }

    public void Clear()
    {
        Array.Clear(_cells);
        Touch();
    }

    public void Set(int column, int row, char ch, string foreground, string background)
    {
        if (!InBounds(column, row)) return;
        _cells[column, row] = new Cell(ch, foreground, background);
        Touch();
    }

    /// <summary>Writes text from a cell rightwards, clipped at the edge.</summary>
    public void Write(int column, int row, string text, string foreground, string background)
    {
        using (Batch())
            for (var i = 0; i < text.Length; i++) Set(column + i, row, text[i], foreground, background);
    }

    /// <summary>Fills a rectangle with one character.</summary>
    public void Fill(int column, int row, int width, int height, char ch, string foreground, string background)
    {
        using (Batch())
            for (var r = row; r < row + height; r++)
                for (var c = column; c < column + width; c++)
                    Set(c, r, ch, foreground, background);
    }

    /// <summary>
    /// A box: frame and filled inside, single- or double-ruled — the frame a
    /// text-mode menu or dialog was drawn with.
    /// </summary>
    public void Box(int column, int row, int width, int height,
                    string foreground, string background, bool doubleRule = false)
    {
        if (width < 2 || height < 2) return;

        var (h, v, tl, tr, bl, br) = doubleRule
            ? ('═', '║', '╔', '╗', '╚', '╝')
            : ('─', '│', '┌', '┐', '└', '┘');

        using (Batch())
        {
            Fill(column + 1, row + 1, width - 2, height - 2, ' ', foreground, background);
            for (var c = column + 1; c < column + width - 1; c++)
            {
                Set(c, row, h, foreground, background);
                Set(c, row + height - 1, h, foreground, background);
            }
            for (var r = row + 1; r < row + height - 1; r++)
            {
                Set(column, r, v, foreground, background);
                Set(column + width - 1, r, v, foreground, background);
            }
            Set(column, row, tl, foreground, background);
            Set(column + width - 1, row, tr, foreground, background);
            Set(column, row + height - 1, bl, foreground, background);
            Set(column + width - 1, row + height - 1, br, foreground, background);
        }
    }

    /// <summary>
    /// A separator across a box: ├──┤, joined to the box's own sides.
    /// </summary>
    public void Rule(int column, int row, int width, string foreground, string background)
    {
        using (Batch())
        {
            Set(column, row, '├', foreground, background);
            for (var c = column + 1; c < column + width - 1; c++) Set(c, row, '─', foreground, background);
            Set(column + width - 1, row, '┤', foreground, background);
        }
    }

    /// <summary>
    /// The drop shadow text-mode dialogs cast: the cells below and to the
    /// right keep their characters but lose their colour, as the hardware did
    /// by rewriting only the attribute bytes.
    /// </summary>
    public void Shadow(int column, int row, int width, int height, string shadow)
    {
        using (Batch())
        {
            for (var r = row + 1; r <= row + height; r++)
                for (var c = column + width; c < column + width + 2; c++)
                    Darken(c, r, shadow);
            for (var c = column + 2; c < column + width + 2; c++)
                Darken(c, row + height, shadow);
        }
    }

    /// <summary>
    /// The background of a shadowed cell that has nothing of its own: a
    /// translucent black, so what is underneath shows through dimmed rather
    /// than being blanked out.
    /// </summary>
    public const string SeeThroughShadow = "#B0000000";

    private void Darken(int column, int row, string shadow)
    {
        if (!InBounds(column, row)) return;
        _cells[column, row] = _cells[column, row] is { } cell
            ? new Cell(cell.Char, shadow, "#000000")
            : new Cell('\0', shadow, SeeThroughShadow);
    }

    /// <summary>One row as plain text, empty cells as spaces — for tests and diagnostics.</summary>
    public string RowText(int row)
    {
        var sb = new StringBuilder(Columns);
        for (var c = 0; c < Columns; c++) sb.Append(_cells[c, row]?.Char ?? ' ');
        return sb.ToString();
    }
}

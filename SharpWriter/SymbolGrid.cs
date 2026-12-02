using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace SharpWriter;

/// <summary>
/// The symbol picker's grid: characters in cells, sixteen to a row, drawn in
/// one font. Lives in a ScrollViewer and draws only the rows in view, so a
/// block of twenty thousand ideographs costs no more than one of a hundred.
/// A character the font lacks is drawn dim, from whatever font has it.
/// Arrows, Home/End and the page keys move; Enter or a double-click chooses.
/// </summary>
public sealed class SymbolGrid : Control
{
    public const int Columns = 16;
    public const double Cell = 34;

    private IReadOnlyList<int> _characters = Array.Empty<int>();
    private int _selected = -1;
    private string _fontFamily = "Segoe UI";
    private ScrollViewer? _scroller;

    public SymbolGrid()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    /// <summary>A character was selected (by key or click): its code point, or -1 for none.</summary>
    public event Action<int>? SelectionChanged;

    /// <summary>Enter or a double-click: insert the selected character.</summary>
    public event Action<int>? Chosen;

    public IReadOnlyList<int> Characters
    {
        get => _characters;
        set
        {
            _characters = value;
            _selected = value.Count > 0 ? 0 : -1;
            InvalidateMeasure();
            InvalidateVisual();
            _scroller?.ScrollToHome();
            SelectionChanged?.Invoke(SelectedCharacter);
        }
    }

    public string GlyphFont
    {
        get => _fontFamily;
        set { _fontFamily = value; InvalidateVisual(); }
    }

    public int SelectedIndex => _selected;
    public int SelectedCharacter => _selected >= 0 && _selected < _characters.Count ? _characters[_selected] : -1;

    /// <summary>Selects a character when it is in the grid, scrolling it into view; false when it is not.</summary>
    public bool Select(int codePoint)
    {
        for (var i = 0; i < _characters.Count; i++)
            if (_characters[i] == codePoint) { SelectIndex(i); return true; }
        return false;
    }

    private void SelectIndex(int index)
    {
        if (_characters.Count == 0) return;
        _selected = Math.Clamp(index, 0, _characters.Count - 1);
        ScrollTo(CellRect(_selected));
        InvalidateVisual();
        SelectionChanged?.Invoke(SelectedCharacter);
    }

    /// <summary>Scrolls just enough for a cell to be in view.</summary>
    private void ScrollTo(Rect cell)
    {
        if (_scroller == null) return;
        var top = _scroller.Offset.Y;
        var height = _scroller.Viewport.Height;
        if (height <= 0) { _scroller.Offset = new Vector(0, cell.Y); return; }   // not laid out yet
        if (cell.Y < top) _scroller.Offset = new Vector(0, cell.Y);
        else if (cell.Bottom > top + height) _scroller.Offset = new Vector(0, cell.Bottom - height);
    }

    private static Rect CellRect(int index) => new(index % Columns * Cell, index / Columns * Cell, Cell, Cell);

    protected override Size MeasureOverride(Size availableSize) =>
        new(Columns * Cell + 1, Math.Max(1, (_characters.Count + Columns - 1) / Columns) * Cell + 1);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scroller = this.FindAncestorOfType<ScrollViewer>();
        if (_scroller != null) _scroller.ScrollChanged += (_, _) => InvalidateVisual();
    }

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

    public override void Render(DrawingContext context)
    {
        var background = Brush("SwEditorBackground", Brushes.White);
        var ink = Brush("SwEditorForeground", Brushes.Black);
        var dim = Brush("SwStatusDim", Brushes.Gray);
        var rule = new Pen(Brush("SwChromeBorder", Brushes.LightGray), 1);
        var accent = Brush("SwAccent", Brushes.SteelBlue);
        var onAccent = Brush("SwAccentForeground", Brushes.White);
        context.FillRectangle(background, new Rect(Bounds.Size));

        // Only the rows in view.
        var top = _scroller?.Offset.Y ?? 0;
        var height = _scroller?.Viewport.Height is > 0 and var h ? h : Bounds.Height;
        var firstRow = Math.Max(0, (int)(top / Cell));
        var lastRow = Math.Min((_characters.Count - 1) / Columns, (int)((top + height) / Cell) + 1);

        var typeface = new Typeface(_fontFamily);
        FontManager.Current.TryGetGlyphTypeface(typeface, out var glyphs);
        for (var row = firstRow; row <= lastRow; row++)
        {
            for (var column = 0; column < Columns; column++)
            {
                var index = row * Columns + column;
                if (index >= _characters.Count) break;
                var rect = CellRect(index);
                var selected = index == _selected;
                if (selected) context.FillRectangle(accent, rect);
                context.DrawRectangle(rule, rect.Translate(new Vector(0.5, 0.5)));

                var codePoint = _characters[index];
                var has = glyphs == null || glyphs.TryGetGlyph((uint)codePoint, out var glyph) && glyph != 0;
                var text = new FormattedText(char.ConvertFromUtf32(codePoint), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    typeface, 20, selected ? onAccent : has ? ink : dim);
                using (context.PushClip(rect.Deflate(1)))   // a wide glyph stays in its cell
                    context.DrawText(text, new Point(rect.X + Math.Max(1, (Cell - text.Width) / 2), rect.Y + (Cell - text.Height) / 2));
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        var index = (int)(p.Y / Cell) * Columns + (int)(p.X / Cell);
        if (p.X >= Columns * Cell || index >= _characters.Count) return;
        SelectIndex(index);
        if (e.ClickCount >= 2) Chosen?.Invoke(SelectedCharacter);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var page = Math.Max(1, (int)((_scroller?.Viewport.Height ?? Cell * 8) / Cell) - 1) * Columns;
        int? to = e.Key switch
        {
            Key.Left => _selected - 1,
            Key.Right => _selected + 1,
            Key.Up => _selected - Columns,
            Key.Down => _selected + Columns,
            Key.PageUp => _selected - page,
            Key.PageDown => _selected + page,
            Key.Home => e.KeyModifiers.HasFlag(KeyModifiers.Control) ? 0 : _selected - _selected % Columns,
            Key.End => e.KeyModifiers.HasFlag(KeyModifiers.Control) ? _characters.Count - 1 : Math.Min(_characters.Count - 1, _selected - _selected % Columns + Columns - 1),
            _ => null,
        };
        if (to is { } target)
        {
            SelectIndex(target);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && SelectedCharacter >= 0)
        {
            Chosen?.Invoke(SelectedCharacter);
            e.Handled = true;
        }
    }
}

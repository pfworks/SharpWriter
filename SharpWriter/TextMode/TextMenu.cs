using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.TextMode;

/// <summary>One item in a text-mode menu, built from the real menu so the two cannot disagree.</summary>
public sealed class MenuNode
{
    public string Label { get; init; } = "";

    /// <summary>Index in <see cref="Label"/> of the access key, or -1.</summary>
    public int HotkeyIndex { get; init; } = -1;

    /// <summary>The shortcut shown at the right, e.g. "Ctrl+S" or "F3".</summary>
    public string Gesture { get; init; } = "";

    public bool Enabled { get; init; } = true;
    public bool IsSeparator { get; init; }

    public IReadOnlyList<MenuNode> Children { get; init; } = Array.Empty<MenuNode>();

    /// <summary>What choosing it does: the real menu item's click.</summary>
    public Action? Activate { get; init; }

    public bool HasChildren => Children.Count > 0;

    public char Hotkey => HotkeyIndex >= 0 && HotkeyIndex < Label.Length ? char.ToUpperInvariant(Label[HotkeyIndex]) : '\0';

    /// <summary>
    /// A node from a header in the menus' own convention: an underscore before
    /// the access key, and the check and bullet marks the menus use for state.
    /// </summary>
    public static MenuNode FromHeader(string header, string gesture = "", bool enabled = true,
                                      IReadOnlyList<MenuNode>? children = null, Action? activate = null)
    {
        var at = header.IndexOf('_');
        var label = header.Replace("_", "");
        return new MenuNode
        {
            Label = label,
            HotkeyIndex = at >= 0 && at < label.Length ? at : -1,
            Gesture = gesture,
            Enabled = enabled,
            Children = children ?? Array.Empty<MenuNode>(),
            Activate = activate,
        };
    }

    public static MenuNode Separator() => new() { IsSeparator = true, Enabled = false };
}

/// <summary>
/// A text-mode menu bar and its pull-down menus: the state, the keys and the
/// drawing.
///
/// Kept apart from any UI so its behaviour is testable: what Left does with a
/// submenu open, where a dropdown lands near the screen's edge, that a letter
/// picks from the menu actually open. The window supplies the items, built
/// from its real menus each time the bar is activated, and the keys.
/// </summary>
public sealed class TextMenu
{
    private readonly Func<IReadOnlyList<MenuNode>> _source;
    private IReadOnlyList<MenuNode> _bar = Array.Empty<MenuNode>();

    /// <summary>The open menus, outermost first, each with its highlighted item.</summary>
    private readonly List<(MenuNode Menu, int Highlight)> _open = new();

    /// <summary>
    /// The first item showing in each open menu. A menu longer than the screen
    /// scrolls — a 25-row screen cannot show the Format menu whole — and the
    /// highlight is always kept in view.
    /// </summary>
    private readonly List<int> _scroll = new();

    /// <summary>The screen size menus were last laid out for, so scrolling knows how much shows.</summary>
    private int _rows = 25;

    /// <summary>The first item showing in an open menu.</summary>
    public int ScrollOf(int level) => level < _scroll.Count ? _scroll[level] : 0;

    public TextMenu(Func<IReadOnlyList<MenuNode>> source) => _source = source;

    /// <summary>True while the bar has the keyboard: highlighted, or with a menu down.</summary>
    public bool Active { get; private set; }

    /// <summary>The highlighted top-level menu.</summary>
    public int Top { get; private set; }

    public IReadOnlyList<MenuNode> Bar => _bar;

    /// <summary>How many menus are open; 0 when only the bar is highlighted.</summary>
    public int Depth => _open.Count;

    /// <summary>The highlighted item in the innermost open menu, or -1.</summary>
    public int Highlight => _open.Count == 0 ? -1 : _open[^1].Highlight;

    /// <summary>Raised whenever what should be on screen changes.</summary>
    public event Action? Changed;

    private int _columns = 80;

    /// <summary>Settles each open menu's scroll for the screen, then tells the window.</summary>
    private void Notify()
    {
        Boxes(_columns, _rows);
        Changed?.Invoke();
    }

    // ========================================
    // STATE
    // ========================================

    /// <summary>The bar takes the keyboard, its first menu highlighted but not opened — F10, or Alt alone.</summary>
    public void ActivateBar()
    {
        _bar = _source();
        _popup = null;
        Active = true;
        Top = 0;
        _open.Clear();
        Notify();
    }

    /// <summary>Where a popup menu was opened — a right-click — or null for the bar's own menus.</summary>
    private (int Column, int Row)? _popup;

    public bool IsPopup => _popup != null;

    /// <summary>
    /// A menu on its own at a cell, not hanging from the bar: the right-click
    /// menu. It behaves as any open menu, but Left and Right do not wander off
    /// to the bar's menus, and Esc closes it outright.
    /// </summary>
    public void OpenPopup(IReadOnlyList<MenuNode> items, int column, int row)
    {
        if (_bar.Count == 0) _bar = _source();
        var menu = new MenuNode { Children = items };

        Active = true;
        _popup = (column, row);
        _open.Clear();
        _open.Add((menu, First(menu)));
        Notify();
    }

    /// <summary>Opens a top-level menu by index.</summary>
    public void OpenTop(int index)
    {
        if (!Active || _bar.Count == 0) _bar = _source();
        if (_bar.Count == 0) return;

        Active = true;
        _popup = null;
        Top = (index % _bar.Count + _bar.Count) % _bar.Count;
        _open.Clear();
        _open.Add((_bar[Top], First(_bar[Top])));
        Notify();
    }

    /// <summary>Opens the top-level menu whose access key this is; false when none is.</summary>
    public bool OpenTopByKey(char key)
    {
        var bar = Active ? _bar : _source();
        var index = bar.ToList().FindIndex(n => n.Hotkey == char.ToUpperInvariant(key));
        if (index < 0) return false;

        _bar = bar;
        OpenTop(index);
        return true;
    }

    public void Close()
    {
        Active = false;
        _popup = null;
        _open.Clear();
        Notify();
    }

    private static int First(MenuNode menu) => Step(menu, -1, 1);

    /// <summary>The next selectable item from <paramref name="from"/> in a direction, wrapping.</summary>
    private static int Step(MenuNode menu, int from, int direction)
    {
        var count = menu.Children.Count;
        for (var i = 1; i <= count; i++)
        {
            var index = ((from + direction * i) % count + count) % count;
            if (!menu.Children[index].IsSeparator && menu.Children[index].Enabled) return index;
        }
        return -1;
    }

    // ========================================
    // KEYS
    // ========================================

    public enum Key { Up, Down, Left, Right, Enter, Escape }

    /// <summary>A navigation key. Returns false when the menu is not active.</summary>
    public bool Press(Key key)
    {
        if (!Active) return false;

        switch (key)
        {
            case Key.Escape:
                // One level at a time; from the bar alone, or a popup's own
                // menu, out altogether.
                if (_popup != null && _open.Count <= 1) { Close(); return true; }
                if (_open.Count > 0) _open.RemoveAt(_open.Count - 1);
                else Active = false;
                break;

            case Key.Left:
                if (_open.Count > 1) _open.RemoveAt(_open.Count - 1);
                else if (_popup == null) MoveTop(-1);
                break;

            case Key.Right:
                if (_open.Count > 0 && Current is { HasChildren: true } parent) OpenChild(parent);
                else if (_popup == null) MoveTop(1);
                break;

            case Key.Up:
            case Key.Down:
                if (_open.Count == 0) { OpenTop(Top); return true; }
                var (menu, highlight) = _open[^1];
                _open[^1] = (menu, Step(menu, highlight, key == Key.Down ? 1 : -1));
                break;

            case Key.Enter:
                if (_open.Count == 0) { OpenTop(Top); return true; }
                if (Current is { } item) Choose(item);
                return true;
        }

        Notify();
        return true;
    }

    /// <summary>A letter or digit: the access key of something in the menu that is open.</summary>
    public bool PressLetter(char letter)
    {
        if (!Active) return false;
        letter = char.ToUpperInvariant(letter);

        if (_open.Count == 0) return OpenTopByKey(letter) || true;

        var menu = _open[^1].Menu;
        var index = menu.Children.ToList().FindIndex(n => n.Enabled && !n.IsSeparator && n.Hotkey == letter);

        // A letter this menu does not use does nothing.
        if (index < 0) return true;

        _open[^1] = (menu, index);
        Choose(menu.Children[index]);
        return true;
    }

    private MenuNode? Current =>
        _open.Count == 0 || _open[^1].Highlight < 0 ? null : _open[^1].Menu.Children[_open[^1].Highlight];

    private void MoveTop(int direction)
    {
        if (_bar.Count == 0) return;
        var wasOpen = _open.Count > 0;
        Top = ((Top + direction) % _bar.Count + _bar.Count) % _bar.Count;
        _open.Clear();
        if (wasOpen) _open.Add((_bar[Top], First(_bar[Top])));
    }

    private void OpenChild(MenuNode parent)
    {
        _open.Add((parent, First(parent)));
        Notify();
    }

    /// <summary>Opens a submenu, or closes everything and carries the item out.</summary>
    private void Choose(MenuNode item)
    {
        if (!item.Enabled || item.IsSeparator) return;

        if (item.HasChildren)
        {
            OpenChild(item);
            return;
        }

        Close();
        item.Activate?.Invoke();
    }

    // ========================================
    // LAYOUT
    // ========================================

    /// <summary>Where a top-level title sits on the bar: its column, and its width including padding.</summary>
    public IReadOnlyList<(int Column, int Width)> BarSlots()
    {
        var slots = new List<(int, int)>();
        var column = 1;
        foreach (var node in _bar)
        {
            var width = node.Label.Length + 2;
            slots.Add((column, width));
            column += width;
        }
        return slots;
    }

    /// <summary>
    /// Every open menu's box: column, row, width and height, outermost first.
    /// A dropdown hangs under its title; a submenu opens beside the item that
    /// opened it; both are pushed back on screen at the edges. A menu too long
    /// for the screen is cut to fit and scrolls; working that out here also
    /// settles each menu's scroll so its highlight is in view.
    /// </summary>
    public IReadOnlyList<(int Column, int Row, int Width, int Height)> Boxes(int columns, int rows)
    {
        _columns = columns;
        _rows = rows;

        while (_scroll.Count < _open.Count) _scroll.Add(0);
        if (_scroll.Count > _open.Count) _scroll.RemoveRange(_open.Count, _scroll.Count - _open.Count);

        var boxes = new List<(int, int, int, int)>();
        var slots = BarSlots();

        for (var level = 0; level < _open.Count; level++)
        {
            var (menu, highlight) = _open[level];
            var count = menu.Children.Count;
            var labelWidth = count == 0 ? 0 : menu.Children.Max(c => c.Label.Length);
            var gestureWidth = count == 0 ? 0 : menu.Children.Max(c => c.Gesture.Length);
            var width = 2 + 1 + labelWidth + (gestureWidth > 0 ? gestureWidth + 3 : 0) + 3;

            // Below the bar there are rows - 1 rows to use.
            var height = Math.Min(count + 2, Math.Max(3, rows - 1));

            int column, row;
            if (level == 0 && _popup is { } at)
            {
                // A popup opens just below and right of where it was asked for.
                column = at.Column;
                row = at.Row + 1;
            }
            else if (level == 0)
            {
                column = slots.Count > Top ? slots[Top].Column - 1 : 0;
                row = 1;
            }
            else
            {
                // Level with the item that opened it, where that item is showing.
                var (pc, pr, pw, _) = boxes[level - 1];
                column = pc + pw - 1;
                row = pr + 1 + _open[level - 1].Highlight - _scroll[level - 1];
            }

            column = Math.Clamp(column, 0, Math.Max(0, columns - width - 2));
            row = Math.Clamp(row, 1, Math.Max(1, rows - height));
            boxes.Add((column, row, width, height));

            // Keep the highlight in view.
            var visible = height - 2;
            var scroll = _scroll[level];
            if (highlight >= 0)
            {
                if (highlight < scroll) scroll = highlight;
                if (highlight >= scroll + visible) scroll = highlight - visible + 1;
            }
            _scroll[level] = Math.Clamp(scroll, 0, Math.Max(0, count - visible));
        }

        return boxes;
    }

    /// <summary>What is under a cell: a bar title, an item of an open menu, or nothing.</summary>
    public (int Top, int Level, int Item) HitTest(int column, int row, int columns, int rows)
    {
        var boxes = Boxes(columns, rows);
        for (var level = boxes.Count - 1; level >= 0; level--)
        {
            var (c, r, w, h) = boxes[level];
            if (column > c && column < c + w - 1 && row > r && row < r + h - 1)
                return (-1, level, _scroll[level] + row - r - 1);
        }

        if (row == 0)
        {
            var slots = BarSlots();
            for (var i = 0; i < slots.Count; i++)
                if (column >= slots[i].Column && column < slots[i].Column + slots[i].Width) return (i, -1, -1);
        }

        return (-1, -1, -1);
    }

    /// <summary>A click: on a bar title it opens that menu; on an item it chooses it; elsewhere it closes.</summary>
    public void Click(int column, int row, int columns, int rows)
    {
        if (!Active) _bar = _source();

        var (top, level, item) = HitTest(column, row, columns, rows);
        if (top >= 0) { OpenTop(top); return; }

        if (level >= 0 && item >= 0)
        {
            while (_open.Count > level + 1) _open.RemoveAt(_open.Count - 1);
            var menu = _open[level].Menu;
            if (item < menu.Children.Count && !menu.Children[item].IsSeparator && menu.Children[item].Enabled)
            {
                _open[level] = (menu, item);
                Choose(menu.Children[item]);
            }
            Notify();
            return;
        }

        Close();
    }

    // ========================================
    // DRAWING
    // ========================================

    /// <summary>The bar, across one row of a buffer.</summary>
    public void DrawBar(CellBuffer buffer, int row, TextModePalette palette)
    {
        // Built afresh while closed: a menu can come and go (an adventure's).
        if (!Active) _bar = _source();

        using (buffer.Batch())
        {
            buffer.Fill(0, row, buffer.Columns, 1, ' ', palette.BarForeground, palette.BarBackground);

            var slots = BarSlots();
            for (var i = 0; i < _bar.Count && i < slots.Count; i++)
            {
                var highlighted = Active && _popup == null && i == Top;
                var (fg, bg) = highlighted
                    ? (palette.BarBackground, palette.BarForeground)
                    : (palette.BarForeground, palette.BarBackground);

                buffer.Write(slots[i].Column, row, $" {_bar[i].Label} ", fg, bg);
                if (_bar[i].HotkeyIndex >= 0 && !highlighted)
                {
                    buffer.Set(slots[i].Column + 1 + _bar[i].HotkeyIndex, row,
                               _bar[i].Label[_bar[i].HotkeyIndex], palette.BarHotkey, bg);
                }
            }
        }
    }

    /// <summary>The open menus, as boxes with shadows, into an overlay buffer.</summary>
    public void DrawMenus(CellBuffer buffer, TextModePalette palette)
    {
        using (buffer.Batch())
        {
            var boxes = Boxes(buffer.Columns, buffer.Rows);
            for (var level = 0; level < boxes.Count; level++)
            {
                var (column, row, width, height) = boxes[level];
                var (menu, highlight) = _open[level];

                buffer.Box(column, row, width, height, palette.BarForeground, palette.BarBackground);
                buffer.Shadow(column, row, width, height, palette.Shadow);

                // A menu cut to fit says so on its frame.
                var scroll = _scroll[level];
                var visible = height - 2;
                if (scroll > 0)
                    buffer.Set(column + width - 3, row, '▲', palette.BarForeground, palette.BarBackground);
                if (scroll + visible < menu.Children.Count)
                    buffer.Set(column + width - 3, row + height - 1, '▼', palette.BarForeground, palette.BarBackground);

                for (var i = scroll; i < Math.Min(menu.Children.Count, scroll + visible); i++)
                {
                    var item = menu.Children[i];
                    var y = row + 1 + i - scroll;

                    if (item.IsSeparator)
                    {
                        buffer.Rule(column, y, width, palette.BarForeground, palette.BarBackground);
                        continue;
                    }

                    var selected = i == highlight;
                    var fg = !item.Enabled ? palette.Shadow : selected ? palette.BarBackground : palette.BarForeground;
                    var bg = selected ? palette.BarForeground : palette.BarBackground;

                    var inner = width - 2;
                    var line = (" " + item.Label).PadRight(inner);
                    if (item.Gesture.Length > 0)
                        line = line[..Math.Max(0, inner - item.Gesture.Length - 2)] + item.Gesture.PadRight(item.Gesture.Length + 2);
                    if (item.HasChildren) line = line[..(inner - 2)] + "► ";

                    buffer.Write(column + 1, y, line[..Math.Min(line.Length, inner)], fg, bg);

                    if (item.HotkeyIndex >= 0 && item.Enabled && !selected)
                        buffer.Set(column + 2 + item.HotkeyIndex, y, item.Label[item.HotkeyIndex], palette.BarHotkey, bg);
                }
            }
        }
    }
}

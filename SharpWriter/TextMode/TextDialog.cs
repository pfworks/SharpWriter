using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.TextMode;

/// <summary>A key a text dialog understands; characters arrive separately, as typed.</summary>
public enum DialogKey
{
    Tab, BackTab, Up, Down, Left, Right, Home, End, PageUp, PageDown,
    Enter, Escape, Space, Backspace, Delete,
}

/// <summary>
/// One control in a text-mode dialog, at a cell position inside the dialog's
/// frame. Draws itself into the screen's cells and takes keys when focused.
/// </summary>
public abstract class TextControl
{
    /// <summary>Column and row inside the frame, 0-based.</summary>
    public int Column { get; init; }
    public int Row { get; init; }

    public virtual bool Focusable => true;

    /// <summary>The access key, upper-case, or '\0'.</summary>
    public virtual char Hotkey => '\0';

    /// <summary>Whether this control wants typed characters when focused, rather than treating them as access keys.</summary>
    public virtual bool TakesText => false;

    public TextDialog Dialog { get; internal set; } = null!;

    public abstract void Draw(CellBuffer buffer, int left, int top, TextModePalette palette, bool focused);

    /// <summary>A key while focused; true when used.</summary>
    public virtual bool Key(DialogKey key) => false;

    /// <summary>Typed characters while focused; true when used.</summary>
    public virtual bool Type(string text) => false;

    /// <summary>What its access key does: focus it, and for a button or box, press it.</summary>
    public virtual void Activate() => Dialog.Focus(this);

    /// <summary>The cells it takes up, for clicks: column, row, width, height inside the frame.</summary>
    public abstract (int Column, int Row, int Width, int Height) Area { get; }

    /// <summary>A click inside its area, in cells from its own top-left.</summary>
    public virtual void Click(int column, int row) => Activate();

    /// <summary>Where the cursor is drawn when focused, inside the frame; null for none.</summary>
    public virtual (int Column, int Row)? Cursor => null;

    /// <summary>Splits "_Find what:" into its text and the index of its access key.</summary>
    protected static (string Text, int Index) Mnemonic(string label)
    {
        var at = label.IndexOf('_');
        return at < 0 ? (label, -1) : (label.Remove(at, 1), at);
    }

    protected static char KeyAt(string text, int index) =>
        index >= 0 && index < text.Length ? char.ToUpperInvariant(text[index]) : '\0';
}

/// <summary>Static text. A label with an access key focuses the control after it, as in every dialog.</summary>
public sealed class TextLabel : TextControl
{
    private string _text = "";
    private int _hotkey = -1;

    public string Text
    {
        get => _text;
        set
        {
            (_text, _hotkey) = Mnemonic(value ?? "");
            Dialog?.Changed();
        }
    }

    /// <summary>Bright, for a heading or a value that matters.</summary>
    public bool Bright { get; init; }

    /// <summary>
    /// A label for text that is not ours to mark up — a file name, a message —
    /// where an underscore is just an underscore, not an access key.
    /// </summary>
    public static TextLabel Literal(string text, int column = 0, int row = 0, bool bright = false) =>
        new(text, literal: true) { Column = column, Row = row, Bright = bright };

    public TextLabel(string text) : this(text, literal: false) { }

    private TextLabel(string text, bool literal) =>
        (_text, _hotkey) = literal ? (text, -1) : Mnemonic(text);

    public override bool Focusable => false;
    public override char Hotkey => KeyAt(_text, _hotkey);
    public override (int, int, int, int) Area => (Column, Row, _text.Length, 1);

    public override void Activate() => Dialog.FocusAfter(this);

    public override void Draw(CellBuffer buffer, int left, int top, TextModePalette palette, bool focused)
    {
        var fg = Bright ? palette.Bright : palette.DialogForeground;
        buffer.Write(left + Column, top + Row, _text, fg, palette.DialogBackground);
        if (_hotkey >= 0)
            buffer.Set(left + Column + _hotkey, top + Row, _text[_hotkey], palette.DialogHotkey, palette.DialogBackground);
    }
}

/// <summary>A one-line input field, drawn as a bar of cells the text is typed into.</summary>
public sealed class TextField : TextControl
{
    private string _text;
    private int _caret;
    private int _scroll;
    private bool _selectAll = true;

    public int Width { get; init; } = 20;

    public TextField(string text = "")
    {
        _text = text;
        _caret = text.Length;
    }

    public string Text
    {
        get => _text;
        set
        {
            _text = value ?? "";
            _caret = _text.Length;
            _selectAll = true;
            Dialog?.Changed();
        }
    }

    /// <summary>Raised whenever the text changes as it is typed.</summary>
    public event Action<string>? TextChanged;

    public override bool TakesText => true;
    public override (int, int, int, int) Area => (Column, Row, Width, 1);

    /// <summary>
    /// The whole text is selected on arrival, as in any dialog, so typing
    /// replaces a default rather than appending to it.
    /// </summary>
    public void SelectAll() => _selectAll = true;

    public override bool Type(string text)
    {
        if (_selectAll) { _text = ""; _caret = 0; _selectAll = false; }
        _text = _text.Insert(_caret, text);
        _caret += text.Length;
        Edited();
        return true;
    }

    public override bool Key(DialogKey key)
    {
        var editing = key is DialogKey.Backspace or DialogKey.Delete;
        if (_selectAll && editing) { _text = ""; _caret = 0; _selectAll = false; Edited(); return true; }

        switch (key)
        {
            case DialogKey.Left: _selectAll = false; _caret = Math.Max(0, _caret - 1); break;
            case DialogKey.Right: _selectAll = false; _caret = Math.Min(_text.Length, _caret + 1); break;
            case DialogKey.Home: _selectAll = false; _caret = 0; break;
            case DialogKey.End: _selectAll = false; _caret = _text.Length; break;
            case DialogKey.Backspace:
                if (_caret == 0) return true;
                _text = _text.Remove(--_caret, 1);
                Edited();
                return true;
            case DialogKey.Delete:
                if (_caret >= _text.Length) return true;
                _text = _text.Remove(_caret, 1);
                Edited();
                return true;
            default:
                return false;
        }

        Dialog.Changed();
        return true;
    }

    private void Edited()
    {
        TextChanged?.Invoke(_text);
        Dialog.Changed();
    }

    public override void Click(int column, int row)
    {
        Dialog.Focus(this);
        _selectAll = false;
        _caret = Math.Clamp(_scroll + column, 0, _text.Length);
        Dialog.Changed();
    }

    public override (int Column, int Row)? Cursor => (Column + _caret - _scroll, Row);

    public override void Draw(CellBuffer buffer, int left, int top, TextModePalette palette, bool focused)
    {
        // Keep the caret in view in a field narrower than its text.
        if (_caret < _scroll) _scroll = _caret;
        if (_caret >= _scroll + Width) _scroll = _caret - Width + 1;

        var visible = _text.Length > _scroll ? _text[_scroll..] : "";
        if (visible.Length > Width) visible = visible[..Width];

        // Fields in reverse video, the selection in the opposite again.
        var (fg, bg) = (palette.DialogBackground, palette.DialogForeground);
        buffer.Fill(left + Column, top + Row, Width, 1, ' ', fg, bg);

        if (focused && _selectAll && visible.Length > 0)
            buffer.Write(left + Column, top + Row, visible, palette.SelectionForeground, palette.SelectionBackground);
        else
            buffer.Write(left + Column, top + Row, visible, fg, bg);
    }
}

/// <summary>[X] Label — a checkbox.</summary>
public sealed class TextCheck : TextControl
{
    private readonly string _label;
    private readonly int _hotkey;

    public bool IsChecked { get; set; }

    public TextCheck(string label, bool isChecked = false)
    {
        (_label, _hotkey) = Mnemonic(label);
        IsChecked = isChecked;
    }

    public event Action<bool>? Toggled;

    public override char Hotkey => KeyAt(_label, _hotkey);
    public override (int, int, int, int) Area => (Column, Row, _label.Length + 4, 1);
    public override (int Column, int Row)? Cursor => (Column + 1, Row);

    public override void Activate()
    {
        Dialog.Focus(this);
        Toggle();
    }

    public override bool Key(DialogKey key)
    {
        if (key != DialogKey.Space) return false;
        Toggle();
        return true;
    }

    private void Toggle()
    {
        IsChecked = !IsChecked;
        Toggled?.Invoke(IsChecked);
        Dialog.Changed();
    }

    public override void Draw(CellBuffer buffer, int left, int top, TextModePalette palette, bool focused)
    {
        var fg = focused ? palette.Bright : palette.DialogForeground;
        buffer.Write(left + Column, top + Row, $"[{(IsChecked ? 'X' : ' ')}] {_label}", fg, palette.DialogBackground);
        if (_hotkey >= 0)
            buffer.Set(left + Column + 4 + _hotkey, top + Row, _label[_hotkey], palette.DialogHotkey, palette.DialogBackground);
    }
}

/// <summary>A set of mutually exclusive choices: (•) One  ( ) Two. Arrows move within it.</summary>
public sealed class TextRadioGroup : TextControl
{
    private readonly List<(string Text, int Hotkey)> _options;

    /// <summary>Lay the options out across one row rather than down.</summary>
    public bool Across { get; init; }

    public int Selected { get; private set; }

    private bool _enabled = true;

    /// <summary>
    /// A disabled group is drawn dim, shows its choice, and cannot be focused
    /// or changed by the user — what the printer cannot do, say. The program
    /// can still select in it.
    /// </summary>
    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; Dialog?.Changed(); }
    }

    public TextRadioGroup(IEnumerable<string> options, int selected = 0)
    {
        _options = options.Select(Mnemonic).ToList();
        Selected = Math.Clamp(selected, 0, Math.Max(0, _options.Count - 1));
    }

    public event Action<int>? SelectionChanged;

    public override bool Focusable => _enabled;

    /// <summary>Each option has its own access key; the group answers for all of them.</summary>
    public override char Hotkey => '\0';
    public IEnumerable<char> Hotkeys => _enabled ? _options.Select(o => KeyAt(o.Text, o.Hotkey)) : Enumerable.Empty<char>();

    private (int Column, int Row) Position(int index)
    {
        if (!Across) return (Column, Row + index);
        var column = Column;
        for (var i = 0; i < index; i++) column += _options[i].Text.Length + 6;
        return (column, Row);
    }

    public override (int, int, int, int) Area =>
        Across
            ? (Column, Row, Position(_options.Count - 1).Column - Column + _options[^1].Text.Length + 4, 1)
            : (Column, Row, _options.Max(o => o.Text.Length) + 4, _options.Count);

    public override (int Column, int Row)? Cursor => (Position(Selected).Column + 1, Position(Selected).Row);

    public void Select(int index)
    {
        if (index < 0 || index >= _options.Count) return;
        Selected = index;
        SelectionChanged?.Invoke(index);
        Dialog.Changed();
    }

    /// <summary>The option whose access key this is; false when none.</summary>
    public bool SelectByKey(char key)
    {
        if (!_enabled) return false;
        var index = _options.FindIndex(o => KeyAt(o.Text, o.Hotkey) == key);
        if (index < 0) return false;
        Dialog.Focus(this);
        Select(index);
        return true;
    }

    public override bool Key(DialogKey key)
    {
        if (!_enabled) return false;
        var step = key switch
        {
            DialogKey.Up or DialogKey.Left => -1,
            DialogKey.Down or DialogKey.Right => 1,
            _ => 0,
        };
        if (step == 0) return false;
        Select((Selected + step + _options.Count) % _options.Count);
        return true;
    }

    public override void Click(int column, int row)
    {
        if (!_enabled) return;
        Dialog.Focus(this);
        for (var i = 0; i < _options.Count; i++)
        {
            var (c, r) = Position(i);
            if (r - Row == row && column >= c - Column && column < c - Column + _options[i].Text.Length + 4)
                Select(i);
        }
    }

    public override void Draw(CellBuffer buffer, int left, int top, TextModePalette palette, bool focused)
    {
        for (var i = 0; i < _options.Count; i++)
        {
            var (c, r) = Position(i);
            var (text, hotkey) = _options[i];
            var fg = !_enabled ? palette.Shadow
                   : focused && i == Selected ? palette.Bright : palette.DialogForeground;

            buffer.Write(left + c, top + r, $"({(i == Selected ? '•' : ' ')}) {text}", fg, palette.DialogBackground);
            if (hotkey >= 0 && _enabled)
                buffer.Set(left + c + 4 + hotkey, top + r, text[hotkey], palette.DialogHotkey, palette.DialogBackground);
        }
    }
}

/// <summary>A scrolling list to choose from — files, printers, paper sizes.</summary>
public sealed class TextList : TextControl
{
    private IReadOnlyList<string> _items;
    private int _scroll;

    public int Width { get; init; } = 30;
    public int Height { get; init; } = 6;

    public int Selected { get; private set; }

    public TextList(IReadOnlyList<string> items, int selected = 0)
    {
        _items = items;
        Selected = Math.Clamp(selected, 0, Math.Max(0, items.Count - 1));
    }

    public IReadOnlyList<string> Items
    {
        get => _items;
        set
        {
            _items = value;
            Selected = 0;
            _scroll = 0;
            Dialog?.Changed();
        }
    }

    public event Action<int>? SelectionChanged;

    /// <summary>Enter or a double press on an item: open it, where that means something.</summary>
    public event Action<int>? Chosen;

    public override (int, int, int, int) Area => (Column, Row, Width, Height);
    public override (int Column, int Row)? Cursor => (Column, Row + Selected - _scroll);

    public void Select(int index)
    {
        if (_items.Count == 0) return;
        Selected = Math.Clamp(index, 0, _items.Count - 1);
        if (Selected < _scroll) _scroll = Selected;
        if (Selected >= _scroll + Height) _scroll = Selected - Height + 1;
        SelectionChanged?.Invoke(Selected);
        Dialog.Changed();
    }

    public override bool Key(DialogKey key)
    {
        switch (key)
        {
            case DialogKey.Up: Select(Selected - 1); return true;
            case DialogKey.Down: Select(Selected + 1); return true;
            case DialogKey.PageUp: Select(Selected - Height); return true;
            case DialogKey.PageDown: Select(Selected + Height); return true;
            case DialogKey.Home: Select(0); return true;
            case DialogKey.End: Select(_items.Count - 1); return true;
            case DialogKey.Enter when Chosen != null && _items.Count > 0:
                Chosen(Selected);
                return true;
            default: return false;
        }
    }

    public override void Click(int column, int row)
    {
        Dialog.Focus(this);
        var index = _scroll + row;
        if (index == Selected && Chosen != null) Chosen(index);   // a second press opens
        else Select(index);
    }

    public override void Draw(CellBuffer buffer, int left, int top, TextModePalette palette, bool focused)
    {
        for (var r = 0; r < Height; r++)
        {
            var index = _scroll + r;
            var text = index < _items.Count ? " " + _items[index] : "";
            if (text.Length > Width) text = text[..Width];

            var selected = index == Selected && index < _items.Count;
            var (fg, bg) = selected
                ? (focused ? palette.SelectionForeground : palette.DialogBackground,
                   focused ? palette.SelectionBackground : palette.DialogForeground)
                : (palette.DialogBackground, palette.DialogForeground);

            buffer.Fill(left + Column, top + Row + r, Width, 1, ' ', fg, bg);
            buffer.Write(left + Column, top + Row + r, text, fg, bg);
        }

        // Which way the rest of the list lies.
        if (_scroll > 0)
            buffer.Set(left + Column + Width - 1, top + Row, '▲', palette.DialogBackground, palette.DialogForeground);
        if (_scroll + Height < _items.Count)
            buffer.Set(left + Column + Width - 1, top + Row + Height - 1, '▼', palette.DialogBackground, palette.DialogForeground);
    }
}

/// <summary>
/// The sixteen colours as a grid of swatches, eight to a row, each a block of
/// its own colour; the chosen one is bracketed. Arrows move, and the name of
/// the colour shows beneath.
/// </summary>
public sealed class TextSwatches : TextControl
{
    public static readonly IReadOnlyList<string> Names = new[]
    {
        "Black", "Blue", "Green", "Cyan", "Red", "Magenta", "Brown", "Light Grey",
        "Dark Grey", "Light Blue", "Light Green", "Light Cyan", "Light Red", "Light Magenta", "Yellow", "White",
    };

    private const int SwatchWidth = 5;

    public int Selected { get; private set; }

    public TextSwatches(int selected = 7) => Selected = Math.Clamp(selected, 0, 15);

    public event Action<int>? SelectionChanged;

    /// <summary>Enter or a second press on a swatch: take it.</summary>
    public event Action<int>? Chosen;

    public override (int, int, int, int) Area => (Column, Row, 8 * SwatchWidth, 2);
    public override (int Column, int Row)? Cursor => (Column + (Selected % 8) * SwatchWidth, Row + Selected / 8);

    public void Select(int index)
    {
        Selected = (index % 16 + 16) % 16;
        SelectionChanged?.Invoke(Selected);
        Dialog.Changed();
    }

    public override bool Key(DialogKey key)
    {
        switch (key)
        {
            case DialogKey.Left: Select(Selected - 1); return true;
            case DialogKey.Right: Select(Selected + 1); return true;
            case DialogKey.Up or DialogKey.Down: Select(Selected ^ 8); return true;   // the other row
            case DialogKey.Enter when Chosen != null: Chosen(Selected); return true;
            default: return false;
        }
    }

    public override void Click(int column, int row)
    {
        Dialog.Focus(this);
        var index = row * 8 + column / SwatchWidth;
        if (index == Selected && Chosen != null) Chosen(index);
        else Select(index);
    }

    public override void Draw(CellBuffer buffer, int left, int top, TextModePalette palette, bool focused)
    {
        for (var i = 0; i < 16; i++)
        {
            var x = left + Column + (i % 8) * SwatchWidth;
            var y = top + Row + i / 8;
            var colour = TextModePalette.Cga[i];

            buffer.Write(x, y, i == Selected ? "[" : " ", palette.DialogForeground, palette.DialogBackground);
            buffer.Fill(x + 1, y, SwatchWidth - 2, 1, '█', colour, colour);
            buffer.Write(x + SwatchWidth - 1, y, i == Selected ? "]" : " ", palette.DialogForeground, palette.DialogBackground);
        }
    }
}

/// <summary>
/// The 256 characters of code page 437, sixteen to a row, three cells each:
/// the text screen's symbol box. Arrows move (wrapping), Enter or a second
/// press on the selected one chooses it.
/// </summary>
public sealed class TextCharGrid : TextControl
{
    private const int CellWidth = 3;

    public int Selected { get; private set; }

    public TextCharGrid(int selected = 1) => Selected = Math.Clamp(selected, 0, 255);

    public event Action<int>? SelectionChanged;
    public event Action<int>? Chosen;

    public override (int, int, int, int) Area => (Column, Row, 16 * CellWidth, 16);
    public override (int Column, int Row)? Cursor => (Column + Selected % 16 * CellWidth + 1, Row + Selected / 16);

    public void Select(int index)
    {
        Selected = (index % 256 + 256) % 256;
        SelectionChanged?.Invoke(Selected);
        Dialog.Changed();
    }

    public override bool Key(DialogKey key)
    {
        switch (key)
        {
            case DialogKey.Left: Select(Selected - 1); return true;
            case DialogKey.Right: Select(Selected + 1); return true;
            case DialogKey.Up: Select(Selected - 16); return true;
            case DialogKey.Down: Select(Selected + 16); return true;
            case DialogKey.Home: Select(Selected - Selected % 16); return true;
            case DialogKey.End: Select(Selected - Selected % 16 + 15); return true;
            case DialogKey.PageUp: Select(Selected % 16); return true;
            case DialogKey.PageDown: Select(240 + Selected % 16); return true;
            case DialogKey.Enter when Chosen != null: Chosen(Selected); return true;
            default: return false;
        }
    }

    public override void Click(int column, int row)
    {
        Dialog.Focus(this);
        var index = Math.Clamp(row, 0, 15) * 16 + Math.Clamp(column / CellWidth, 0, 15);
        if (index == Selected && Chosen != null) Chosen(index);
        else Select(index);
    }

    public override void Draw(CellBuffer buffer, int left, int top, TextModePalette palette, bool focused)
    {
        for (var i = 0; i < 256; i++)
        {
            var x = left + Column + i % 16 * CellWidth;
            var y = top + Row + i / 16;
            var (fg, bg) = i != Selected ? (palette.DialogForeground, palette.DialogBackground)
                : focused ? (palette.SelectionForeground, palette.SelectionBackground)
                : (palette.DialogBackground, palette.DialogForeground);
            var glyph = Model.Cp437.At(i);
            buffer.Fill(x, y, CellWidth, 1, ' ', fg, bg);
            if (glyph != '\0') buffer.Set(x + 1, y, glyph, fg, bg);
        }
    }
}

/// <summary>
/// Read-only text that scrolls: the keyboard reference. Focusable so the
/// arrow and page keys reach it.
/// </summary>
public sealed class TextPane : TextControl
{
    private IReadOnlyList<string> _lines;
    private int _scroll;

    public int Width { get; init; } = 60;
    public int Height { get; init; } = 15;

    public TextPane(IReadOnlyList<string> lines) => _lines = lines;

    /// <summary>What it shows; set, it shows the new lines from the top.</summary>
    public IReadOnlyList<string> Lines
    {
        get => _lines;
        set
        {
            _lines = value;
            _scroll = 0;
            Dialog?.Changed();
        }
    }

    public int Scroll => _scroll;
    public override (int, int, int, int) Area => (Column, Row, Width, Height);

    public override bool Key(DialogKey key)
    {
        var to = key switch
        {
            DialogKey.Up => _scroll - 1,
            DialogKey.Down => _scroll + 1,
            DialogKey.PageUp => _scroll - Height,
            DialogKey.PageDown => _scroll + Height,
            DialogKey.Home => 0,
            DialogKey.End => int.MaxValue,
            _ => (int?)null,
        };
        if (to is not { } target) return false;

        _scroll = Math.Clamp(target, 0, Math.Max(0, _lines.Count - Height));
        Dialog.Changed();
        return true;
    }

    public override void Draw(CellBuffer buffer, int left, int top, TextModePalette palette, bool focused)
    {
        for (var r = 0; r < Height && _scroll + r < _lines.Count; r++)
        {
            var line = _lines[_scroll + r];
            // A line starting with '#' is a heading.
            var heading = line.StartsWith('#');
            if (heading) line = line[1..];
            if (line.Length > Width) line = line[..Width];
            buffer.Write(left + Column, top + Row + r, line, heading ? palette.Bright : palette.DialogForeground,
                         palette.DialogBackground);
        }

        if (_scroll > 0)
            buffer.Set(left + Column + Width, top + Row, '▲', palette.DialogForeground, palette.DialogBackground);
        if (_scroll + Height < _lines.Count)
            buffer.Set(left + Column + Width, top + Row + Height - 1, '▼', palette.DialogForeground, palette.DialogBackground);
    }
}

/// <summary>&lt; OK &gt; — a button. The default one answers Enter, the cancel one Esc.</summary>
public sealed class TextButton : TextControl
{
    private readonly string _label;
    private readonly int _hotkey;

    public string Id { get; }
    public bool IsDefault { get; init; }
    public bool IsCancel { get; init; }

    private bool _enabled = true;
    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; Dialog?.Changed(); }
    }

    public TextButton(string label, string id)
    {
        (_label, _hotkey) = Mnemonic(label);
        Id = id;
    }

    public int Width => _label.Length + 4;
    public override bool Focusable => _enabled;
    public override char Hotkey => _enabled ? KeyAt(_label, _hotkey) : '\0';
    public override (int, int, int, int) Area => (Column, Row, Width, 1);

    public override void Activate()
    {
        if (!_enabled) return;
        Dialog.Focus(this);
        Dialog.Press(this);
    }

    public override bool Key(DialogKey key)
    {
        if (key is not (DialogKey.Space or DialogKey.Enter) || !_enabled) return false;
        Dialog.Press(this);
        return true;
    }

    public override void Draw(CellBuffer buffer, int left, int top, TextModePalette palette, bool focused)
    {
        // The focused button in reverse video; the default one marked ► ◄
        // when nothing else has taken that role.
        var marked = focused || (IsDefault && Dialog.Focused is not TextButton);
        var (fg, bg) = focused
            ? (palette.SelectionForeground, palette.SelectionBackground)
            : (_enabled ? palette.DialogForeground : palette.Shadow, palette.DialogBackground);

        var text = marked ? $"► {_label} ◄" : $"< {_label} >";
        buffer.Write(left + Column, top + Row, text, fg, bg);

        if (_hotkey >= 0 && _enabled && !focused)
            buffer.Set(left + Column + 2 + _hotkey, top + Row, _label[_hotkey], palette.DialogHotkey, bg);
    }
}

/// <summary>
/// A dialog box on a text screen: a double-ruled frame with its title in the
/// top edge, a shadow, and controls on the grid inside. Tab moves between
/// controls, the underlined letters jump to them, Enter presses the default
/// button and Esc the cancel one.
///
/// UI-free — the window feeds it keys and characters and paints its cells — so
/// a dialog's behaviour can be tested without a window.
/// </summary>
public sealed class TextDialog
{
    private readonly List<TextControl> _controls = new();

    public string Title { get; }
    public int Width { get; }
    public int Height { get; }

    public TextDialog(string title, int width, int height)
    {
        Title = title;
        Width = width;
        Height = height;
    }

    public IReadOnlyList<TextControl> Controls => _controls;

    public TextControl? Focused { get; private set; }

    /// <summary>The button pressed to close it, once it is closed.</summary>
    public string? Result { get; private set; }

    public bool IsOpen { get; private set; } = true;

    /// <summary>
    /// Called when a button is pressed; return false to keep the dialog open —
    /// Find Next finds and stays, a refused split explains and stays.
    /// </summary>
    public Func<string, bool>? OnButton { get; set; }

    /// <summary>Raised when anything visible changes.</summary>
    public event Action? Redraw;

    /// <summary>Raised once, when it closes.</summary>
    public event Action<string?>? Closed;

    public T Add<T>(T control) where T : TextControl
    {
        control.Dialog = this;
        _controls.Add(control);
        Focused ??= control.Focusable ? control : null;
        return control;
    }

    /// <summary>
    /// A row of buttons, centred along the bottom inside the frame. Each is a
    /// label (with "_" before its access key), the id it closes with, and
    /// whether it is the default (Enter) or the cancel (Esc) button.
    /// </summary>
    public IReadOnlyList<TextButton> Buttons(params (string Label, string Id, bool IsDefault, bool IsCancel)[] specs)
    {
        var widths = specs.Select(s => s.Label.Replace("_", "").Length + 4).ToList();
        var total = widths.Sum() + 2 * (specs.Length - 1);
        var column = Math.Max(1, (Width - 2 - total) / 2);
        var placed = new List<TextButton>();

        for (var i = 0; i < specs.Length; i++)
        {
            var (label, id, isDefault, isCancel) = specs[i];
            placed.Add(Add(new TextButton(label, id)
            {
                Column = column, Row = Height - 3, IsDefault = isDefault, IsCancel = isCancel,
            }));
            column += widths[i] + 2;
        }
        return placed;
    }

    internal void Changed() => Redraw?.Invoke();

    public void Focus(TextControl control)
    {
        if (!control.Focusable) return;
        Focused = control;
        if (control is TextField field) field.SelectAll();
        Changed();
    }

    /// <summary>A label's access key lands on the control after it.</summary>
    internal void FocusAfter(TextControl label)
    {
        var index = _controls.IndexOf(label);
        var next = _controls.Skip(index + 1).FirstOrDefault(c => c.Focusable);
        if (next != null) Focus(next);
    }

    private void Move(int direction)
    {
        var focusable = _controls.Where(c => c.Focusable).ToList();
        if (focusable.Count == 0) return;
        var index = Focused == null ? -1 : focusable.IndexOf(Focused);
        Focus(focusable[((index + direction) % focusable.Count + focusable.Count) % focusable.Count]);
    }

    public void Press(TextButton button)
    {
        if (!button.Enabled || !IsOpen) return;
        if (OnButton != null && !OnButton(button.Id)) { Changed(); return; }
        Close(button.Id);
    }

    public void Close(string? result)
    {
        if (!IsOpen) return;
        IsOpen = false;
        Result = result;
        Closed?.Invoke(result);
    }

    // ========================================
    // INPUT
    // ========================================

    public void Key(DialogKey key)
    {
        if (!IsOpen) return;

        // The focused control first: a field wants Left and Home, a list wants Enter.
        if (Focused != null && Focused.Key(key)) return;

        switch (key)
        {
            case DialogKey.Tab: Move(1); break;
            case DialogKey.BackTab: Move(-1); break;
            case DialogKey.Down or DialogKey.Right when Focused is not TextField: Move(1); break;
            case DialogKey.Up or DialogKey.Left when Focused is not TextField: Move(-1); break;

            case DialogKey.Enter:
                if (_controls.OfType<TextButton>().FirstOrDefault(b => b.IsDefault && b.Enabled) is { } ok) Press(ok);
                break;

            case DialogKey.Escape:
                if (_controls.OfType<TextButton>().FirstOrDefault(b => b.IsCancel) is { } cancel) Press(cancel);
                else Close(null);
                break;
        }
    }

    /// <summary>
    /// Typed characters. A field that has the focus takes them; anywhere else a
    /// letter is an access key, as it is with Alt held.
    /// </summary>
    public void Type(string text)
    {
        if (!IsOpen || string.IsNullOrEmpty(text)) return;

        if (Focused is { TakesText: true } field)
        {
            field.Type(text);
            return;
        }

        if (text == " ") { Key(DialogKey.Space); return; }
        Hotkey(text[0]);
    }

    /// <summary>An access key: Alt+letter from anywhere, or the letter alone outside a field.</summary>
    public bool Hotkey(char key)
    {
        key = char.ToUpperInvariant(key);

        foreach (var control in _controls)
        {
            if (control is TextRadioGroup group && group.SelectByKey(key)) return true;
            if (control.Hotkey == key) { control.Activate(); return true; }
        }
        return false;
    }

    /// <summary>A click at a cell inside the frame.</summary>
    public void Click(int column, int row)
    {
        foreach (var control in _controls)
        {
            var (c, r, w, h) = control.Area;
            if (column >= c && column < c + w && row >= r && row < r + h)
            {
                control.Click(column - c, row - r);
                return;
            }
        }
    }

    // ========================================
    // DRAWING
    // ========================================

    /// <summary>Words wrapped to a width, for a message in a dialog.</summary>
    public static IReadOnlyList<string> Wrap(string text, int width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r", "").Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    lines.Add(line);
                    line = "";
                }
                // A word longer than the width is broken where it must be.
                var w = word;
                while (w.Length > width) { lines.Add(w[..width]); w = w[width..]; }
                line = line.Length == 0 ? w : line + " " + w;
            }
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>
    /// A fixed top row, for a dialog that must not sit over the middle of the
    /// screen — Find puts itself at the bottom so the match it selects stays
    /// in view. Null centres it.
    /// </summary>
    public int? Top { get; init; }

    /// <summary>Where the frame sits on a screen: centred, unless <see cref="Top"/> says otherwise.</summary>
    public (int Column, int Row) Origin(int columns, int rows) =>
        (Math.Max(0, (columns - Width) / 2),
         Top is { } top ? Math.Clamp(top, 0, Math.Max(0, rows - Height)) : Math.Max(0, (rows - Height) / 2));

    public void Draw(CellBuffer buffer, TextModePalette palette)
    {
        var (left, top) = Origin(buffer.Columns, buffer.Rows);

        using (buffer.Batch())
        {
            buffer.Box(left, top, Width, Height, palette.DialogForeground, palette.DialogBackground, doubleRule: true);
            buffer.Shadow(left, top, Width, Height, palette.Shadow);

            var title = $" {Title} ";
            buffer.Write(left + Math.Max(1, (Width - title.Length) / 2), top, title, palette.DialogForeground, palette.DialogBackground);

            // Controls sit inside the frame: one cell in, one row down.
            foreach (var control in _controls)
                control.Draw(buffer, left + 1, top + 1, palette, control == Focused);
        }
    }

    /// <summary>The screen cell the cursor should blink in, or null.</summary>
    public (int Column, int Row)? CursorOn(int columns, int rows)
    {
        if (Focused?.Cursor is not { } at) return null;
        var (left, top) = Origin(columns, rows);
        return (left + 1 + at.Column, top + 1 + at.Row);
    }
}

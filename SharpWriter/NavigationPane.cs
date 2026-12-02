using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>
/// The navigation pane: the document's headings as an outline down the left
/// of the window. Click a heading to go to it; the heading the caret is under
/// is highlighted as it moves. A heading with headings under it folds with its
/// arrow. Drag a heading to move its whole section; right-click to promote,
/// demote or step it up and down. With the pane focused, the arrow keys move
/// through it, Enter goes, and Alt+Shift with an arrow moves or re-levels the
/// heading, as in Word.
///
/// The pane only says what was asked for; the window does the editing, so it
/// lands on the undo stack like any other edit.
/// </summary>
public sealed class NavigationPane : Border
{
    public event Action<OutlineEntry>? HeadingChosen;
    /// <summary>A section dragged to stand before a paragraph (a heading's, or the document's length for the end).</summary>
    public event Action<OutlineEntry, int>? SectionMoveRequested;
    /// <summary>A section stepped up (-1) or down (+1) past its neighbour.</summary>
    public event Action<OutlineEntry, int>? SectionStepRequested;
    /// <summary>A heading promoted (-1) or demoted (+1), with the headings under it.</summary>
    public event Action<OutlineEntry, int>? LevelChangeRequested;
    public event Action? CloseRequested;

    readonly StackPanel _rows = new();
    readonly Border _dropLine = new() { Height = 2, IsVisible = false, IsHitTestVisible = false };
    readonly Canvas _overlay = new() { IsHitTestVisible = false };
    readonly ScrollViewer _scroller;
    readonly TextBlock _empty;

    IReadOnlyList<OutlineEntry> _outline = Array.Empty<OutlineEntry>();
    readonly List<(OutlineEntry Entry, Border Row)> _shown = new();
    readonly HashSet<string> _folded = new();
    int _paragraphCount;
    OutlineEntry? _current;
    OutlineEntry? _selected;

    // Dragging.
    OutlineEntry? _pressed;
    Point _pressedAt;
    bool _dragging;
    int? _dropBefore;

    public NavigationPane()
    {
        Focusable = true;
        this[!BackgroundProperty] = this.GetResourceObservable("SwChromeBackground").ToBinding();
        this[!BorderBrushProperty] = this.GetResourceObservable("SwChromeBorder").ToBinding();
        BorderThickness = new Thickness(0, 0, 1, 0);

        var title = new TextBlock { Text = "Navigation", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        title[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();
        var close = new Button
        {
            Content = "✕", FontSize = 10, Padding = new Thickness(5, 1), MinWidth = 0, MinHeight = 0,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
        };
        close[!TemplatedControl.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();
        ToolTip.SetTip(close, "Close the navigation pane");
        close.Click += (_, _) => CloseRequested?.Invoke();
        var header = new DockPanel { Margin = new Thickness(10, 6, 4, 6) };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(title);
        DockPanel.SetDock(header, Dock.Top);

        _empty = new TextBlock
        {
            Text = "Headings appear here. Give a paragraph a Heading style (Ctrl+Alt+1, 2 or 3) to see it.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 6), FontSize = 11.5, Opacity = 0.75,
        };
        _empty[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();

        _dropLine[!Border.BackgroundProperty] = this.GetResourceObservable("SwAccent").ToBinding();
        _overlay.Children.Add(_dropLine);
        var content = new Panel { Children = { new StackPanel { Children = { _empty, _rows } }, _overlay } };
        _scroller = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        var dock = new DockPanel();
        dock.Children.Add(header);
        dock.Children.Add(_scroller);
        Child = dock;

        AddHandler(PointerMovedEvent, OnPointerMoved, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnPointerReleased, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag());
    }

    /// <summary>The headings shown now, top to bottom, folded ones left out.</summary>
    public IReadOnlyList<OutlineEntry> ShownEntries => _shown.Select(s => s.Entry).ToList();

    /// <summary>The heading highlighted as the caret's.</summary>
    public OutlineEntry? Current => _current;

    /// <summary>Shows a document's outline, and the heading the caret is under.</summary>
    public void Show(IReadOnlyList<OutlineEntry> outline, int caretParagraph, int paragraphCount)
    {
        _outline = outline;
        _paragraphCount = paragraphCount;
        _current = DocumentOutline.Containing(outline, caretParagraph);
        if (_selected != null) _selected = outline.FirstOrDefault(e => e.Paragraph == _selected.Paragraph);
        Rebuild();
    }

    /// <summary>Only the caret moved: the highlight follows it.</summary>
    public void Follow(int caretParagraph)
    {
        var current = DocumentOutline.Containing(_outline, caretParagraph);
        if (current?.Paragraph == _current?.Paragraph) return;
        _current = current;
        Restyle();
    }

    static string FoldKey(IReadOnlyList<OutlineEntry> outline, OutlineEntry entry)
    {
        // Folds are remembered by heading text and which occurrence it is, so they survive edits elsewhere.
        var occurrence = outline.TakeWhile(e => e != entry).Count(e => e.Text == entry.Text && e.Level == entry.Level);
        return $"{entry.Level}|{entry.Text}|{occurrence}";
    }

    bool HasChildren(int i) => i + 1 < _outline.Count && _outline[i + 1].Level > _outline[i].Level && _outline[i + 1].Paragraph < _outline[i].SectionEnd;

    void Rebuild()
    {
        _rows.Children.Clear();
        _shown.Clear();
        _empty.IsVisible = _outline.Count == 0;

        var hiddenUnder = int.MaxValue;    // paragraphs below this are inside a folded section
        for (var i = 0; i < _outline.Count; i++)
        {
            var entry = _outline[i];
            if (entry.Paragraph >= hiddenUnder) hiddenUnder = int.MaxValue;   // past the folded section
            if (hiddenUnder != int.MaxValue) continue;

            var folded = _folded.Contains(FoldKey(_outline, entry));
            var row = MakeRow(entry, HasChildren(i), folded);
            _rows.Children.Add(row);
            _shown.Add((entry, row));
            if (folded && HasChildren(i)) hiddenUnder = entry.SectionEnd;
        }
        Restyle();
    }

    Border MakeRow(OutlineEntry entry, bool children, bool folded)
    {
        var arrow = new TextBlock
        {
            Text = children ? (folded ? "▸" : "▾") : "",
            Width = 14, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand),
            Background = Brushes.Transparent,   // so the whole arrow takes the click, not only its ink
        };
        arrow[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();
        if (children)
        {
            ToolTip.SetTip(arrow, folded ? "Show the headings under it" : "Hide the headings under it");
            arrow.PointerPressed += (_, e) =>
            {
                var key = FoldKey(_outline, entry);
                if (!_folded.Remove(key)) _folded.Add(key);
                Rebuild();
                e.Handled = true;
            };
        }

        var text = new TextBlock
        {
            Text = entry.Shown, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            FontSize = entry.Level == 1 ? 12.5 : 12,
        };
        text[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();

        var line = new DockPanel { Children = { arrow, text } };
        DockPanel.SetDock(arrow, Dock.Left);
        var row = new Border
        {
            Child = line,
            Padding = new Thickness(6 + (entry.Level - 1) * 14, 3, 6, 3),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Tag = entry,
        };
        ToolTip.SetTip(row, entry.Shown);

        row.PointerPressed += (_, e) =>
        {
            var point = e.GetCurrentPoint(row);
            if (!point.Properties.IsLeftButtonPressed) return;
            _pressed = entry;
            _pressedAt = e.GetPosition(this);
            _selected = entry;
            e.Pointer.Capture(this);
            Focus();
            e.Handled = true;
        };

        row.ContextMenu = new ContextMenu { ItemsSource = MenuFor(entry) };
        return row;
    }

    List<MenuItem> MenuFor(OutlineEntry entry)
    {
        MenuItem Item(string header, string gesture, Action act)
        {
            var item = new MenuItem { Header = header, InputGesture = KeyGesture.Parse(gesture) };
            item.Click += (_, _) => act();
            return item;
        }
        return new()
        {
            Item("_Promote", "Alt+Shift+Left", () => LevelChangeRequested?.Invoke(entry, -1)),
            Item("_Demote", "Alt+Shift+Right", () => LevelChangeRequested?.Invoke(entry, +1)),
            Item("Move _Up", "Alt+Shift+Up", () => SectionStepRequested?.Invoke(entry, -1)),
            Item("Move D_own", "Alt+Shift+Down", () => SectionStepRequested?.Invoke(entry, +1)),
        };
    }

    void Restyle()
    {
        foreach (var (entry, row) in _shown)
        {
            var isCurrent = _current != null && entry.Paragraph == _current.Paragraph;
            var isSelected = _selected != null && entry.Paragraph == _selected.Paragraph && IsFocused;
            if (isCurrent)
            {
                row[!Border.BackgroundProperty] = this.GetResourceObservable("SwChromeHover").ToBinding();
                row[!Border.BorderBrushProperty] = this.GetResourceObservable("SwAccent").ToBinding();
            }
            else
            {
                row.Background = isSelected ? new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)) : Brushes.Transparent;
                row.BorderBrush = Brushes.Transparent;
            }
            if (row.Child is DockPanel { Children: [_, TextBlock text] })
                text.FontWeight = isCurrent ? FontWeight.SemiBold : (entry.Level == 1 ? FontWeight.Medium : FontWeight.Normal);
        }
    }

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        _selected ??= _current ?? _shown.FirstOrDefault().Entry;
        Restyle();
    }

    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        Restyle();
    }

    // ========================================
    // DRAGGING A SECTION
    // ========================================

    void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed == null) return;
        var at = e.GetPosition(this);
        if (!_dragging && Math.Abs(at.Y - _pressedAt.Y) + Math.Abs(at.X - _pressedAt.X) < 5) return;
        _dragging = true;

        // Between which rows the pointer is: before the row whose middle is below it.
        var inRows = e.GetPosition(_rows);
        var index = _shown.Count;
        for (var i = 0; i < _shown.Count; i++)
        {
            var bounds = _shown[i].Row.Bounds;
            if (inRows.Y < bounds.Y + bounds.Height / 2) { index = i; break; }
        }
        var before = index < _shown.Count ? _shown[index].Entry.Paragraph : _paragraphCount;
        var valid = !(before >= _pressed.Paragraph && before <= _pressed.SectionEnd);
        _dropBefore = valid ? before : null;

        _dropLine.IsVisible = valid;
        if (valid)
        {
            var y = index < _shown.Count ? _shown[index].Row.Bounds.Y : (_shown.Count > 0 ? _shown[^1].Row.Bounds.Bottom : 0);
            Canvas.SetTop(_dropLine, y - 1);
            Canvas.SetLeft(_dropLine, 4);
            _dropLine.Width = Math.Max(0, _rows.Bounds.Width - 8);
        }
        Cursor = new Cursor(valid ? StandardCursorType.DragMove : StandardCursorType.No);
    }

    void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var pressed = _pressed;
        var dragging = _dragging;
        var drop = _dropBefore;
        EndDrag();
        if (pressed == null) return;

        if (!dragging) HeadingChosen?.Invoke(pressed);
        else if (drop is { } before) SectionMoveRequested?.Invoke(pressed, before);
    }

    void EndDrag()
    {
        _pressed = null;
        _dragging = false;
        _dropBefore = null;
        _dropLine.IsVisible = false;
        Cursor = Cursor.Default;
    }

    /// <summary>Where a drop before a paragraph would be accepted, for the harness: as a drag would decide.</summary>
    public static bool CanDrop(OutlineEntry section, int before) => !(before >= section.Paragraph && before <= section.SectionEnd);

    // ========================================
    // KEYS
    // ========================================

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _shown.Count == 0) return;
        var selected = _selected ?? _current ?? _shown[0].Entry;
        var index = Math.Max(0, _shown.FindIndex(s => s.Entry.Paragraph == selected.Paragraph));
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (alt && shift)
        {
            switch (e.Key)
            {
                case Key.Left: LevelChangeRequested?.Invoke(selected, -1); break;
                case Key.Right: LevelChangeRequested?.Invoke(selected, +1); break;
                case Key.Up: SectionStepRequested?.Invoke(selected, -1); break;
                case Key.Down: SectionStepRequested?.Invoke(selected, +1); break;
                default: return;
            }
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Up: _selected = _shown[Math.Max(0, index - 1)].Entry; break;
            case Key.Down: _selected = _shown[Math.Min(_shown.Count - 1, index + 1)].Entry; break;
            case Key.Home: _selected = _shown[0].Entry; break;
            case Key.End: _selected = _shown[^1].Entry; break;
            case Key.Enter: HeadingChosen?.Invoke(selected); break;
            case Key.Escape: CloseRequested?.Invoke(); break;
            default: return;
        }
        Restyle();
        if (_shown.FirstOrDefault(s => s.Entry.Paragraph == _selected?.Paragraph).Row is { } row) row.BringIntoView();
        e.Handled = true;
    }

    /// <summary>Keeps the keyboard selection on a heading after the outline is rebuilt.</summary>
    public void Select(int paragraph)
    {
        _selected = _outline.FirstOrDefault(e => e.Paragraph == paragraph);
        Restyle();
    }
}

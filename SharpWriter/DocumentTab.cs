using System.Collections.Generic;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace SharpWriter;

/// <summary>
/// One open document in a window: its editor and the scroller around it, the
/// file it came from, whether it has unsaved changes, and its own crash
/// snapshot and keymaps. A window holds several and shows one; a tab can be
/// carried to another window whole, editor and undo history included.
///
/// Split (Phase 51), it has two panes on the document, one above the other
/// with a bar between to drag; <see cref="Editor"/> and <see cref="Scroller"/>
/// are then the pane being worked in.
/// </summary>
public sealed class DocumentTab
{
    private static int _untitledCount;

    private readonly DocumentEditor _first;
    private readonly ScrollViewer _firstScroller;
    private Pane? _second;
    private bool _secondActive;

    /// <summary>The second pane: its editor, scroller and keymaps.</summary>
    private sealed record Pane(DocumentEditor Editor, ScrollViewer Scroller, GridSplitter Bar, EmacsKeyHandler Emacs, Keyboard.WordStarKeyHandler WordStar);

    public DocumentTab()
    {
        _first = new DocumentEditor();
        _firstScroller = NewScroller(_first);
        Frame = new Grid { RowDefinitions = new RowDefinitions("*") };
        Frame.Children.Add(_firstScroller);
        UntitledName = $"Document{Interlocked.Increment(ref _untitledCount)}";
        Autosave = new AutosaveStore();

        // The keymaps belong to the editor, so they travel with it; only one is
        // ever on. Emacs tunnels in ahead of the editor's own keys, and WordStar
        // attaches itself the same way.
        Emacs = new EmacsKeyHandler(_first);
        _first.AddHandler(InputElement.KeyDownEvent, Emacs.HandleKeyDown, RoutingStrategies.Tunnel);
        WordStar = new Keyboard.WordStarKeyHandler(_first);
        _first.GotFocus += (_, _) => Activate(second: false);
    }

    private static ScrollViewer NewScroller(DocumentEditor editor) => new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Content = editor,
    };

    /// <summary>What the window shows for this document: one pane, or two and the bar between.</summary>
    public Grid Frame { get; }

    /// <summary>The editor being worked in: the only one, or the split window's active pane.</summary>
    public DocumentEditor Editor => _second != null && _secondActive ? _second.Editor : _first;

    /// <summary>The scroller around <see cref="Editor"/>.</summary>
    public ScrollViewer Scroller => _second != null && _secondActive ? _second.Scroller : _firstScroller;

    /// <summary>The first pane's editor: the document's own, there whether split or not.</summary>
    public DocumentEditor FirstEditor => _first;

    /// <summary>The second pane's editor, when split.</summary>
    public DocumentEditor? SecondEditor => _second?.Editor;

    /// <summary>The second pane's scroller, when split.</summary>
    public ScrollViewer? SecondScroller => _second?.Scroller;

    /// <summary>Every pane's editor: what a setting for the whole document goes to.</summary>
    public IEnumerable<DocumentEditor> Editors
    {
        get
        {
            yield return _first;
            if (_second != null) yield return _second.Editor;
        }
    }

    /// <summary>Two panes.</summary>
    public bool IsSplit => _second != null;

    /// <summary>The upper pane's share of the height, 0 to 1, when split.</summary>
    public double SplitAt =>
        _second == null ? 1 : Frame.RowDefinitions[0].Height.Value / (Frame.RowDefinitions[0].Height.Value + Frame.RowDefinitions[2].Height.Value);

    /// <summary>The pane worked in changed: the window's menus, ruler and status follow it.</summary>
    public event System.Action? ActivePaneChanged;

    /// <summary>Unhooks the second pane from the window. Set by that window when it splits.</summary>
    public System.Action? UnwireSecond { get; set; }

    /// <summary>
    /// Splits the document into two panes, the upper taking <paramref name="at"/>
    /// of the height (Word starts at half). The lower pane begins as the upper
    /// is: the same place, caret, view and zoom. The upper stays active.
    /// </summary>
    public DocumentEditor Split(double at = 0.5)
    {
        if (_second != null) return _second.Editor;
        at = System.Math.Clamp(at, 0.1, 0.9);
        var editor = new DocumentEditor();
        editor.ViewSameDocumentAs(_first);
        var scroller = NewScroller(editor);
        scroller.Background = _firstScroller.Background;
        scroller.VerticalScrollBarVisibility = _firstScroller.VerticalScrollBarVisibility;
        var bar = new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Rows,
            Height = 6,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
        };
        bar[!GridSplitter.BackgroundProperty] = _firstScroller.GetResourceObservable("SwChromeBorder").ToBinding();
        var emacs = new EmacsKeyHandler(editor) { Enabled = Emacs.Enabled };
        editor.AddHandler(InputElement.KeyDownEvent, emacs.HandleKeyDown, RoutingStrategies.Tunnel);
        var wordStar = new Keyboard.WordStarKeyHandler(editor) { Enabled = WordStar.Enabled };
        editor.GotFocus += (_, _) => Activate(second: true);
        _second = new Pane(editor, scroller, bar, emacs, wordStar);

        Frame.RowDefinitions = new RowDefinitions($"{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}*,Auto,{(1 - at).ToString(System.Globalization.CultureInfo.InvariantCulture)}*");
        Grid.SetRow(bar, 1);
        Grid.SetRow(scroller, 2);
        Frame.Children.Add(bar);
        Frame.Children.Add(scroller);

        // The lower pane opens where the upper one is.
        var offset = _firstScroller.Offset;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => scroller.Offset = offset, Avalonia.Threading.DispatcherPriority.Background);
        return editor;
    }

    /// <summary>
    /// Back to one pane. The pane being worked in is the one kept, as Word
    /// keeps the pane the caret is in: its caret and place go to the first.
    /// </summary>
    public void RemoveSplit()
    {
        if (_second is not { } second) return;
        UnwireSecond?.Invoke();
        UnwireSecond = null;
        var keepSecond = _secondActive;
        var offset = second.Scroller.Offset;
        if (keepSecond)
        {
            _first.ViewMode = second.Editor.ViewMode;
            _first.Zoom = second.Editor.Zoom;
            _first.TakeSelectionFrom(second.Editor);
        }
        _first.StopViewingTwin();
        second.Emacs.Enabled = false;
        second.WordStar.Enabled = false;
        Frame.Children.Remove(second.Bar);
        Frame.Children.Remove(second.Scroller);
        second.Scroller.Content = null;
        Frame.RowDefinitions = new RowDefinitions("*");
        _second = null;
        _secondActive = false;
        if (keepSecond) Avalonia.Threading.Dispatcher.UIThread.Post(() => _firstScroller.Offset = offset, Avalonia.Threading.DispatcherPriority.Background);
        ActivePaneChanged?.Invoke();
    }

    /// <summary>The pane given the keyboard becomes the one worked in.</summary>
    private void Activate(bool second)
    {
        if (_second == null || second == _secondActive) return;
        _secondActive = second;
        _first.IsActivePane = !second;
        _second.Editor.IsActivePane = second;
        ActivePaneChanged?.Invoke();
    }

    /// <summary>Makes a pane the one worked in and gives it the keyboard: 0 the upper, 1 the lower.</summary>
    public void FocusPane(int pane)
    {
        if (pane == 1 && _second != null)
        {
            Activate(second: true);
            _second.Editor.Focus();
        }
        else
        {
            Activate(second: false);
            _first.Focus();
        }
    }

    /// <summary>The file the document was opened from or last saved to; null until it has one.</summary>
    public string? FilePath { get; set; }

    /// <summary>Changed since it was opened or last saved.</summary>
    public bool Modified { get; set; }

    /// <summary>Saving in a lossy format has been agreed to, for this document.</summary>
    public bool FormatConfirmed { get; set; }

    /// <summary>A document is being put in: its TextChanged is not an edit.</summary>
    public bool Loading { get; set; }

    /// <summary>This document's crash snapshot.</summary>
    public AutosaveStore Autosave { get; }

    /// <summary>What it is called before it has a file: Document1, Document2, and so on.</summary>
    public string UntitledName { get; }

    /// <summary>What a tab with no file is called instead: a saved version's, "Notes.swdoc (version 3)".</summary>
    public string? DisplayName { get; set; }

    /// <summary>The file's name, or the untitled one.</summary>
    public string Name => FilePath != null ? Path.GetFileName(FilePath) : DisplayName ?? UntitledName;

    public EmacsKeyHandler Emacs { get; }
    public Keyboard.WordStarKeyHandler WordStar { get; }

    /// <summary>The second pane's keymaps, when split: on and off with the first's.</summary>
    public EmacsKeyHandler? SecondEmacs => _second?.Emacs;
    public Keyboard.WordStarKeyHandler? SecondWordStar => _second?.WordStar;

    /// <summary>Unhooks the window that holds it, so another can take it. Set by that window.</summary>
    public System.Action? Unwire { get; set; }

    /// <summary>
    /// Nothing in it yet and never saved: what Open may put a file in, rather
    /// than opening another tab beside an empty one.
    /// </summary>
    public bool IsPristine => FilePath == null && !Modified && _first.Document.Length == 0;
}

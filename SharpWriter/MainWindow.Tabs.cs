using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace SharpWriter;

// Several documents in one window, each in a tab (12.2). The window shows one
// document at a time; "the editor" everywhere else in the window means the
// front tab's, so menus, toolbar, dialogs and keys act on whichever is in front.
public partial class MainWindow
{
    private readonly List<DocumentTab> _tabs = new();
    private DocumentTab _tab;

    /// <summary>This window began with a document carried in from another window.</summary>
    private readonly bool _carriedIn;

    /// <summary>The front document's editor.</summary>
    private DocumentEditor Editor => _tab.Editor;

    /// <summary>The front document's scroller.</summary>
    private ScrollViewer EditorScroller => _tab.Scroller;

    // The front document's state, under the names the window has always used.
    private string? _currentFilePath { get => _tab.FilePath; set => _tab.FilePath = value; }
    private bool _modified { get => _tab.Modified; set => _tab.Modified = value; }
    private bool _formatConfirmed { get => _tab.FormatConfirmed; set => _tab.FormatConfirmed = value; }

    /// <summary>The window's documents, in tab order.</summary>
    public IReadOnlyList<DocumentTab> Tabs => _tabs;

    /// <summary>The document in front.</summary>
    public DocumentTab CurrentTab => _tab;

    /// <summary>The front document's editor, for the harnesses.</summary>
    public DocumentEditor CurrentEditor => Editor;

    // ========================================
    // WINDOWS (12.3)
    // ========================================

    private static readonly List<MainWindow> _windows = new();

    /// <summary>Every #Writer window open, in the order they opened.</summary>
    public static IReadOnlyList<MainWindow> OpenWindows => _windows;

    private static void Register(MainWindow window)
    {
        if (!_windows.Contains(window)) _windows.Add(window);
        RefreshWindowMenus();
    }

    private static void Unregister(MainWindow window)
    {
        _windows.Remove(window);
        RefreshWindowMenus();
    }

    /// <summary>Each window's Window menu lists the others' documents too, so all are rebuilt together.</summary>
    private static void RefreshWindowMenus()
    {
        foreach (var window in _windows) window.RebuildWindowMenu();
    }

    /// <summary>
    /// Takes a document out of this window into a new one of its own, whole:
    /// its editor, undo history, unsaved changes and crash snapshot go with
    /// it. The new window starts with this one's settings, a little below and
    /// to the right of it. Not for the only document: that would leave this
    /// window empty.
    /// </summary>
    public MainWindow? MoveTabToNewWindow(DocumentTab tab)
    {
        if (_tabs.Count < 2 || !_tabs.Contains(tab)) return null;

        if (tab == _tab)
        {
            var index = _tabs.IndexOf(tab);
            SwitchTo(_tabs[index == _tabs.Count - 1 ? index - 1 : index + 1]);
        }
        RemoveTab(tab);
        UpdateTabStrip();

        // The new window reads its settings as they are now.
        SavePreferences();

        var window = new MainWindow(tab)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = Position + new PixelPoint(32, 32),
        };
        if (WindowState == WindowState.Normal)
        {
            window.Width = Bounds.Width;
            window.Height = Bounds.Height;
        }
        window.Show();
        window.Activate();
        SetStatus($"Moved {tab.Name} to a new window");
        return window;
    }

    /// <summary>Brings a window forward, with one of its documents in front.</summary>
    private void ShowDocument(DocumentTab tab)
    {
        SwitchTo(tab);
        Activate();
    }

    /// <summary>
    /// Takes a document into the window, behind the one in front: its scroller
    /// goes in the editor host, hidden, and the window listens to it.
    /// </summary>
    private void AddTab(DocumentTab tab, DocumentTab? copyViewFrom, int? at = null)
    {
        if (copyViewFrom != null) CopyView(copyViewFrom, tab);
        else
        {
            // A document's first window, or a window it was moved into: this
            // window's theme and screen will be put on it, not the last one's.
            tab.Scroller[!BackgroundProperty] = this.GetResourceObservable("SwEditorBackground").ToBinding();
            tab.Scroller.Height = double.NaN;
            tab.Scroller.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        }

        tab.Frame.IsVisible = false;
        EditorHost.Children.Add(tab.Frame);
        _tabs.Insert(Math.Clamp(at ?? _tabs.Count, 0, _tabs.Count), tab);
        Wire(tab);
        UpdateTabStrip();
    }

    /// <summary>Lets a document go from the window, unhooked, so another window can take it.</summary>
    private void RemoveTab(DocumentTab tab)
    {
        tab.Unwire?.Invoke();
        tab.Unwire = null;
        tab.RemoveSplit();
        EditorHost.Children.Remove(tab.Frame);
        _tabs.Remove(tab);
    }

    /// <summary>
    /// Hears a document's edits, selection, keys and requests — but acts on
    /// them only while it is in front, except to mark it changed.
    /// </summary>
    private void Wire(DocumentTab tab)
    {
        var unwireEditor = WireEditor(tab, tab.FirstEditor);
        void Status(string message) => SetStatus(message);
        void Command(Keyboard.AppCommand command) => Execute(command);
        void Pane() { if (tab == _tab) PaneChanged(); }

        tab.Emacs.Status += Status;
        tab.WordStar.Status += Status;
        tab.WordStar.AppCommandRequested += Command;
        tab.ActivePaneChanged += Pane;
        ApplyKeyboardMode(tab);

        tab.Unwire = () =>
        {
            unwireEditor();
            tab.Emacs.Status -= Status;
            tab.WordStar.Status -= Status;
            tab.WordStar.AppCommandRequested -= Command;
            tab.ActivePaneChanged -= Pane;
        };
    }

    /// <summary>Hears one pane's editor (the first, or a split window's second); what it returns unhooks it.</summary>
    private Action WireEditor(DocumentTab tab, DocumentEditor editor)
    {
        void TextChanged(object? s, EventArgs e)
        {
            if (!tab.Loading && !tab.Modified)
            {
                tab.Modified = true;
                if (tab == _tab) UpdateTitle();
                else UpdateTabStrip();
            }
            if (tab != _tab) return;

            UpdateCaretStatus();
            _countDebounce.Stop();
            _countDebounce.Start();
        }

        void SelectionChanged(object? s, EventArgs e)
        {
            if (tab != _tab || editor != tab.Editor) return;
            UpdateCaretStatus();
            UpdatePageStatus();
            SyncToolbarToCaret();
            FollowInNavigation();
            FollowInComments();
        }

        void Overtype(object? s, EventArgs e) { if (tab == _tab) UpdateOvertypeStatus(); }
        void Equation() => OnEditEquation(this, new RoutedEventArgs());
        void Note() => OnEditNote(this, new RoutedEventArgs());
        void StatBlock() => OnEditStatBlock(this, new RoutedEventArgs());
        void Spelling(object? s, EventArgs e) { if (tab == _tab) RefreshSpelling(); }
        void ImageSize(object? s, EventArgs e) => OnImageSize(this, new RoutedEventArgs());
        void ThesaurusOpen(object? s, EventArgs e) => OnThesaurus(this, new RoutedEventArgs());
        void Status(string message) => SetStatus(message);
        void Link(string address) => _ = FollowLinkAsync(address);
        void LinkHover(string? address) { if (tab == _tab) ShowLinkHover(address); }
        void LinkEdit() => _ = EditHyperlinkAsync();
        void DiceRoll(string expression) => RollFromText(expression);
        void Laid(object? s, EventArgs e) { if (tab == _tab && editor == tab.Editor) RedrawRuler(); }

        editor.TextChanged += TextChanged;
        editor.SelectionChanged += SelectionChanged;
        editor.LayoutUpdated += Laid;
        editor.OvertypeModeChanged += Overtype;
        editor.TrackChangesChanged += Overtype;
        editor.FormatPainterChanged += Overtype;
        editor.AutoCorrectOptions = _prefs.AutoCorrect;
        editor.AutoCorrected += Status;
        editor.MarkupView = _markupView;
        editor.ShowMarks = _showMarks;
        editor.Author = AuthorName;
        editor.EquationActivated += Equation;
        editor.NoteActivated += Note;
        editor.StatBlockActivated += StatBlock;
        editor.SpellingChanged += Spelling;
        editor.ImageSizeRequested += ImageSize;
        editor.ThesaurusRequested += ThesaurusOpen;
        editor.Typed += PlayTyped;
        editor.LinkActivated += Link;
        editor.LinkHovered += LinkHover;
        editor.LinkEditRequested += LinkEdit;
        editor.DiceRollRequested += DiceRoll;
        if (_spelling != null) editor.SpellChecker = _spelling;

        return () =>
        {
            editor.TextChanged -= TextChanged;
            editor.SelectionChanged -= SelectionChanged;
            editor.LayoutUpdated -= Laid;
            editor.OvertypeModeChanged -= Overtype;
            editor.TrackChangesChanged -= Overtype;
            editor.FormatPainterChanged -= Overtype;
            editor.AutoCorrected -= Status;
            editor.EquationActivated -= Equation;
            editor.NoteActivated -= Note;
            editor.StatBlockActivated -= StatBlock;
            editor.SpellingChanged -= Spelling;
            editor.ImageSizeRequested -= ImageSize;
            editor.ThesaurusRequested -= ThesaurusOpen;
            editor.Typed -= PlayTyped;
            editor.LinkActivated -= Link;
            editor.LinkHovered -= LinkHover;
            editor.LinkEditRequested -= LinkEdit;
            editor.DiceRollRequested -= DiceRoll;
        };
    }

    /// <summary>Only the window's chosen keymap is on, in every document.</summary>
    private void ApplyKeyboardMode(DocumentTab tab)
    {
        tab.Emacs.Enabled = _keyboardMode == Keyboard.KeyboardMode.Emacs;
        tab.WordStar.Enabled = _keyboardMode == Keyboard.KeyboardMode.WordStar;
        if (tab.SecondEmacs != null) tab.SecondEmacs.Enabled = tab.Emacs.Enabled;
        if (tab.SecondWordStar != null) tab.SecondWordStar.Enabled = tab.WordStar.Enabled;
    }

    /// <summary>A document coming forward looks as the one going back did: view, zoom, theme, text screen.</summary>
    private static void CopyView(DocumentTab from, DocumentTab to)
    {
        to.Editor.CopyViewFrom(from.Editor);
        to.Scroller.Background = from.Scroller.Background;
        to.Scroller.VerticalScrollBarVisibility = from.Scroller.VerticalScrollBarVisibility;
        to.Scroller.Height = from.Scroller.Height;
    }

    /// <summary>Brings a document to the front, and the window's chrome into step with it.</summary>
    private void SwitchTo(DocumentTab tab)
    {
        if (!_tabs.Contains(tab)) return;
        if (tab != _tab)
        {
            CopyView(_tab, tab);
            _tab.Frame.IsVisible = false;
            _tab = tab;
        }
        tab.Frame.IsVisible = true;
        SyncPanes(tab);
        MenuSplit.Header = (tab.IsSplit ? "✓ " : "  ") + "Sp_lit Window";

        UpdateTitle();
        UpdateCaretStatus();
        UpdateCountStatus();
        UpdatePageStatus();
        UpdateOvertypeStatus();
        SyncToolbarToCaret();
        RefreshSpelling();
        RefreshNavigation();
        RefreshComments();
        if (InTextScreen) RedrawTextScreen();

        // A scroller just made visible cannot always take focus until it has
        // been laid out, so the keyboard is given to it again once it has.
        Editor.Focus();
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (tab == _tab && !Editor.IsFocused && IsActive) Editor.Focus(); },
                                                    Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The next or previous document, round the end.</summary>
    private void CycleTab(int step)
    {
        if (_tabs.Count < 2) return;
        var next = _tabs[(_tabs.IndexOf(_tab) + step + _tabs.Count) % _tabs.Count];
        SwitchTo(next);
        SetStatus($"{next.Name} ({_tabs.IndexOf(next) + 1} of {_tabs.Count})");
    }

    /// <summary>
    /// Closes a document, asking first if it has unsaved changes. The last one
    /// is not closed but replaced with a new, empty document, so the window is
    /// never without one. False if the user kept it.
    /// </summary>
    private async Task<bool> CloseTabAsync(DocumentTab tab)
    {
        if (!_tabs.Contains(tab)) return false;
        if (tab.Modified)
        {
            SwitchTo(tab);
            if (!await ConfirmDiscardChangesAsync()) return false;
        }

        var name = tab.Name;
        tab.Autosave.Clear();

        if (_tabs.Count == 1)
        {
            var fresh = new DocumentTab();
            AddTab(fresh, copyViewFrom: tab);
            SwitchTo(fresh);
            LoadDocument(NewDocument(), null);
        }
        else if (tab == _tab)
        {
            var index = _tabs.IndexOf(tab);
            SwitchTo(_tabs[index == _tabs.Count - 1 ? index - 1 : index + 1]);
        }

        RemoveTab(tab);
        UpdateTabStrip();
        SetStatus($"Closed {name}");
        return true;
    }

    /// <summary>The tab a file being opened goes in: this one if it is empty and untouched, otherwise a new one.</summary>
    private void PrepareTabForOpening()
    {
        if (_tab.IsPristine) return;
        var tab = new DocumentTab();
        AddTab(tab, copyViewFrom: _tab);
        SwitchTo(tab);
    }

    /// <summary>A file already open here is brought forward rather than opened twice. True if it was.</summary>
    private bool SwitchToOpen(string path)
    {
        var full = Path.GetFullPath(path);
        var open = _tabs.FirstOrDefault(t => t.FilePath != null &&
            string.Equals(Path.GetFullPath(t.FilePath), full, StringComparison.OrdinalIgnoreCase));
        if (open == null) return false;

        SwitchTo(open);
        SetStatus($"{open.Name} is already open");
        return true;
    }

    // ========================================
    // THE TAB STRIP AND THE WINDOW MENU
    // ========================================

    /// <summary>
    /// The tabs, redrawn: one a document, its name, a dot while unsaved, and a
    /// close button. Shown once there are two, and never on the text screen.
    /// The Window menu is rebuilt with it.
    /// </summary>
    private void UpdateTabStrip()
    {
        RefreshWindowMenus();
        RebuildWindowMenu();   // before this window is registered, too
        if (TabStrip == null) return;

        TabStripBorder.IsVisible = _tabs.Count > 1 && !InTextScreen;
        TabStrip.Children.Clear();
        if (_tabs.Count < 2) return;

        foreach (var tab in _tabs)
        {
            var front = tab == _tab;
            var name = new TextBlock
            {
                Text = tab.Name,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = front ? FontWeight.SemiBold : FontWeight.Normal,
                MaxWidth = 200,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            name[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();

            var dot = new TextBlock
            {
                Text = "●",
                FontSize = 9,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = tab.Modified,
            };
            dot[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwAccent").ToBinding();
            ToolTip.SetTip(dot, "Not saved");

            var close = new Button
            {
                Content = "✕",
                FontSize = 10,
                Padding = new Thickness(4, 0),
                Margin = new Thickness(6, 0, 0, 0),
                MinWidth = 0,
                MinHeight = 0,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            close[!Avalonia.Controls.Primitives.TemplatedControl.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();
            ToolTip.SetTip(close, "Close (Ctrl+W)");
            close.Click += (_, e) => { e.Handled = true; _ = CloseTabAsync(tab); };

            var body = new StackPanel { Orientation = Orientation.Horizontal, Children = { name, dot, close } };
            var chip = new Border
            {
                Child = body,
                Padding = new Thickness(10, 4, 4, 5),
                BorderThickness = new Thickness(1, 1, 1, front ? 0 : 1),
                CornerRadius = new CornerRadius(4, 4, 0, 0),
                Cursor = new Cursor(StandardCursorType.Hand),
                Tag = tab,
            };
            chip[!Border.BorderBrushProperty] = this.GetResourceObservable("SwChromeBorder").ToBinding();
            chip[!Border.BackgroundProperty] = this.GetResourceObservable(front ? "SwEditorBackground" : "SwChromeBackground").ToBinding();
            ToolTip.SetTip(chip, tab.FilePath ?? tab.Name);

            // Right-click: the tab's own commands.
            var closeItem = new MenuItem { Header = "_Close" };
            closeItem.Click += (_, _) => _ = CloseTabAsync(tab);
            var moveItem = new MenuItem { Header = "_Move to New Window" };
            moveItem.Click += (_, _) => MoveTabToNewWindow(tab);
            chip.ContextMenu = new ContextMenu { ItemsSource = new[] { closeItem, moveItem } };

            // A click brings it forward; the middle button closes it, as in a browser.
            chip.PointerPressed += (_, e) =>
            {
                var point = e.GetCurrentPoint(chip);
                if (point.Properties.IsMiddleButtonPressed) { _ = CloseTabAsync(tab); e.Handled = true; }
                else if (point.Properties.IsLeftButtonPressed) { SwitchTo(tab); e.Handled = true; }
                // The right button is left to the tab's context menu.
            };
            TabStrip.Children.Add(chip);
        }
    }

    /// <summary>
    /// Window: the next, previous and close commands, then every document by
    /// number, the front one ticked — the way to them on the text screen too.
    /// </summary>
    private void RebuildWindowMenu()
    {
        if (MenuWindow == null) return;

        var items = new List<object>
        {
            Item("_Next Document", "Ctrl+Tab", () => CycleTab(+1), _tabs.Count > 1),
            Item("_Previous Document", "Ctrl+Shift+Tab", () => CycleTab(-1), _tabs.Count > 1),
            Item("_Close Document", "Ctrl+W", () => _ = CloseTabAsync(_tab)),
            Item("_Move to New Window", null, () => MoveTabToNewWindow(_tab), _tabs.Count > 1),
            new Separator(),
        };

        // This window's documents, then any other window's, numbered on from them.
        var number = 0;
        string Key() => ++number <= 9 ? $"_{number} " : "  ";
        foreach (var tab in _tabs)
            items.Add(Item($"{(tab == _tab ? "✓" : " ")} {Key()}{tab.Name}{(tab.Modified ? " *" : "")}", null, () => SwitchTo(tab)));

        var others = _windows.Where(w => w != this).ToList();
        if (others.Count > 0)
        {
            items.Add(new Separator());
            foreach (var other in others)
            {
                var place = $"window {_windows.IndexOf(other) + 1}";
                foreach (var tab in other._tabs.ToList())
                    items.Add(Item($"  {Key()}{tab.Name}{(tab.Modified ? " *" : "")}  ({place})", null, () => other.ShowDocument(tab)));
            }
        }
        MenuWindow.ItemsSource = items;

        static MenuItem Item(string header, string? gesture, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            if (gesture != null) item.InputGesture = KeyGesture.Parse(gesture);
            item.Click += (_, _) => action();
            return item;
        }
    }
}

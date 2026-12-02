using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SharpWriter.Keyboard;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// The whole window as an 80×25 text screen.
///
/// In text mode the graphical chrome — menu bar, toolbar, status bar, function
/// key bar — is put away, and the editor's area becomes a screen of character
/// cells centred on a black bezel: the menu bar on row 0, the document on rows
/// 1-22, the status line on row 23 and the function-key legend on row 24.
/// Everything is drawn in the editor's own cells and the theme's text palette.
///
/// The menus are generated from the real ones every time the bar is
/// activated, and choosing an item clicks the real item: there is no second
/// copy of the menus to drift out of step.
/// </summary>
public partial class MainWindow
{
    public const int ScreenColumns = 80;
    public const int ScreenRows = 25;

    /// <summary>Document rows: everything but the bar, the status line and the legend.</summary>
    private const int DocumentRows = ScreenRows - 3;

    private TextMenu _textMenu = null!;
    private readonly CellBuffer _barCells = new(ScreenColumns, 1);
    private readonly CellBuffer _statusCells = new(ScreenColumns, 2);
    private readonly CellBuffer _overlayCells = new(ScreenColumns, ScreenRows);

    /// <summary>The graphical chrome as it was, to put back on leaving text mode.</summary>
    private (bool Menu, bool Toolbar, bool Status, bool Keys, double Zoom)? _graphical;

    public bool InTextScreen => _graphical != null;

    /// <summary>Dialogs open over the screen, the topmost last; it has the keyboard.</summary>
    private readonly List<TextDialog> _dialogs = new();

    private TextDialog? TopDialog => _dialogs.Count == 0 ? null : _dialogs[^1];

    public System.Threading.Tasks.Task<string?> ShowTextDialogAsync(TextDialog dialog)
    {
        var done = new System.Threading.Tasks.TaskCompletionSource<string?>();

        dialog.Redraw += RedrawTextMenus;
        dialog.Closed += result =>
        {
            _dialogs.Remove(dialog);
            RedrawTextMenus();
            done.TrySetResult(result);
        };

        // A dialog opened from a menu replaces it, as on any screen.
        if (_textMenu.Active) _textMenu.Close();

        _dialogs.Add(dialog);
        RedrawTextMenus();
        return done.Task;
    }

    /// <summary>Set when a key the text menu consumed will arrive again as text.</summary>
    private bool _swallowMenuText;

    /// <summary>Alt went down and nothing else has yet: a lone Alt tap activates the bar.</summary>
    private bool _altAlone;

    private void SetUpTextScreen()
    {
        _textMenu = new TextMenu(BuildMenuNodes);
        _textMenu.Changed += RedrawTextMenus;

        Editor.ContextMenuHandler = ShowTextContextMenu;

        TextBar.Buffer = _barCells;
        TextStatus.Buffer = _statusCells;
        TextOverlay.Buffer = _overlayCells;

        ScreenHost.SizeChanged += (_, _) => { if (InTextScreen) FitTextScreen(); };

        // The status line repeats the status bar's own readouts, so it follows
        // them rather than computing anything twice.
        foreach (var block in new[] { StatusText, CountText, PageText, CaretText, OvertypeText, KeyModeText })
            block.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) RedrawTextStatus(); };
        FunctionKeys.PropertyChanged += (_, e) =>
        {
            if (e.Property == FunctionKeyBar.LayerProperty) RedrawTextStatus();
        };

        // Menu keys tunnel in ahead of the editor while a menu is open; Alt+letter
        // bubbles, so emacs keeps M-f while the bar is closed, as it does in the
        // graphical window.
        AddHandler(KeyDownEvent, OnTextScreenPreviewKey, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnTextScreenKey, RoutingStrategies.Bubble);
        AddHandler(KeyUpEvent, OnTextScreenKeyUp, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextScreenTextInput, RoutingStrategies.Tunnel);
    }

    // ========================================
    // ENTERING AND LEAVING
    // ========================================

    private void EnterTextScreen()
    {
        if (InTextScreen) return;

        _graphical = (MenuBarBorder.IsVisible, ToolbarBorder.IsVisible, StatusBarBorder.IsVisible,
                      FunctionKeyBorder.IsVisible, _zoom);

        MenuBarBorder.IsVisible = false;
        ToolbarBorder.IsVisible = false;
        StatusBarBorder.IsVisible = false;
        FunctionKeyBorder.IsVisible = false;
        UpdateRulerVisibility();             // the text screen has no ruler
        TabStripBorder.IsVisible = false;   // the Window menu and "Doc 2/3" stand in for it
        UpdateNavigationVisibility();       // View > Navigation Pane opens a box instead
        UpdateCommentsVisibility();         // and Review > Comments Pane a Comments box

        TextBar.IsVisible = true;
        TextStatus.IsVisible = true;
        TextOverlay.IsVisible = true;
        EditorScroller.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden;

        Screen.HorizontalAlignment = HorizontalAlignment.Center;
        Screen.VerticalAlignment = VerticalAlignment.Center;

        FitTextScreen();
        RedrawTextScreen();
        Editor.Focus();
    }

    private void LeaveTextScreen()
    {
        if (_graphical is not { } chrome) return;
        _graphical = null;

        _textMenu.Close();
        foreach (var dialog in _dialogs.ToList()) dialog.Close(null);

        MenuBarBorder.IsVisible = chrome.Menu;
        ToolbarBorder.IsVisible = chrome.Toolbar;
        StatusBarBorder.IsVisible = chrome.Status;
        FunctionKeyBorder.IsVisible = chrome.Keys;
        UpdateRulerVisibility();
        UpdateTabStrip();
        UpdateNavigationVisibility();
        RefreshNavigation();
        UpdateCommentsVisibility();
        RefreshComments();

        TextBar.IsVisible = false;
        TextStatus.IsVisible = false;
        TextOverlay.IsVisible = false;
        TextOverlay.IsHitTestVisible = false;
        EditorScroller.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;

        Screen.Width = double.NaN;
        Screen.Height = double.NaN;
        Screen.HorizontalAlignment = HorizontalAlignment.Stretch;
        Screen.VerticalAlignment = VerticalAlignment.Stretch;
        EditorScroller.Height = double.NaN;
        ScreenHost.Background = null;

        _zoom = chrome.Zoom;
        Editor.Zoom = _zoom;
        UpdateZoomStatus();
        ApplyCrt();
    }

    /// <summary>
    /// Sizes the screen to the window. The cells are the editor's, so the
    /// editor's zoom is what scales the screen — chosen so 80×25 cells fit,
    /// keeping their shape, with the rest of the window as bezel.
    /// </summary>
    private void FitTextScreen()
    {
        var host = ScreenHost.Bounds.Size;
        if (host.Width <= 0 || host.Height <= 0) host = new Size(Math.Max(Width, 640), Math.Max(Height - 40, 400));

        var cellAtOne = new Size(TextModeProjection.CellWidth * Model.PageSetup.PointsToDips,
                                 TextModeProjection.LineHeight * Model.PageSetup.PointsToDips);

        var fit = Math.Min(host.Width / (ScreenColumns * cellAtOne.Width),
                           host.Height / (ScreenRows * cellAtOne.Height));
        Editor.Zoom = Math.Clamp(fit, 0.4, 4.0);

        var cell = Editor.TextCell;
        Screen.Width = ScreenColumns * cell.Width;
        Screen.Height = ScreenRows * cell.Height;
        EditorScroller.Height = DocumentRows * cell.Height;

        foreach (var canvas in new[] { TextBar, TextStatus, TextOverlay })
            canvas.CellSize = cell;

        ScreenHost.Background = Brushes.Black;
        UpdateZoomStatus();
        ApplyCrt();
    }

    // ========================================
    // THE CRT
    // ========================================

    private bool _crtEnabled = true;

    /// <summary>
    /// Sets the tube up for the theme and the view. A retro theme's screen gets
    /// scanlines, glow and a vignette; the text screen also gets the curve of
    /// the glass, over exactly its 80×25 cells. The graphical views stay flat:
    /// curving them would put every click a few pixels from where it looked.
    /// </summary>
    private void ApplyCrt()
    {
        var p = ThemeCatalog.Get(_currentTheme);
        var on = p.Crt && _crtEnabled;

        Crt.IsVisible = on;
        MenuCrt.Header = _crtEnabled ? "✓ _CRT Effects" : "  _CRT Effects";
        if (!on) return;

        Crt.Scanlines = true;
        Crt.Vignette = true;
        Crt.Glow = true;

        // A phosphor monitor glows more than a colour one.
        Crt.GlowStrength = p.Colours == DisplayColours.Monochrome ? 0.3 : 0.18;
        Crt.ScanlineStrength = p.Colours == DisplayColours.Monochrome ? 0.32 : 0.22;

        if (InTextScreen)
        {
            Crt.Curvature = 0.035;
            Crt.Width = Screen.Width;
            Crt.Height = Screen.Height;
            Crt.HorizontalAlignment = HorizontalAlignment.Center;
            Crt.VerticalAlignment = VerticalAlignment.Center;

            // Six scanlines to a text row, so the lines sit in proportion to
            // the characters at any size the screen is fitted to.
            var scaling = RenderScaling;
            Crt.ScanlinePitch = Math.Max(2, (int)Math.Round(Editor.TextCell.Height * scaling / 6));
        }
        else
        {
            Crt.Curvature = 0;
            Crt.Width = double.NaN;
            Crt.Height = double.NaN;
            Crt.HorizontalAlignment = HorizontalAlignment.Stretch;
            Crt.VerticalAlignment = VerticalAlignment.Stretch;
            Crt.ScanlinePitch = Math.Max(2, (int)Math.Round(3 * RenderScaling));
        }

        Crt.Refresh();
    }

    private void OnToggleCrt(object? sender, RoutedEventArgs e)
    {
        _crtEnabled = !_crtEnabled;
        ApplyCrt();
        SetStatus(_crtEnabled ? "CRT effects on" : "CRT effects off");
    }

    // ========================================
    // DRAWING
    // ========================================

    private TextModePalette TextPaletteNow => Editor.TextPalette;

    private void RedrawTextScreen()
    {
        if (!InTextScreen) return;
        RedrawTextMenus();
        RedrawTextStatus();
    }

    private void RedrawTextMenus()
    {
        if (!InTextScreen) return;

        _textMenu.DrawBar(_barCells, 0, TextPaletteNow);

        using (_overlayCells.Batch())
        {
            _overlayCells.Clear();
            if (_textMenu.Active)
            {
                // The bar is drawn again on the overlay so it stays lit above
                // the open menu, whose shadow may fall across the document.
                _textMenu.DrawBar(_overlayCells, 0, TextPaletteNow);
                _textMenu.DrawMenus(_overlayCells, TextPaletteNow);
            }

            foreach (var dialog in _dialogs) dialog.Draw(_overlayCells, TextPaletteNow);

            // The cursor sits in the focused control of the top dialog, in
            // reverse video, as a text screen's hardware cursor did.
            if (TopDialog?.CursorOn(ScreenColumns, ScreenRows) is var (column, row) &&
                _overlayCells[column, row] is { } under)
            {
                _overlayCells.Set(column, row, under.Char, under.Background, under.Foreground);
            }
        }

        // Only an open menu or dialog catches the mouse; otherwise clicks
        // reach the document.
        var wasActive = TextOverlay.IsHitTestVisible;
        TextOverlay.IsHitTestVisible = _textMenu.Active || _dialogs.Count > 0;

        // However a menu or dialog closes — a choice, Esc, a click away — the
        // document has the keyboard again, or the next key typed would go nowhere.
        if (wasActive && !TextOverlay.IsHitTestVisible) Editor.Focus();
    }

    /// <summary>
    /// The status line and, under it, the function-key legend: numbers in the
    /// screen's colour, labels in reverse video, eight columns a key — the
    /// strip DOS programs kept along the bottom of the screen.
    /// </summary>
    private void RedrawTextStatus()
    {
        if (!InTextScreen) return;

        var palette = TextPaletteNow;
        using (_statusCells.Batch())
        {
            _statusCells.Fill(0, 0, ScreenColumns, 2, ' ', palette.Normal, palette.Background);

            // Which document, once there are several: "Doc 2/3", as Word for DOS numbered its windows.
            var doc = _tabs.Count > 1 ? $"Doc {_tabs.IndexOf(_tab) + 1}/{_tabs.Count}" : "";
            var right = string.Join("  ", new[]
            {
                doc, OvertypeText.Text, KeyModeText.Text, CountText.Text, PageText.Text, CaretText.Text,
            }.Where(s => !string.IsNullOrWhiteSpace(s)));

            var message = StatusText.Text ?? "";
            var room = Math.Max(0, ScreenColumns - right.Length - 3);
            if (message.Length > room) message = message[..room];

            _statusCells.Write(1, 0, message, palette.Normal, palette.Background);
            _statusCells.Write(ScreenColumns - 1 - right.Length, 0, right, palette.Bright, palette.Background);

            var layer = FunctionKeyMap.Layer(FunctionKeys.Layer);
            for (var i = 0; i < 10; i++)
            {
                var number = (i + 1).ToString();
                var column = i * 8;
                _statusCells.Write(column, 1, number, palette.Normal, palette.Background);

                var label = (layer[i]?.Label ?? "").PadRight(8 - number.Length);
                _statusCells.Write(column + number.Length, 1, label[..(8 - number.Length)],
                    palette.BarForeground, layer[i] == null ? palette.Background : palette.BarBackground);
            }
        }
    }

    // ========================================
    // THE MENUS, FROM THE REAL ONES
    // ========================================

    /// <summary>
    /// The real menus as text-menu nodes: labels, access keys, shortcuts,
    /// enabled state, and a click on the real item as the action. Built afresh
    /// each time, so recent files and the ✓/● marks are always current.
    /// </summary>
    private IReadOnlyList<MenuNode> BuildMenuNodes() => Nodes(MainMenu.Items);

    private static IReadOnlyList<MenuNode> Nodes(IEnumerable<object?> items) =>
        items.Where(item => item is not Control { IsVisible: false }).Select(item => item switch
        {
            Separator => MenuNode.Separator(),
            MenuItem menuItem => MenuNode.FromHeader(
                MenuLabel(menuItem.Header?.ToString() ?? ""),
                Gesture(menuItem.InputGesture),
                menuItem.IsEnabled,
                menuItem.Items.Count > 0 ? Nodes(menuItem.Items) : null,
                () => menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent))),
            _ => null,
        }).OfType<MenuNode>().ToList();

    /// <summary>The menus' state marks, in characters a text screen had.</summary>
    private static string MenuLabel(string header) => header.Replace('●', '•').Replace('✓', '√');

    /// <summary>A shortcut as the menus' right-hand column shows it, in plain characters.</summary>
    private static string Gesture(KeyGesture? gesture)
    {
        if (gesture == null) return "";
        return gesture.ToString()
            .Replace("OemPlus", "+").Replace("OemMinus", "-")
            .Replace("D0", "0").Replace("D1", "1").Replace("D2", "2").Replace("D3", "3");
    }

    // ========================================
    // FILES
    // ========================================

    /// <summary>Where the text-mode file dialogs start: the last directory used.</summary>
    private string? _textFileDirectory;

    /// <summary>The system picker, or on the text screen the text-mode one.</summary>
    private async System.Threading.Tasks.Task<IReadOnlyList<Avalonia.Platform.Storage.IStorageFile>> OpenFilesAsync(
        Avalonia.Platform.Storage.FilePickerOpenOptions options)
    {
        if (!InTextScreen) return await StorageProvider.OpenFilePickerAsync(options);

        var patterns = options.FileTypeFilter?.SelectMany(f => f.Patterns ?? Array.Empty<string>()) ?? Array.Empty<string>();
        var path = await TextFileDialogAsync(options.Title ?? "Open", patterns, mustExist: true, null, null);
        return path == null
            ? Array.Empty<Avalonia.Platform.Storage.IStorageFile>()
            : new Avalonia.Platform.Storage.IStorageFile[] { new LocalStorageFile(path) };
    }

    private async System.Threading.Tasks.Task<Avalonia.Platform.Storage.IStorageFile?> SaveFileAsync(
        Avalonia.Platform.Storage.FilePickerSaveOptions options)
    {
        if (!InTextScreen) return await StorageProvider.SaveFilePickerAsync(options);

        var patterns = options.FileTypeChoices?.SelectMany(f => f.Patterns ?? Array.Empty<string>()) ?? Array.Empty<string>();
        var path = await TextFileDialogAsync(options.Title ?? "Save", patterns, mustExist: false,
                                             options.SuggestedFileName, options.DefaultExtension);
        return path == null ? null : new LocalStorageFile(path);
    }

    /// <summary>
    /// The text-mode file dialog: a name to type, the directory, and a listing
    /// of its directories and the files that fit. Enter on a directory goes into
    /// it; a typed path goes there. Saving over a file asks first, and No comes
    /// back to the listing rather than abandoning the save.
    /// </summary>
    private async System.Threading.Tasks.Task<string?> TextFileDialogAsync(
        string title, IEnumerable<string> patterns, bool mustExist, string? suggested, string? extension)
    {
        var start = _textFileDirectory
                    ?? (_currentFilePath != null ? System.IO.Path.GetDirectoryName(_currentFilePath) : null)
                    ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var browser = new FileBrowser(start, patterns.ToList());

        var name = suggested ?? "";
        if (name.Length > 0 && !string.IsNullOrEmpty(extension) && System.IO.Path.GetExtension(name).Length == 0)
            name += "." + extension.TrimStart('.');

        while (true)
        {
            string? chosen = null;

            var box = new TextDialog(title, 72, 21);
            box.Add(new TextLabel("File _name:") { Column = 2, Row = 1 });
            var field = box.Add(new TextField(name) { Column = 14, Row = 1, Width = 54 });
            var where = box.Add(TextLabel.Literal("", 2, 3));
            var list = box.Add(new TextList(Array.Empty<string>()) { Column = 2, Row = 4, Width = 66, Height = 11 });
            var message = box.Add(TextLabel.Literal("", 2, 15, bright: true));
            var buttons = box.Buttons((mustExist ? "_Open" : "_Save", "ok", true, false), ("Cancel", "cancel", false, true));

            IReadOnlyList<FileEntry> entries = Array.Empty<FileEntry>();
            void List()
            {
                entries = browser.Entries();
                list.Items = entries.Select(e => e.Display).ToList();
                var directory = browser.Directory.Length == 0 ? "Drives" : browser.Directory;
                where.Text = directory.Length > 66 ? "…" + directory[^65..] : directory;
            }
            List();

            // Moving through the listing puts a file's name in the box, as it
            // did on every such screen; Enter or a second click opens.
            list.SelectionChanged += i =>
            {
                if (i < entries.Count && entries[i].Kind == FileEntryKind.File) field.Text = entries[i].Name;
            };
            list.Chosen += i =>
            {
                if (i >= entries.Count) return;
                if (entries[i].Kind == FileEntryKind.File)
                {
                    field.Text = entries[i].Name;
                    box.Press(buttons[0]);
                    return;
                }
                browser.Enter(entries[i]);
                List();
            };

            box.OnButton = id =>
            {
                if (id != "ok") return true;

                var (outcome, path) = browser.Resolve(field.Text, mustExist, extension);
                switch (outcome)
                {
                    case FileBrowser.Outcome.Navigated:
                        field.Text = "";
                        message.Text = "";
                        List();
                        return false;
                    case FileBrowser.Outcome.NotFound:
                        message.Text = $"Cannot find “{System.IO.Path.GetFileName(path)}”.";
                        return false;
                    case FileBrowser.Outcome.Invalid:
                        message.Text = "Type a file name, or choose one from the list.";
                        return false;
                    default:
                        chosen = path;
                        return true;
                }
            };

            if (await ShowTextDialogAsync(box) != "ok" || chosen == null) return null;

            name = System.IO.Path.GetFileName(chosen);
            _textFileDirectory = System.IO.Path.GetDirectoryName(chosen);

            if (mustExist || !System.IO.File.Exists(chosen)) return chosen;

            var answer = await MessageBox.ShowAsync(this, title,
                $"“{name}” already exists.", "Do you want to replace it?",
                ("Replace", MessageBoxResult.Ok, true), ("Cancel", MessageBoxResult.Cancel, false));
            if (answer == MessageBoxResult.Ok) return chosen;
        }
    }

    // ========================================
    // COLOUR, AND THE RIGHT-CLICK MENU
    // ========================================

    private static string ColourName(string hex)
    {
        var index = TextModePalette.Cga.ToList().FindIndex(c => string.Equals(c, hex, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? TextSwatches.Names[index] : hex;
    }

    /// <summary>
    /// Text colour or highlight on the text screen: the sixteen colours a text
    /// screen had, as swatches. A colour chosen here is one of them exactly,
    /// so it shows unchanged in every view.
    /// </summary>
    private async System.Threading.Tasks.Task ShowTextColourAsync(
        string title, string clearLabel, string? current, Action<string?> apply)
    {
        var start = string.IsNullOrEmpty(current) ? 7 : TextModePalette.Nearest(current);

        var box = new TextDialog(title, 48, 9);
        var swatches = box.Add(new TextSwatches(start) { Column = 3, Row = 1 });
        var name = box.Add(TextLabel.Literal(TextSwatches.Names[start], 3, 4, bright: true));
        swatches.SelectionChanged += i => name.Text = TextSwatches.Names[i];

        var buttons = box.Buttons(("OK", "ok", true, false), (clearLabel, "clear", false, false), ("Cancel", "cancel", false, true));
        swatches.Chosen += _ => box.Press(buttons[0]);

        switch (await ShowTextDialogAsync(box))
        {
            case "ok": apply(TextModePalette.Cga[swatches.Selected]); break;
            case "clear": apply(null); break;
        }
        SyncToolbarToCaret();
    }

    /// <summary>
    /// The editor's right-click menu on the text screen: the same items, as a
    /// menu drawn at the cell that was clicked.
    /// </summary>
    private bool ShowTextContextMenu(IReadOnlyList<object> items, Point position)
    {
        if (!InTextScreen) return false;

        var at = Editor.TranslatePoint(position, TextOverlay) ?? default;
        var (column, row) = TextOverlay.CellAt(at);
        _textMenu.OpenPopup(Nodes(items), Math.Max(0, column), Math.Max(1, row));
        return true;
    }

    // ========================================
    // FIND AND REPLACE
    // ========================================

    /// <summary>The last search on the text screen, kept so F3 can repeat it with no dialog.</summary>
    private FindSession? _textFind;

    /// <summary>
    /// Find and Replace on the text screen. It sits at the bottom of the screen
    /// so the match it selects stays in view above it, and its buttons search
    /// without closing it — the same FindSession the graphical dialog uses, so
    /// both say "Match 3 of 12" about the same match.
    /// </summary>
    private async System.Threading.Tasks.Task ShowTextFindAsync(bool focusReplace)
    {
        var session = _textFind ??= new FindSession(this)
        {
            MatchCase = _prefs.FindMatchCase,
            WholeWord = _prefs.FindWholeWord,
            WrapAround = _prefs.FindWrapAround,
            UseRegex = _prefs.FindUseRegex,
            Wildcards = _prefs.FindWildcards && !_prefs.FindUseRegex,
            MatchPrefix = _prefs.FindPrefix,
            MatchSuffix = _prefs.FindSuffix,
        };
        session.SeedFromSelection();

        var box = new TextDialog(focusReplace ? "Replace" : "Find", 76, 11) { Top = ScreenRows - 2 - 11 };
        box.Add(new TextLabel("Fi_nd what:") { Column = 2, Row = 1 });
        var term = box.Add(new TextField(session.Term) { Column = 16, Row = 1, Width = 56 });
        box.Add(new TextLabel("Replace _with:") { Column = 2, Row = 2 });
        var replacement = box.Add(new TextField(session.Replacement) { Column = 16, Row = 2, Width = 56 });

        var matchCase = box.Add(new TextCheck("Match _case", session.MatchCase) { Column = 2, Row = 4 });
        var whole = box.Add(new TextCheck("Wh_ole word", session.WholeWord) { Column = 22, Row = 4 });
        var wrap = box.Add(new TextCheck("Wra_p around", session.WrapAround) { Column = 42, Row = 4 });
        var regex = box.Add(new TextCheck("Rege_x", session.UseRegex) { Column = 61, Row = 4 });
        var wildcards = box.Add(new TextCheck("Wil_dcards", session.Wildcards) { Column = 2, Row = 5 });
        var prefix = box.Add(new TextCheck("Pr_efix", session.MatchPrefix) { Column = 22, Row = 5 });
        var suffix = box.Add(new TextCheck("Su_ffix", session.MatchSuffix) { Column = 42, Row = 5 });
        var result = box.Add(TextLabel.Literal(session.Count(), 2, 6, bright: true));

        box.Buttons(("Find _Next", "next", true, false), ("Pre_vious", "previous", false, false),
                    ("_Replace", "replace", false, false), ("Replace _All", "all", false, false),
                    ("Close", "close", false, true));
        box.Focus(focusReplace ? replacement : term);

        void Sync()
        {
            session.Term = term.Text;
            session.Replacement = replacement.Text;
            session.MatchCase = matchCase.IsChecked;
            session.WholeWord = whole.IsChecked;
            session.WrapAround = wrap.IsChecked;
            session.UseRegex = regex.IsChecked;
            session.Wildcards = wildcards.IsChecked && !regex.IsChecked;
            session.MatchPrefix = prefix.IsChecked;
            session.MatchSuffix = suffix.IsChecked;
        }

        term.TextChanged += _ => { Sync(); result.Text = session.Count(); };
        foreach (var check in new[] { matchCase, whole, wrap, regex, wildcards, prefix, suffix })
            check.Toggled += _ => { Sync(); result.Text = session.Count(); };

        box.OnButton = id =>
        {
            Sync();
            result.Text = id switch
            {
                "next" => session.FindNext(),
                "previous" => session.FindPrevious(),
                "replace" => session.ReplaceOne(),
                "all" => session.ReplaceAll(),
                _ => result.Text,
            };
            return id == "close";
        };

        await ShowTextDialogAsync(box);

        Sync();
        _prefs.FindMatchCase = session.MatchCase;
        _prefs.FindWholeWord = session.WholeWord;
        _prefs.FindWrapAround = session.WrapAround;
        _prefs.FindUseRegex = session.UseRegex;
        _prefs.FindWildcards = session.Wildcards;
        _prefs.FindPrefix = session.MatchPrefix;
        _prefs.FindSuffix = session.MatchSuffix;
    }

    // ========================================
    // KEYS AND THE MOUSE
    // ========================================

    private static TextMenu.Key? MenuKey(Key key) => key switch
    {
        Key.Up => TextMenu.Key.Up,
        Key.Down => TextMenu.Key.Down,
        Key.Left => TextMenu.Key.Left,
        Key.Right => TextMenu.Key.Right,
        Key.Enter => TextMenu.Key.Enter,
        Key.Escape => TextMenu.Key.Escape,
        _ => null,
    };

    private static char LetterOf(Key key) =>
        key is >= Key.A and <= Key.Z ? (char)('A' + (key - Key.A)) :
        key is >= Key.D0 and <= Key.D9 ? (char)('0' + (key - Key.D0)) :
        '\0';

    /// <summary>F10, and every key while a menu is open: the menu has the keyboard.</summary>
    private void OnTextScreenPreviewKey(object? sender, KeyEventArgs e)
    {
        _swallowMenuText = false;
        if (!InTextScreen) return;

        if (TopDialog is { } dialog)
        {
            DialogKeyDown(dialog, e);
            return;
        }

        if (e.Key is Key.LeftAlt or Key.RightAlt) { _altAlone = true; return; }
        _altAlone = false;

        if (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.None)
        {
            if (_textMenu.Active) _textMenu.Close(); else _textMenu.ActivateBar();
            e.Handled = true;
            return;
        }

        if (!_textMenu.Active) return;

        if (MenuKey(e.Key) is { } key)
        {
            _textMenu.Press(key);
            e.Handled = true;
            return;
        }

        var letter = LetterOf(e.Key);
        if (letter != '\0' && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _textMenu.PressLetter(letter);
            _swallowMenuText = true;
            e.Handled = true;
            return;
        }

        // Anything else — a function key, Tab — is not the menu's, and must not
        // reach the document while a menu is down either.
        if (e.Key is not (>= Key.F1 and <= Key.F9)) e.Handled = true;
    }

    /// <summary>Alt+letter with the bar closed opens that menu — once the editor's keymap has passed on it.</summary>
    private void OnTextScreenKey(object? sender, KeyEventArgs e)
    {
        if (!InTextScreen || e.Handled || _textMenu.Active) return;
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Alt) || e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;

        var letter = LetterOf(e.Key);
        if (letter != '\0' && _textMenu.OpenTopByKey(letter))
        {
            _swallowMenuText = true;
            e.Handled = true;
        }
    }

    /// <summary>Alt pressed and released on its own activates the bar, as in every DOS and Windows program.</summary>
    private void OnTextScreenKeyUp(object? sender, KeyEventArgs e)
    {
        if (!InTextScreen) return;
        if (e.Key is Key.LeftAlt or Key.RightAlt && _altAlone)
        {
            _altAlone = false;
            if (_textMenu.Active) _textMenu.Close(); else _textMenu.ActivateBar();
            e.Handled = true;

            // Avalonia's own Alt handling sees the same tap and may open the
            // graphical menu, hidden as it is; it must not keep the keyboard.
            if (MainMenu.IsOpen) MainMenu.Close();
            Editor.Focus();
        }
    }

    /// <summary>
    /// A key while a dialog is open: it is modal, so nothing reaches the
    /// document or the menus. Characters are left to arrive as text input, so a
    /// field gets exactly what was typed — case, layout and all.
    /// </summary>
    private void DialogKeyDown(TextDialog dialog, KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        DialogKey? key = e.Key switch
        {
            Key.Tab => shift ? DialogKey.BackTab : DialogKey.Tab,
            Key.Up => DialogKey.Up,
            Key.Down => DialogKey.Down,
            Key.Left => DialogKey.Left,
            Key.Right => DialogKey.Right,
            Key.Home => DialogKey.Home,
            Key.End => DialogKey.End,
            Key.PageUp => DialogKey.PageUp,
            Key.PageDown => DialogKey.PageDown,
            Key.Enter => DialogKey.Enter,
            Key.Escape => DialogKey.Escape,
            Key.Back => DialogKey.Backspace,
            Key.Delete => DialogKey.Delete,
            _ => null,
        };

        if (key is { } k)
        {
            dialog.Key(k);
            e.Handled = true;
            return;
        }

        if (alt && !ctrl && LetterOf(e.Key) is var letter and not '\0')
        {
            dialog.Hotkey(letter);
            _swallowMenuText = true;
            e.Handled = true;
            return;
        }

        // A character key without Ctrl is left for its text input; anything
        // else — Ctrl+key, a function key — goes nowhere while the dialog is up.
        var typesText = !ctrl && !alt && e.Key is not (>= Key.F1 and <= Key.F24);
        if (!typesText) e.Handled = true;
    }

    private void OnTextScreenTextInput(object? sender, TextInputEventArgs e)
    {
        if (_swallowMenuText)
        {
            _swallowMenuText = false;
            e.Handled = true;
            return;
        }

        if (TopDialog is { } dialog && !string.IsNullOrEmpty(e.Text))
        {
            dialog.Type(e.Text);
            e.Handled = true;
        }
    }

    private void OnTextBarPressed(object? sender, PointerPressedEventArgs e)
    {
        var (column, _) = TextBar.CellAt(e.GetPosition(TextBar));
        if (column < 0) return;
        _textMenu.Click(column, 0, ScreenColumns, ScreenRows);
        e.Handled = true;
    }

    private void OnTextOverlayPressed(object? sender, PointerPressedEventArgs e)
    {
        var (column, row) = TextOverlay.CellAt(e.GetPosition(TextOverlay));
        e.Handled = true;

        // A dialog is modal: a click inside it reaches its controls, a click
        // outside it nothing at all.
        if (TopDialog is { } dialog)
        {
            var (left, top) = dialog.Origin(ScreenColumns, ScreenRows);
            dialog.Click(column - left - 1, row - top - 1);
            return;
        }

        _textMenu.Click(column, row, ScreenColumns, ScreenRows);
    }

    /// <summary>A click on the legend row presses that function key, on the layer showing.</summary>
    private void OnTextStatusPressed(object? sender, PointerPressedEventArgs e)
    {
        var (column, row) = TextStatus.CellAt(e.GetPosition(TextStatus));
        if (row != 1 || column < 0) return;

        if (FunctionKeyMap.Find(column / 8 + 1, FunctionKeys.Layer) is { } binding)
        {
            Execute(binding.Command);
            e.Handled = true;
        }
    }
}

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;

namespace SharpWriter;

public partial class MainWindow : Window, IFindTarget, TextMode.ITextScreenHost
{
    private readonly Preferences _prefs;
    private double _zoom = 1.0;
    private double _baseFontSize = 14;
    private string _currentFontFamily = "Consolas";
    private Keyboard.KeyboardMode _keyboardMode;
    private string _currentTheme = "modern";

    private Keyboard.MenuKeyboard _menuKeyboard = null!;

    /// <summary>Guards the toolbar/model feedback loop while the toolbar is being synced.</summary>
    private bool _syncingToolbar;

    private FindReplaceWindow? _findWindow;
    private bool _forceClose;

    /// <summary>
    /// Word counting walks the whole document, so it is debounced rather than
    /// run on every keystroke. Caret position only scans up to the caret and is
    /// cheap enough to update live.
    /// </summary>
    private readonly DispatcherTimer _countDebounce;

    private static readonly string[] FontSizes = {
        "8", "9", "10", "11", "12", "14", "16", "18",
        "20", "24", "28", "32", "36", "48", "72"
    };

    private static readonly string[] FontFamilies = {
        "Consolas", "Courier New", "Arial", "Times New Roman",
        "Georgia", "Verdana", "Tahoma", "Segoe UI",
        "Cascadia Mono", "Comic Sans MS"
    };

    public MainWindow() : this(null) { }

    /// <summary>A window, with a tab carried in from another window, or a new document.</summary>
    public MainWindow(DocumentTab? carried)
    {
        _prefs = Preferences.Load();

        // A saved version being looked at refuses edits; the status bar says why (MainWindow.Versions.cs).
        Model.UndoStack.Refused += OnEditRefused;
        Closed += (_, _) => Model.UndoStack.Refused -= OnEditRefused;

        InitializeComponent();

        // The first document, before anything asks for the editor.
        _carriedIn = carried != null;
        _tab = carried ?? new DocumentTab();
        AddTab(_tab, copyViewFrom: null);
        _tab.Frame.IsVisible = true;

        FontFamilyBox.ItemsSource = FontFamilies;
        FontSizeBox.ItemsSource = FontSizes;
        StyleBox.ItemsSource = Model.StyleSheet.CreateDefault().Names;

        // Word count and pagination both walk the whole document, so they are
        // debounced together rather than run on every keystroke.
        _countDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _countDebounce.Tick += (_, _) =>
        {
            _countDebounce.Stop();
            UpdateCountStatus();
            UpdatePageStatus();
            RefreshSpelling();
            RefreshNavigation();
            RefreshComments();
        };

        SetUpSpellChecking();
        SetUpAutosave();
        SetUpNavigation();
        SetUpComments();
        SetUpFormatPainter();
        SetUpSymbols();
        ApplyAutoCorrect();

        // Function keys are the window's, wherever focus is in it, so they are
        // caught tunnelling in before any control can claim them. The same
        // handlers track the modifiers, so the legend shows the layer in reach.
        AddHandler(KeyDownEvent, OnFunctionKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnModifierKeyUp, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => FunctionKeys.Layer = Keyboard.FunctionKeyLayer.Plain;
        FunctionKeys.KeyInvoked += binding => Execute(binding.Command);

        _menuKeyboard = new Keyboard.MenuKeyboard(this, MainMenu);
        SetUpTextScreen();
        SetUpSound();

        // Custom title bar: keep its glyph / inset in sync with the window state
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty) UpdateWindowChrome();
        };
        UpdateWindowChrome();

        ApplyPreferences();

        UpdateCaretStatus();
        UpdateCountStatus();
        SetStatus("Ready");
    }

    // ========================================
    // PREFERENCES
    // ========================================

    /// <summary>
    /// Restores the saved session. Order matters: <see cref="ApplyTheme"/> forces
    /// the editor font to the palette's own, so the saved font choice has to be
    /// applied after it, and the zoom factor has to be set before the font-size
    /// combo fires its change handler.
    /// </summary>
    private void ApplyPreferences()
    {
        _crtEnabled = _prefs.CrtEffects;
        SetTypewriterSounds(_prefs.TypewriterSounds);
        _zoom = _prefs.Zoom;
        _baseFontSize = _prefs.FontSize;
        _whitePage = _prefs.WhitePageInDark;
        ApplyTheme(_prefs.Theme, announce: false);

        _currentFontFamily = Array.IndexOf(FontFamilies, _prefs.FontFamily) >= 0
            ? _prefs.FontFamily
            : "Consolas";

        var sizeText = _prefs.FontSize.ToString("0.##", CultureInfo.InvariantCulture);
        if (Array.IndexOf(FontSizes, sizeText) < 0)
        {
            sizeText = "14";
            _baseFontSize = 14;
        }

        _syncingToolbar = true;
        FontFamilyBox.SelectedItem = _currentFontFamily;
        FontSizeBox.SelectedItem = sizeText;
        _syncingToolbar = false;

        Editor.Zoom = _zoom;

        // The saved font is the default for a new document; existing runs carry
        // their own, so this only seeds a fresh one. A document carried in
        // from another window keeps what it has.
        if (!_carriedIn) LoadDocument(NewDocument(), null);
        UpdateTitle();

        ToolbarBorder.IsVisible = _prefs.ToolbarVisible;
        MenuToolbar.Header = _prefs.ToolbarVisible ? "✓ _Toolbar" : "  _Toolbar";
        StatusBarBorder.IsVisible = _prefs.StatusBarVisible;
        MenuStatusBar.Header = _prefs.StatusBarVisible ? "✓ _Status Bar" : "  _Status Bar";

        _rulerWanted = _prefs.RulerVisible;
        SetUpRuler();
        _showMarks = _prefs.ShowFormattingMarks;
        UpdateMarksMenu();

        FunctionKeyBorder.IsVisible = _prefs.FunctionKeyBarVisible;
        MenuFunctionKeys.Header = _prefs.FunctionKeyBarVisible ? "✓ _Function Key Bar" : "  _Function Key Bar";

        SetKeyboardMode(
            Enum.TryParse<Keyboard.KeyboardMode>(_prefs.KeyboardMode, ignoreCase: true, out var mode)
                ? mode
                : Keyboard.KeyboardMode.Standard,
            announce: false);

        // (A new document's page is the default one already: NewDocument sets it,
        // so nothing here is put on the undo stack.)
        Editor.ShowMarginGuides = _prefs.ShowMarginGuides;
        MenuMarginGuides.Header = _prefs.ShowMarginGuides ? "✓ _Margin Guides" : "  _Margin Guides";

        // Only honour the saved setting when a dictionary actually exists.
        _spelling.Enabled = _prefs.SpellCheckEnabled && _spelling.IsAvailable;
        UpdateSpellCheckMenu();
        RefreshSpelling();

        _recent = new RecentFiles(_prefs.RecentFiles);
        RebuildRecentFilesMenu();

        UpdateOvertypeStatus();
        UpdateZoomStatus();

        SetViewMode(
            Enum.TryParse<EditorViewMode>(_prefs.ViewMode, ignoreCase: true, out var view)
                ? view
                : EditorViewMode.Draft,
            announce: false);

        Width = _prefs.WindowWidth;
        Height = _prefs.WindowHeight;
        if (_prefs.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void SavePreferences()
    {
        _prefs.Theme = _themeChoice;
        _prefs.WhitePageInDark = _whitePage;
        _prefs.FontFamily = _currentFontFamily;
        _prefs.FontSize = _baseFontSize;
        _prefs.KeyboardMode = _keyboardMode.ToString();
        _prefs.CrtEffects = _crtEnabled;
        _prefs.TypewriterSounds = _typewriterSounds;

        // Text mode puts the chrome away and fits its own zoom; what is saved
        // is the graphical window as it will come back.
        _prefs.Zoom = _graphical?.Zoom ?? _zoom;
        _prefs.ToolbarVisible = _graphical?.Toolbar ?? ToolbarBorder.IsVisible;
        _prefs.StatusBarVisible = _graphical?.Status ?? StatusBarBorder.IsVisible;
        _prefs.FunctionKeyBarVisible = _graphical?.Keys ?? FunctionKeyBorder.IsVisible;
        _prefs.RulerVisible = _rulerWanted;
        _prefs.ShowFormattingMarks = _showMarks;
        _prefs.WindowMaximized = WindowState == WindowState.Maximized;

        _prefs.SpellCheckEnabled = _spelling.Enabled;
        // Another window may have opened files since this one read the list:
        // theirs are kept too, after this window's own.
        var others = OpenWindows.Count > 1 ? Preferences.Load().RecentFiles : new List<string>();
        _prefs.RecentFiles = new RecentFiles(_recent.Paths.Concat(others)).Paths.ToList();
        _prefs.ViewMode = Editor.ViewMode.ToString();
        _prefs.NavigationPaneVisible = _navigationWanted;
        _prefs.NavigationPaneWidth = NavPane.Width;
        _prefs.CommentsPaneWidth = CommentPane.Width;
        _prefs.ShowMarginGuides = Editor.ShowMarginGuides;

        // The page is the document's own now; the preference is only the
        // default for new documents, changed from Page Setup when asked.

        // Only a normal window has a geometry worth restoring.
        if (WindowState == WindowState.Normal)
        {
            if (ClientSize.Width > 0) _prefs.WindowWidth = ClientSize.Width;
            if (ClientSize.Height > 0) _prefs.WindowHeight = ClientSize.Height;
            _prefs.WindowX = Position.X;
            _prefs.WindowY = Position.Y;
        }

        _prefs.Save();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Register(this);

        // A window a document was moved into is placed beside the one it came from.
        if (!_carriedIn) RestoreWindowPosition();

        // Here rather than in the constructor, so any message has a window
        // to sit on.
        _ = StartAsync();
    }

    /// <summary>
    /// The file Windows started SharpWriter with — a double-clicked document,
    /// or one chosen under Open With — or null.
    /// </summary>
    public string? StartupPath { get; init; }

    /// <summary>
    /// Opens the startup file, then offers back anything a crashed session
    /// left. In that order: recovering only ever replaces a document that is
    /// unmodified, so nothing opened is lost either way.
    /// </summary>
    private async Task StartAsync()
    {
        if (StartupPath != null) await OpenPathAsync(StartupPath);

        // Only the window the app starts with: a window a document was moved
        // into is not a fresh start, and its snapshots are the other window's.
        if (!_carriedIn) await OfferRecoveryAsync();
    }

    /// <summary>
    /// Restores the saved position only when it still lands on a connected
    /// screen. Monitor layouts change between sessions, and a window restored
    /// off-screen is effectively unrecoverable for the user.
    /// </summary>
    private void RestoreWindowPosition()
    {
        if (_prefs.WindowMaximized) return;
        if (_prefs.WindowX == int.MinValue || _prefs.WindowY == int.MinValue) return;

        var candidate = new PixelPoint(_prefs.WindowX, _prefs.WindowY);
        foreach (var screen in Screens.All)
        {
            var area = screen.WorkingArea;
            var titleBarVisible =
                candidate.X >= area.X - 50 &&
                candidate.X <= area.X + area.Width - 120 &&
                candidate.Y >= area.Y &&
                candidate.Y <= area.Y + area.Height - 40;

            if (titleBarVisible)
            {
                Position = candidate;
                return;
            }
        }
    }

    private void UpdateTitle()
    {
        // Keep the {name} field in sync with the file the document came from.
        Editor.DocumentName = DocumentName;

        Title = $"#Writer - {(_modified ? "*" : "")}{DocumentName}";
        UpdateTabStrip();
    }

    private void SetStatus(string msg)
    {
        StatusText.Text = msg;
    }

    private void UpdateKeyModeIndicator()
    {
        KeyModeText.Text = _keyboardMode switch
        {
            Keyboard.KeyboardMode.Emacs => "EMACS",
            Keyboard.KeyboardMode.WordStar => "WS",
            _ => "",
        };
    }

    /// <summary>
    /// TRK while changes are tracked and OVR when overtype is on, as Word does
    /// it; FMT while the format painter is armed (the text screen has no
    /// brush cursor to show it). Blank otherwise.
    /// </summary>
    private void UpdateOvertypeStatus()
    {
        OvertypeText.Text = string.Join(" ", new[]
        {
            Editor.FormatPainterArmed ? "FMT" : "", Editor.TrackChanges ? "TRK" : "", Editor.OvertypeMode ? "OVR" : "",
        }.Where(s => s.Length > 0));
        UpdateReviewMenu();
        UpdateFormatPainter();
    }

    private void UpdateZoomStatus()
    {
        ZoomButton.Content = $"{(int)Math.Round(_zoom * 100)}%";
    }

    private void OnZoomPreset(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } &&
            double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var zoom))
        {
            SetZoom(zoom);
        }
    }

    // ========================================
    // STATUS BAR READOUTS
    // ========================================

    private void UpdateCaretStatus()
    {
        var text = Editor.Text;
        var caret = Math.Clamp(Editor.CaretIndex, 0, text.Length);

        // Scan to the caret rather than splitting the whole document.
        var line = 1;
        var lineStart = 0;
        for (var i = 0; i < caret; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }
        var column = caret - lineStart + 1;

        var selected = Editor.Selection.Length;
        CaretText.Text = selected > 0
            ? $"Ln {line}, Col {column}  ({selected:N0} selected)"
            : $"Ln {line}, Col {column}";
    }

    /// <summary>
    /// Pulls the toolbar's toggles and font pickers into line with the
    /// formatting at the caret, the way every word processor does.
    /// </summary>
    private void SyncToolbarToCaret()
    {
        if (_syncingToolbar) return;
        _syncingToolbar = true;

        try
        {
            BtnBold.IsChecked = Editor.SelectionHas(f => f.Bold);
            BtnItalic.IsChecked = Editor.SelectionHas(f => f.Italic);
            BtnUnderline.IsChecked = Editor.SelectionHas(f => f.Underline);
            BtnStrike.IsChecked = Editor.SelectionHas(f => f.Strikethrough);
            SyncLettering();
            RedrawRuler();

            var paragraph = Editor.CurrentParagraphFormat;

            var alignment = paragraph.Alignment;
            BtnAlignLeft.IsChecked = alignment == Model.ParagraphAlignment.Left;
            BtnAlignCenter.IsChecked = alignment == Model.ParagraphAlignment.Center;
            BtnAlignRight.IsChecked = alignment == Model.ParagraphAlignment.Right;
            BtnAlignJustify.IsChecked = alignment == Model.ParagraphAlignment.Justify;

            BtnBullets.IsChecked = paragraph.List == Model.ListKind.Bullet;
            BtnNumbers.IsChecked = paragraph.List == Model.ListKind.Number;

            MenuWidowControl.Header = (paragraph.WidowControl ? "✓ " : "  ") + "_Widow/Orphan Control";
            MenuKeepWithNext.Header = (paragraph.KeepWithNext ? "✓ " : "  ") + "Keep with _Next";
            MenuSuppressLines.Header = (paragraph.SuppressLineNumbers ? "\u2713 " : "  ") + "S_uppress Line Numbers";
            MenuKeepTogether.Header = (paragraph.KeepTogether ? "✓ " : "  ") + "Keep Lines _Together";

            // The document's own styles: an adventure has more.
            var names = Editor.Document.Styles.Names;
            if (StyleBox.ItemsSource is not IReadOnlyList<string> shown || !shown.SequenceEqual(names))
                StyleBox.ItemsSource = names;

            var style = Editor.CurrentStyleName;
            if (StyleBox.ItemsSource != null && !Equals(StyleBox.SelectedItem, style))
                StyleBox.SelectedItem = style;

            UpdateTableMenu();
            UpdateAdventureMenu();

            var format = Editor.CurrentFormat;

            if (Array.IndexOf(FontFamilies, format.FontFamily) >= 0)
                FontFamilyBox.SelectedItem = format.FontFamily;

            var sizeText = format.FontSize.ToString("0.##", CultureInfo.InvariantCulture);
            if (Array.IndexOf(FontSizes, sizeText) >= 0)
                FontSizeBox.SelectedItem = sizeText;

            UpdateColorSwatches(format);
        }
        finally
        {
            _syncingToolbar = false;
        }
    }

    private void UpdateCountStatus()
    {
        var words = DocumentStats.Compute(Editor.Text).Words;
        CountText.Text = $"{words:N0} word{(words == 1 ? "" : "s")}";
    }

    private Model.CharacterFormat DefaultCharacterFormat() =>
        Model.CharacterFormat.Default with
        {
            FontFamily = _currentFontFamily,
            FontSize = _baseFontSize,
        };

    // ========================================
    // EDITOR ACCESS (used by the Find/Replace dialog)
    // ========================================

    public string DocumentText => Editor.Text;

    /// <summary>The text Find searches: object characters told apart for ^f, ^e and ^g (Phase 62).</summary>
    public string SearchText => Editor.Document.SearchText();

    public int CaretIndex => Editor.CaretIndex;

    public (int Start, int Length) Selection => Editor.Selection;

    /// <summary>
    /// Selects a range and focuses the editor, so a match found from the
    /// modeless Find dialog is actually visible. The custom editor does render
    /// an unfocused selection, but leaving focus here also means Find Next can
    /// be repeated with F3 straight away.
    /// </summary>
    public void SelectRange(int start, int length)
    {
        Editor.Focus();
        Editor.SelectRange(start, length);
        UpdateCaretStatus();
    }

    /// <summary>Replaces a range, keeping the formatting that was in force there.</summary>
    public void ReplaceRange(int start, int length, string replacement)
    {
        if (start < 0 || start + length > Editor.TextLength) return;

        Editor.SelectRange(start, length);
        Editor.InsertText(replacement);
    }

    /// <summary>
    /// Replace All, as a single undoable edit that leaves the surrounding
    /// formatting intact.
    /// </summary>
    public void ReplaceSpans(IReadOnlyList<TextReplacement> replacements) => Editor.ReplaceSpans(replacements);

    /// <summary>Replace All with the footnotes and endnotes too, one undo step (Phase 62.3).</summary>
    public void ReplaceSpans(IReadOnlyList<TextReplacement> replacements, Func<Model.NoteContent, Model.NoteContent?> notes) => Editor.ReplaceSpans(replacements, notes);

    /// <summary>The notes Find goes through, and the paragraphs they are numbered in.</summary>
    public IReadOnlyList<(int Offset, Model.NoteContent Note)> Notes => Editor.Document.Notes().ToList();
    public IReadOnlyList<Model.Paragraph> Paragraphs => Editor.Document.Paragraphs;

    /// <summary>Where the text has a formatting, for Find's Format (Phase 62.2).</summary>
    public IReadOnlyList<(int Start, int Length)> FormatSpans(Model.FindFormat format) => Model.FormatSearch.Spans(Editor.Document, format);

    public void FocusEditor() => Editor.Focus();

    // ========================================
    // KEYBOARD ACCELERATORS
    // ========================================

    /// <summary>
    /// Avalonia's <c>MenuItem.InputGesture</c> only *renders* the accelerator
    /// text — it registers no binding — so every shortcut the menus advertise
    /// has to be dispatched here.
    ///
    /// This runs in the bubble phase, on purpose. The editor's own tunnel
    /// handler (emacs mode) and the TextBox's built-in bindings (Ctrl+A/C/V/X/Z)
    /// both get the key first and mark it handled; only what they ignore
    /// reaches us. That is what keeps Ctrl+F as emacs forward-char while emacs
    /// mode is on, and Find everywhere else.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        // Ctrl+Alt+1/2/3 apply heading styles, as in Word.
        if (ctrl && alt)
        {
            switch (e.Key)
            {
                case Key.D1: ApplyStyle("Heading 1"); break;
                case Key.D2: ApplyStyle("Heading 2"); break;
                case Key.D3: ApplyStyle("Heading 3"); break;
                case Key.F: OnInsertFootnote(this, Empty); break;
                case Key.D: OnInsertEndnote(this, Empty); break;
                case Key.M: OnNewComment(this, Empty); break;
                case Key.V: OnPasteSpecial(this, Empty); break;
                case Key.S: OnToggleSplit(this, Empty); break;
                default: return;
            }
            e.Handled = true;
            return;
        }

        // Alt+Shift and an arrow promotes, demotes or moves the caret's heading, as in Word.
        if (alt && shift && !ctrl && OutlineKey(e.Key))
        {
            e.Handled = true;
            return;
        }

        // Alt+= inserts an equation, as in Word.
        if (alt && !ctrl && e.Key is Key.OemPlus)
        {
            OnInsertEquation(this, Empty);
            e.Handled = true;
            return;
        }

        // Alt+Shift+D and Alt+Shift+T put in a date field and a time field, as in Word.
        if (alt && shift && !ctrl && e.Key is Key.D or Key.T)
        {
            var field = e.Key == Key.D ? new Model.DateFieldContent(Model.DateFieldKind.Date, "M/d/yyyy") : new Model.DateFieldContent(Model.DateFieldKind.Time, "h:mm am/pm");
            Editor.InsertDate(field, asField: true);
            SetStatus($"{(e.Key == Key.D ? "Date" : "Time")} field: {Editor.DateShown(field)}");
            e.Handled = true;
            return;
        }

        // Alt+Shift+X marks an index entry, as in Word.
        if (alt && shift && !ctrl && e.Key is Key.X)
        {
            OnMarkIndexEntry(this, Empty);
            e.Handled = true;
            return;
        }

        // Alt+X turns a code into its character and back, as in Word.
        if (alt && !ctrl && !shift && e.Key is Key.X)
        {
            ConvertCodeAtCaret();
            e.Handled = true;
            return;
        }

        if (!ctrl || alt) return;

        // Ctrl+Tab and Ctrl+Shift+Tab step through the documents, as in a browser.
        if (e.Key == Key.Tab)
        {
            CycleTab(shift ? -1 : +1);
            e.Handled = true;
            return;
        }

        if (shift)
        {
            switch (e.Key)
            {
                case Key.S: _ = SaveAsAsync(); break;
                case Key.M: OnOutdent(this, Empty); break;
                case Key.N: ApplyStyle("Normal"); break;
                case Key.E: OnToggleTrackChanges(this, Empty); break;
                case Key.L: Editor.ToggleListKind(Model.ListKind.Bullet); SyncToolbarToCaret(); break;
                case Key.C: OnCopyFormatting(this, Empty); break;
                case Key.V: OnPasteFormatting(this, Empty); break;

                // Word's lettering keys.
                case Key.OemPlus: OnSuperscript(this, Empty); break;
                case Key.K: OnSmallCaps(this, Empty); break;
                case Key.A: OnAllCaps(this, Empty); break;
                case Key.D: OnDoubleUnderline(this, Empty); break;
                case Key.D8: OnToggleMarks(this, Empty); break;   // Word's Ctrl+*
                case Key.H: OnHidden(this, Empty); break;
                case Key.OemMinus: InsertHyphen(DocumentEditor.NonBreakingHyphen); break;   // Word's Ctrl+Shift+- (Phase 55)
                default: return;
            }
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.N: OnNew(this, Empty); break;
            case Key.O: OnOpen(this, Empty); break;
            case Key.W: _ = CloseTabAsync(_tab); break;     // emacs keeps C-w: its handler sees it first
            case Key.S: _ = SaveAsync(); break;
            case Key.P: OnPrint(this, Empty); break;
            case Key.F: ShowFindReplace(focusReplace: false); break;
            case Key.H: ShowFindReplace(focusReplace: true); break;
            case Key.G: OnGoTo(this, Empty); break;
            case Key.K: OnInsertHyperlink(this, Empty); break;
            case Key.B: OnBold(this, Empty); break;
            case Key.I: OnItalic(this, Empty); break;
            case Key.U: OnUnderline(this, Empty); break;

            case Key.L: OnAlignLeft(this, Empty); break;
            case Key.E: OnAlignCenter(this, Empty); break;
            case Key.R: OnAlignRight(this, Empty); break;
            case Key.J: OnAlignJustify(this, Empty); break;
            case Key.M: OnIndent(this, Empty); break;

            // Ctrl+= is subscript, as in Word; zooming in is the keypad's +.
            case Key.OemPlus: OnSubscript(this, Empty); break;
            case Key.D: OnFontDialog(this, Empty); break;

            case Key.Add:
                OnZoomIn(this, Empty);
                break;

            // Ctrl+- is an optional hyphen, as in Word (Phase 55); zooming out is the keypad's -.
            case Key.OemMinus: InsertHyphen(DocumentEditor.OptionalHyphen); break;

            case Key.Subtract:
                OnZoomOut(this, Empty);
                break;

            case Key.D0:
            case Key.NumPad0:
                OnZoomReset(this, Empty);
                break;

            default: return;
        }

        e.Handled = true;
    }

    private static RoutedEventArgs Empty => new();

    // ========================================
    // RETRO THEMES
    // ========================================

    private void OnThemeModern(object? sender, RoutedEventArgs e) => ApplyTheme("modern");
    private void OnThemeModernDark(object? sender, RoutedEventArgs e) => ApplyTheme("modern-dark");
    private void OnThemeSystem(object? sender, RoutedEventArgs e) => ApplyTheme(ThemeCatalog.MatchSystem);

    /// <summary>The experimental themes: each menu item carries its theme's id.</summary>
    private void OnThemeTagged(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string id }) ApplyTheme(id);
    }
    private void OnThemeDOS(object? sender, RoutedEventArgs e) => ApplyTheme("dos");
    private void OnThemeAmber(object? sender, RoutedEventArgs e) => ApplyTheme("amber");
    private void OnThemeGreen(object? sender, RoutedEventArgs e) => ApplyTheme("green");

    // Built-in Fluent brushes we re-point at the palette, so dropdowns, combo
    // boxes and scrollbars match the chrome instead of staying default gray.
    private static readonly string[] FluentPopupBg =
    {
        "MenuFlyoutPresenterBackground", "ComboBoxDropDownBackground",
        "FlyoutPresenterBackground", "ComboBoxDropdownBackground",
    };

    private static readonly string[] FluentPopupFg =
    {
        "MenuFlyoutItemForeground", "MenuFlyoutSubItemForeground",
        "ComboBoxItemForeground", "ComboBoxDropDownForeground",
    };

    private static readonly string[] FluentHighlightBg =
    {
        "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed",
        "MenuFlyoutSubItemBackgroundPointerOver", "MenuFlyoutSubItemBackgroundPressed",
        "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundPressed",
        "ComboBoxItemBackgroundSelected", "ComboBoxItemBackgroundSelectedPointerOver",
    };

    private static readonly string[] FluentHighlightFg =
    {
        "MenuFlyoutItemForegroundPointerOver", "MenuFlyoutItemForegroundPressed",
        "MenuFlyoutSubItemForegroundPointerOver", "MenuFlyoutSubItemForegroundPressed",
        "ComboBoxItemForegroundPointerOver", "ComboBoxItemForegroundSelected",
    };

    private static readonly string[] FluentChromeBg =
    {
        "ComboBoxBackground", "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed",
        "ScrollBarBackground", "ScrollBarTrackFill", "ScrollBarButtonBackground",
    };

    private static readonly string[] FluentChromeFg =
    {
        "ComboBoxForeground", "ComboBoxForegroundPointerOver", "ComboBoxForegroundPressed",
        "ScrollBarForeground", "ScrollBarButtonArrowForeground",
        "ScrollBarThumbFill", "ScrollBarThumbFillPointerOver", "ScrollBarThumbFillPressed",
    };

    private static readonly string[] FluentBorders =
    {
        "MenuFlyoutPresenterBorderBrush", "ComboBoxBorderBrush",
        "ComboBoxDropDownBorderBrush", "FlyoutBorderThemeBrush",
    };

    private static readonly string[] FluentSeparators =
    {
        "MenuFlyoutSeparatorBackground", "MenuFlyoutSeparatorThemeBackground",
    };

    private static readonly string[] FluentDimText =
    {
        "MenuFlyoutItemKeyboardAcceleratorTextForeground",
        "MenuFlyoutItemKeyboardAcceleratorTextForegroundPointerOver",
        "MenuFlyoutItemKeyboardAcceleratorTextForegroundPressed",
    };

    // Dialog controls. The toolbar and title bar set Background/Foreground
    // explicitly in their own styles, so these defaults only reach the dialogs.
    private static readonly string[] FluentButtonBg =
    {
        "ButtonBackground", "ButtonBackgroundPointerOver",
    };

    private static readonly string[] FluentButtonFg =
    {
        "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed",
    };

    private static readonly string[] FluentFieldBg =
    {
        "TextControlBackground", "TextControlBackgroundPointerOver",
        "TextControlBackgroundFocused",
    };

    private static readonly string[] FluentFieldFg =
    {
        "TextControlForeground", "TextControlForegroundPointerOver",
        "TextControlForegroundFocused", "TextControlPlaceholderForeground",
    };

    private static readonly string[] FluentCheckFill =
    {
        "CheckBoxCheckBackgroundFillChecked",
        "CheckBoxCheckBackgroundFillCheckedPointerOver",
        "CheckBoxCheckBackgroundFillCheckedPressed",
    };

    private static readonly string[] FluentCheckGlyph =
    {
        "CheckBoxCheckGlyphForegroundChecked",
        "CheckBoxCheckGlyphForegroundCheckedPointerOver",
        "CheckBoxCheckGlyphForegroundCheckedPressed",
    };

    private static readonly string[] FluentCheckText =
    {
        "CheckBoxForegroundUnchecked", "CheckBoxForegroundUncheckedPointerOver",
        "CheckBoxForegroundChecked", "CheckBoxForegroundCheckedPointerOver",
    };

    /// <summary>
    /// What the user chose: a theme's id, or Match Windows. <see cref="_currentTheme"/>
    /// is the palette that choice stands for now.
    /// </summary>
    private string _themeChoice = "modern";

    /// <summary>On Modern Dark, the page shown white, as it prints.</summary>
    private bool _whitePage;

    private bool _followingSystem;

    /// <summary>The palette the chrome is drawn in.</summary>
    private ThemePalette CurrentPalette => ThemeCatalog.Get(_currentTheme);

    /// <summary>The palette the page is drawn in: the chrome's, or a white page under a dark chrome.</summary>
    private ThemePalette PagePalette => _whitePage ? ThemeCatalog.WithWhitePage(CurrentPalette) : CurrentPalette;

    private static bool SystemIsDark() =>
        Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Dark;

    private void OnToggleWhitePage(object? sender, RoutedEventArgs e)
    {
        _whitePage = !_whitePage;
        ApplyTheme(_themeChoice, announce: false);
        SetStatus(_whitePage ? "Dark mode: white page" : "Dark mode: dark page");
    }

    /// <summary>Match Windows switches as Windows does, while the app is open.</summary>
    private void FollowSystemTheme()
    {
        if (_followingSystem || Application.Current?.PlatformSettings is not { } settings) return;
        _followingSystem = true;
        settings.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (_themeChoice == ThemeCatalog.MatchSystem) ApplyTheme(ThemeCatalog.MatchSystem, announce: false);
        });
    }

    private void ApplyTheme(string choice, bool announce = true)
    {
        _themeChoice = choice == ThemeCatalog.MatchSystem || ThemeCatalog.All.ContainsKey(choice) ? choice : "modern";
        var p = ThemeCatalog.Resolve(_themeChoice, SystemIsDark());
        _currentTheme = p.Id;
        if (_themeChoice == ThemeCatalog.MatchSystem) FollowSystemTheme();

        // The page may be white under a dark chrome; everything on the page follows it.
        var page = PagePalette;

        // Menu indicators: the choice, not the palette it stands for.
        string Mark(string id, string label) => (_themeChoice == id ? "\u25CF " : "  ") + label;
        MenuThemeModern.Header = Mark("modern", "_Modern");
        MenuThemeModernDark.Header = Mark("modern-dark", "Modern Dar_k");
        MenuThemeSystem.Header = Mark(ThemeCatalog.MatchSystem, "Match _Windows");
        MenuThemeDOS.Header = Mark("dos", "_DOS Blue");
        MenuThemeAmber.Header = Mark("amber", "_Amber Phosphor");
        MenuThemeGreen.Header = Mark("green", "_Green Phosphor");
        MenuThemeMac.Header = Mark("mac", "_Classic Mac");
        MenuThemeNext.Header = Mark("next", "_NeXT Greyscale");
        MenuThemeAtari.Header = Mark("atari", "Atari _ST");
        MenuThemeAmiga.Header = Mark("amiga", "A_miga Workbench");
        MenuThemeExperimental.Header = (p.Experimental ? "● " : "  ") + "_Experimental (Beta)";
        MenuWhitePage.Header = (_whitePage ? "\u2713 " : "  ") + "White _Page in Dark Mode";
        MenuWhitePage.IsEnabled = p.Colours == TextMode.DisplayColours.Dark;

        // Text mode draws in the theme's sixteen colours, or its monochrome monitor.
        Editor.TextPalette = p.Text;
        RedrawTextScreen();

        // ---- our own chrome brushes (consumed by MainWindow.axaml) ----
        SetBrush("SwChromeBackground", p.ChromeBg);
        SetBrush("SwChromeForeground", p.ChromeFg);
        SetBrush("SwChromeBorder", p.ChromeBorder);
        SetBrush("SwChromeHover", p.ChromeHover);
        SetBrush("SwSeparator", p.Separator);
        SetBrush("SwAccent", p.Accent);
        SetBrush("SwAccentForeground", p.AccentFg);
        SetBrush("SwTitleBackground", p.TitleBg);
        SetBrush("SwTitleForeground", p.TitleFg);
        SetBrush("SwPopupBackground", p.PopupBg);
        SetBrush("SwPopupForeground", p.PopupFg);
        SetBrush("SwStatusForeground", p.StatusFg);
        SetBrush("SwStatusDim", p.StatusDim);
        SetBrush("SwEditorBackground", p.EditorBg);
        SetBrush("SwEditorForeground", p.EditorFg);
        AppResources["SwChromeFontFamily"] = new FontFamily(p.ChromeFont);

        // ---- pull the built-in Fluent controls into the same palette ----
        // Set on the Application so dialog windows inherit it too.
        Application.Current!.RequestedThemeVariant =
            p.Dark ? ThemeVariant.Dark : ThemeVariant.Light;

        SetBrushes(FluentPopupBg, p.PopupBg);
        SetBrushes(FluentPopupFg, p.PopupFg);
        SetBrushes(FluentHighlightBg, p.Accent);
        SetBrushes(FluentHighlightFg, p.AccentFg);
        SetBrushes(FluentChromeBg, p.ChromeBg);
        SetBrushes(FluentChromeFg, p.ChromeFg);
        SetBrushes(FluentBorders, p.ChromeBorder);
        SetBrushes(FluentSeparators, p.Separator);
        SetBrushes(FluentDimText, p.StatusDim);
        SetBrushes(FluentButtonBg, p.ChromeBg);
        SetBrushes(FluentButtonFg, p.ChromeFg);
        SetBrushes(FluentFieldBg, p.EditorBg);
        SetBrushes(FluentFieldFg, p.EditorFg);
        SetBrushes(FluentCheckFill, p.Accent);
        SetBrushes(FluentCheckGlyph, p.AccentFg);
        SetBrushes(FluentCheckText, p.ChromeFg);
        SetColor("SystemAccentColor", p.Accent);
        SetColor("TextControlSelectionHighlightColor", p.Accent);

        // ---- editor: the page's palette ----
        Editor.Background = MakeBrush(page.EditorBg);
        Editor.Foreground = MakeBrush(page.EditorFg);
        Editor.CaretBrush = MakeBrush(page.EditorCaret);
        Editor.SelectionBrush = MakeBrush(page.Accent);
        Editor.SelectionForeground = MakeBrush(page.AccentFg);
        Editor.PageBackground = MakeBrush(page.EditorBg);
        Editor.DeskBackground = MakeBrush(page.Desk);
        Editor.PageBorder = MakeBrush(page.PageBorder);
        Editor.MarginGuide = MakeBrush(page.MarginGuide);
        Editor.SpellErrorBrush = MakeBrush(page.SpellError);

        EditorScroller.Background = MakeBrush(
            Editor.ViewMode == EditorViewMode.Page ? page.Desk : page.EditorBg);

        // The theme no longer sets the editor's font: fonts now belong to the
        // document's runs, so changing palette must not silently restyle text
        // the user chose. Runs that left Foreground empty still follow the
        // palette, which is what keeps unstyled text readable on every theme.

        // What the screen can show, for the graphical views; text mode has its
        // own palette. The pickers are rebuilt for the new screen's colours.
        Editor.ScreenColours = page.ScreenColours;
        Editor.DisplayColours = page.Colours;
        Editor.Phosphor = page.EditorFg;
        _textColorPicker = null;
        _highlightPicker = null;
        SyncPanes(_tab);

        ApplyCrt();

        if (announce) SetStatus(_themeChoice == ThemeCatalog.MatchSystem ? $"Theme: Match Windows ({p.Label})" : $"Theme: {p.Label}");
    }

    private static SolidColorBrush MakeBrush(string hex) => new SolidColorBrush(Color.Parse(hex));

    /// <summary>
    /// Theme brushes live at application scope so every window — the main one
    /// and each dialog — resolves the same DynamicResources.
    /// </summary>
    private static IResourceDictionary AppResources => Application.Current!.Resources;

    private void SetBrush(string key, string hex) => AppResources[key] = MakeBrush(hex);

    private void SetColor(string key, string hex) => AppResources[key] = Color.Parse(hex);

    private void SetBrushes(string[] keys, string hex)
    {
        var brush = MakeBrush(hex);
        foreach (var key in keys) AppResources[key] = brush;
    }

    // ========================================
    // WINDOW CHROME (custom title bar)
    // ========================================

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.ClickCount == 1 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e) => ToggleMaximize();

    private void OnMinimizeWindow(object? sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void OnMaximizeWindow(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void OnCloseWindow(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize()
        => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    /// <summary>Keeps the maximize glyph and the maximized inset in sync.</summary>
    private void UpdateWindowChrome()
    {
        var maximized = WindowState == WindowState.Maximized;
        BtnMaximize.Content = maximized ? "\u2750" : "\u25A1";
        ToolTip.SetTip(BtnMaximize, maximized ? "Restore" : "Maximize");
        Padding = maximized ? OffScreenMargin : new Thickness(0);
    }

    // ========================================
    // OPTIONS
    // ========================================

    // ========================================
    // RECENT FILES
    // ========================================

    private RecentFiles _recent = new();

    private void RememberRecentFile(string? path)
    {
        if (path == null) return;

        _recent.Add(path);
        RebuildRecentFilesMenu();
    }

    /// <summary>
    /// Rebuilds the menu from the list, leaving out files that have since been
    /// moved or deleted rather than offering an entry that cannot open.
    /// </summary>
    private void RebuildRecentFilesMenu()
    {
        var items = new List<Control>();
        var existing = _recent.Existing();

        if (existing.Count == 0)
        {
            items.Add(new MenuItem { Header = "(none)", IsEnabled = false });
        }
        else
        {
            for (var i = 0; i < existing.Count; i++)
            {
                var path = existing[i];

                var item = new MenuItem
                {
                    // 1-9 then 0, matching the usual accelerator run.
                    Header = $"_{(i < 9 ? i + 1 : 0)}  {RecentFiles.Label(path, existing)}",
                };
                ToolTip.SetTip(item, path);

                item.Click += async (_, _) => await OpenRecentAsync(path);
                items.Add(item);
            }

            items.Add(new Separator());

            var clear = new MenuItem { Header = "_Clear List" };
            clear.Click += (_, _) =>
            {
                _recent.Clear();
                RebuildRecentFilesMenu();
                SetStatus("Recent files cleared");
            };
            items.Add(clear);
        }

        MenuRecentFiles.ItemsSource = items;
    }

    private async Task OpenRecentAsync(string path)
    {
        // A file that has gone since the menu was built drops off the list.
        if (!await OpenPathAsync(path))
        {
            _recent.Remove(path);
            RebuildRecentFilesMenu();
        }
    }

    /// <summary>
    /// Opens a file by its path — from the recent list, or the one Windows
    /// started SharpWriter with. Says why, and returns false, if it cannot.
    /// </summary>
    private async Task<bool> OpenPathAsync(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                await MessageBox.ShowInfoAsync(this, "#Writer",
                    $"“{Path.GetFileName(path)}” could not be found.", path);
                return false;
            }
            if (SwitchToOpen(path)) return true;

            var data = await File.ReadAllBytesAsync(path);
            var document = ReadDocument(data, path);
            if (TemplateStore.IsTemplatePath(path))
            {
                // A template opened starts a new document from it, as in Word.
                StartFromTemplate(Model.Templates.FromTemplate(document), Path.GetFileNameWithoutExtension(path));
                return true;
            }
            PrepareTabForOpening();
            LoadDocument(document, path);

            RememberRecentFile(path);
            SetStatus(WithColumnsHint($"Opened {Path.GetFileName(path)}"));
            return true;
        }
        catch (Exception ex)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer",
                $"Could not open “{Path.GetFileName(path)}”.", ex.Message);
            return false;
        }
    }

    // ========================================
    // GO TO
    // ========================================

    private async void OnGoTo(object? sender, RoutedEventArgs e)
    {
        var document = Editor.Document;
        var currentLine = document.Locate(Editor.CaretIndex).Index + 1;

        var request = await GoToWindow.ShowAsync(
            this, document.LineCount, Editor.PageCount, currentLine);

        if (request == null) return;

        if (request.Target == GoToTarget.Page)
        {
            if (Editor.ViewMode != EditorViewMode.Page)
                SetViewMode(EditorViewMode.Page, announce: false);

            Editor.ScrollToPage(request.Number);
            Editor.Focus();
            SetStatus($"Page {request.Number}");
            return;
        }

        var offset = document.StartOfLine(request.Number);
        Editor.Focus();
        Editor.SelectRange(offset, 0);
        SetStatus($"Line {request.Number}");
    }

    // ========================================
    // AUTOSAVE AND RECOVERY
    // ========================================

    /// <summary>The front document's crash snapshot; each document has its own.</summary>
    private AutosaveStore _autosave => _tab.Autosave;
    private DispatcherTimer _autosaveTimer = null!;

    /// <summary>How often an unsaved document is snapshotted.</summary>
    private static readonly TimeSpan AutosaveInterval = TimeSpan.FromSeconds(30);

    private void SetUpAutosave()
    {
        _autosaveTimer = new DispatcherTimer { Interval = AutosaveInterval };
        _autosaveTimer.Tick += (_, _) => WriteAutosave();
        _autosaveTimer.Start();
    }

    /// <summary>Snapshots each document, but only those with something to lose.</summary>
    private void WriteAutosave()
    {
        foreach (var tab in _tabs)
            if (tab.Modified) tab.Autosave.Write(tab.Editor.Document, tab.FilePath);
    }

    /// <summary>
    /// Offers back anything a previous session left behind. Called once the
    /// window is up, so the prompt has a parent to sit on.
    /// </summary>
    private async Task OfferRecoveryAsync()
    {
        var recoverable = _autosave.FindRecoverable();
        if (recoverable.Count == 0) return;

        var newest = recoverable[0];
        var question = recoverable.Count == 1
            ? $"Recover “{newest.DisplayName}”?"
            : $"Recover {recoverable.Count} unsaved documents?";
        var detail = recoverable.Count == 1 ? "" :
            "\n\nEach opens in a tab of its own: " + string.Join(", ", recoverable.Select(r => $"“{r.DisplayName}”")) + ".";

        var answer = await MessageBox.ShowAsync(
            this, "#Writer",
            question,
            $"SharpWriter closed unexpectedly with unsaved changes from " +
            $"{newest.SavedAt:g}.{detail}",
            ("Recover", MessageBoxResult.Ok, true),
            ("Discard", MessageBoxResult.DontSave, false),
            ("Keep for Later", MessageBoxResult.Cancel, false));

        switch (answer)
        {
            case MessageBoxResult.Ok:
                var recovered = 0;
                foreach (var item in recoverable)
                {
                    try
                    {
                        var document = Model.DocumentFile.Load(item.SnapshotPath, DefaultPageSetup());

                        // Loaded as unsaved work: it keeps the original path so Save
                        // goes back to the right file, but stays marked modified.
                        PrepareTabForOpening();
                        LoadDocument(document, item.OriginalPath);
                        _autosave.Discard(item);

                        _modified = true;
                        UpdateTitle();
                        recovered++;
                    }
                    catch (Exception ex)
                    {
                        await MessageBox.ShowInfoAsync(this, "#Writer",
                            $"Could not recover “{item.DisplayName}”.", ex.Message);
                    }
                }
                if (recovered > 0)
                    SetStatus(recovered == 1 ? $"Recovered {newest.DisplayName} — not yet saved"
                                             : $"Recovered {recovered} documents — not yet saved");
                break;

            case MessageBoxResult.DontSave:
                foreach (var item in recoverable) _autosave.Discard(item);
                SetStatus("Recovered documents discarded");
                break;

            // Keep for Later: left on disk, offered again next launch.
        }
    }

    // ========================================
    // SPELL CHECKING
    // ========================================

    private Spelling.SpellCheckService _spelling = null!;

    /// <summary>
    /// Builds the checker. On Windows it borrows the operating system's
    /// dictionaries, which is why no dictionary ships with the app; elsewhere
    /// the feature reports itself unavailable rather than pretending.
    /// </summary>
    private void SetUpSpellChecking()
    {
        Spelling.ISpellCheckProvider provider = OperatingSystem.IsWindows()
            ? new Spelling.WindowsSpellCheckProvider()
            : Spelling.NullSpellCheckProvider.Instance;

        _spelling = new Spelling.SpellCheckService(provider);
        foreach (var tab in _tabs) foreach (var pane in tab.Editors) pane.SpellChecker = _spelling;
    }

    private void OnToggleSpellCheck(object? sender, RoutedEventArgs e)
    {
        if (!_spelling.IsAvailable)
        {
            SetStatus(OperatingSystem.IsWindows()
                ? "No spelling dictionary is installed for your language"
                : "Spell checking is only wired up on Windows");
            return;
        }

        _spelling.Enabled = !_spelling.Enabled;
        UpdateSpellCheckMenu();
        RefreshSpelling();

        SetStatus(_spelling.Enabled
            ? $"Spell checking on ({_spelling.Language})"
            : "Spell checking off");
    }

    private void UpdateSpellCheckMenu()
    {
        MenuSpellCheck.Header = _spelling.Enabled ? "✓ Check _Spelling" : "  Check _Spelling";
        MenuSpellCheck.IsEnabled = _spelling.IsAvailable;
    }

    /// <summary>
    /// Re-runs the check. Called from the same debounce as the word count, so
    /// typing never waits on a dictionary lookup.
    /// </summary>
    private void RefreshSpelling()
    {
        Editor.SpellErrors = _spelling.Enabled
            ? _spelling.Check(Editor.Document)
            : Array.Empty<Spelling.SpellError>();
    }

    // ========================================
    // KEYBOARD: MODES, FUNCTION KEYS, COMMANDS
    // ========================================

    private void OnKeyboardMode(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } &&
            Enum.TryParse<Keyboard.KeyboardMode>(tag, out var mode))
        {
            SetKeyboardMode(mode);
        }
    }

    /// <summary>Switches keymap. Only one sits over the editor at a time.</summary>
    private void SetKeyboardMode(Keyboard.KeyboardMode mode, bool announce = true)
    {
        _keyboardMode = mode;
        foreach (var tab in _tabs) ApplyKeyboardMode(tab);

        MenuKeysStandard.Header = (mode == Keyboard.KeyboardMode.Standard ? "● " : "  ") + "_Standard";
        MenuKeysEmacs.Header = (mode == Keyboard.KeyboardMode.Emacs ? "● " : "  ") + "_Emacs";
        MenuKeysWordStar.Header = (mode == Keyboard.KeyboardMode.WordStar ? "● " : "  ") + "_WordStar";

        UpdateKeyModeIndicator();
        if (!announce) return;

        SetStatus(mode switch
        {
            Keyboard.KeyboardMode.Emacs =>
                "Emacs keys (C-a C-e C-f C-b C-n C-p C-k C-d C-w C-y M-f M-b M-d). Alt goes to emacs: F10 reaches the menus",
            Keyboard.KeyboardMode.WordStar =>
                "WordStar keys: ^E ^S ^D ^X move, ^K blocks, ^Q quick. F1 lists them all",
            _ => "Standard keys",
        });
    }

    /// <summary>
    /// F1–F10 on whichever layer is held, and the legend kept in step with the
    /// modifiers. Alt+F4 is part of the map, so closing still asks to save.
    /// </summary>
    private void OnFunctionKeyDown(object? sender, KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Key is Key.LeftShift or Key.RightShift;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Key is Key.LeftCtrl or Key.RightCtrl;
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt) || e.Key is Key.LeftAlt or Key.RightAlt;
        FunctionKeys.Layer = Keyboard.FunctionKeyMap.LayerFor(shift, ctrl, alt);

        if (e.Key < Key.F1 || e.Key > Key.F10) return;

        // A text-mode dialog is modal: no command may start underneath it.
        if (TopDialog != null) return;

        var number = e.Key - Key.F1 + 1;

        // F10 belongs to MenuKeyboard, which has its own handler for it;
        // acting here as well would open and close the menu in one keystroke.
        var binding = Keyboard.FunctionKeyMap.Find(number, FunctionKeys.Layer);
        if (binding == null || binding.Command == Keyboard.AppCommand.Menu) return;

        Execute(binding.Command);
        e.Handled = true;
    }

    private void OnModifierKeyUp(object? sender, KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Key is not (Key.LeftShift or Key.RightShift);
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key is not (Key.LeftCtrl or Key.RightCtrl);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key is not (Key.LeftAlt or Key.RightAlt);
        FunctionKeys.Layer = Keyboard.FunctionKeyMap.LayerFor(shift, ctrl, alt);
    }

    private void OnToggleFunctionKeys(object? sender, RoutedEventArgs e)
    {
        var shown = ToggleChrome(FunctionKeyBorder, c => c.Keys, (c, on) => c with { Keys = on });
        MenuFunctionKeys.Header = shown ? "✓ _Function Key Bar" : "  _Function Key Bar";
    }

    /// <summary>
    /// Flips a piece of graphical chrome. In text mode it is put away, so the
    /// remembered setting flips instead, to apply on the way back out — rather
    /// than a toolbar appearing in the middle of a text screen.
    /// </summary>
    private bool ToggleChrome(
        Control chrome,
        Func<(bool Menu, bool Toolbar, bool Status, bool Keys, double Zoom), bool> read,
        Func<(bool Menu, bool Toolbar, bool Status, bool Keys, double Zoom), bool,
             (bool Menu, bool Toolbar, bool Status, bool Keys, double Zoom)> write)
    {
        if (_graphical is { } saved)
        {
            var on = !read(saved);
            _graphical = write(saved, on);
            SetStatus(on ? "Shown when you leave text mode" : "Hidden when you leave text mode");
            return on;
        }

        chrome.IsVisible = !chrome.IsVisible;
        return chrome.IsVisible;
    }

    private void OnKeyboardHelp(object? sender, RoutedEventArgs e) => _ = KeyboardHelpWindow.ShowAsync(this, _keyboardMode);

    private void OnFindNext(object? sender, RoutedEventArgs e) => Execute(Keyboard.AppCommand.FindNext);

    /// <summary>The order F6 steps through views, and Shift+F6 through themes.</summary>
    private static readonly EditorViewMode[] ViewCycle =
        { EditorViewMode.Draft, EditorViewMode.Page, EditorViewMode.Text };
    private static readonly string[] ThemeCycle = { "modern", "modern-dark", "dos", "amber", "green" };

    /// <summary>
    /// Carries out a command from the function-key bar or a keymap. Each one
    /// goes through the same handler its menu item uses, so the two routes
    /// cannot drift apart.
    /// </summary>
    public void Execute(Keyboard.AppCommand command)
    {
        switch (command)
        {
            case Keyboard.AppCommand.Help: OnKeyboardHelp(this, Empty); break;
            case Keyboard.AppCommand.New: OnNew(this, Empty); break;
            case Keyboard.AppCommand.Open: OnOpen(this, Empty); break;
            case Keyboard.AppCommand.Save: _ = SaveAsync(); break;
            case Keyboard.AppCommand.SaveAs: _ = SaveAsAsync(); break;
            case Keyboard.AppCommand.Exit: Close(); break;
            case Keyboard.AppCommand.NextDocument: CycleTab(+1); break;
            case Keyboard.AppCommand.PreviousDocument: CycleTab(-1); break;
            case Keyboard.AppCommand.CloseDocument: _ = CloseTabAsync(_tab); break;

            case Keyboard.AppCommand.Find: ShowFindReplace(focusReplace: false); break;
            case Keyboard.AppCommand.Replace: ShowFindReplace(focusReplace: true); break;
            case Keyboard.AppCommand.FindNext:
            case Keyboard.AppCommand.FindPrevious:
                // On the text screen F3 repeats the last search with no
                // dialog up, saying on the status line what it found.
                if (InTextScreen && _textFind is { Term.Length: > 0 } search)
                {
                    SetStatus(command == Keyboard.AppCommand.FindPrevious ? search.FindPrevious() : search.FindNext());
                }
                else if (_findWindow == null) ShowFindReplace(focusReplace: false);
                else _findWindow.TriggerFind(backwards: command == Keyboard.AppCommand.FindPrevious);
                break;
            case Keyboard.AppCommand.GoTo: OnGoTo(this, Empty); break;

            case Keyboard.AppCommand.PageSetup: OnPageSetup(this, Empty); break;
            case Keyboard.AppCommand.HeaderFooter: OnHeaderFooter(this, Empty); break;
            case Keyboard.AppCommand.PrintPreview: OnPrintPreview(this, Empty); break;
            case Keyboard.AppCommand.Print: OnPrint(this, Empty); break;

            case Keyboard.AppCommand.CycleView:
            {
                var next = ViewCycle[(Array.IndexOf(ViewCycle, Editor.ViewMode) + 1) % ViewCycle.Length];
                SetViewMode(next);
                break;
            }
            case Keyboard.AppCommand.CycleTheme:
                ApplyTheme(ThemeCycle[(Array.IndexOf(ThemeCycle, _currentTheme) + 1) % ThemeCycle.Length]);
                break;
            case Keyboard.AppCommand.CycleKeyboard:
                SetKeyboardMode((Keyboard.KeyboardMode)(((int)_keyboardMode + 1) % 3));
                break;
            case Keyboard.AppCommand.ToggleToolbar: OnToggleToolbar(this, Empty); break;
            case Keyboard.AppCommand.ZoomReset: OnZoomReset(this, Empty); break;
            case Keyboard.AppCommand.FitPage: OnFitPage(this, Empty); break;
            case Keyboard.AppCommand.FitWidth: OnFitWidth(this, Empty); break;

            case Keyboard.AppCommand.ToggleSpelling: OnToggleSpellCheck(this, Empty); break;
            case Keyboard.AppCommand.Thesaurus: OnThesaurus(this, Empty); break;
            case Keyboard.AppCommand.WordCount: OnWordCount(this, Empty); break;

            case Keyboard.AppCommand.InsertTable: OnInsertTable(this, Empty); break;
            case Keyboard.AppCommand.InsertPicture: OnInsertImage(this, Empty); break;
            case Keyboard.AppCommand.MergeCells: OnMergeCells(this, Empty); break;
            case Keyboard.AppCommand.SplitCells: OnSplitCells(this, Empty); break;

            case Keyboard.AppCommand.Menu:
                if (InTextScreen)
                {
                    if (_textMenu.Active) _textMenu.Close(); else _textMenu.ActivateBar();
                }
                else
                {
                    _menuKeyboard.Toggle();
                }
                break;

            case Keyboard.AppCommand.Bold: OnBold(this, Empty); break;
            case Keyboard.AppCommand.Italic: OnItalic(this, Empty); break;
            case Keyboard.AppCommand.Underline: OnUnderline(this, Empty); break;
            case Keyboard.AppCommand.Strikethrough: OnStrikethrough(this, Empty); break;
            case Keyboard.AppCommand.AlignCenter: OnAlignCenter(this, Empty); break;
            case Keyboard.AppCommand.ToggleJustify:
                if (Editor.CurrentParagraphFormat.Alignment == Model.ParagraphAlignment.Justify)
                    OnAlignLeft(this, Empty);
                else
                    OnAlignJustify(this, Empty);
                break;
        }
    }

    // ========================================
    // FILE OPERATIONS
    // ========================================

    private string DocumentName => _tab.Name;

    /// <summary>
    /// Replaces the whole document and leaves it marked clean.
    ///
    /// Avalonia raises TextChanged *after* the assigning method returns, so
    /// clearing <c>_modified</c> inline is not enough — the event lands
    /// afterwards and marks a freshly opened or brand-new document dirty. The
    /// guard flag is lowered on the dispatcher, once that event has been
    /// delivered.
    /// </summary>
    private void LoadDocument(string text, string? path)
        => LoadDocument(TextDocumentFrom(text), path);

    private void LoadDocument(Model.TextDocument document, string? path)
    {
        var tab = _tab;
        tab.Loading = true;

        Editor.Document = document;
        _currentFilePath = path;
        _formatConfirmed = false;
        _modified = false;

        UpdateTitle();
        UpdateCaretStatus();
        UpdateCountStatus();
        RefreshNavigation();
        ShowCommentsIfAny();

        Dispatcher.UIThread.Post(
            () => tab.Loading = false,
            DispatcherPriority.Background);
    }

    /// <summary>An empty document in the saved font, for a new tab or a new window.</summary>
    private Model.TextDocument NewDocument()
    {
        // The styles are in the chosen font too, so Normal text typed after a
        // heading is in it, not in the style sheet's own default.
        var document = new Model.TextDocument(new[] { new Model.Paragraph("", DefaultCharacterFormat()) })
        {
            Styles = Model.StyleSheet.CreateDefault(DefaultCharacterFormat()),
        };
        document.PageSetup = DefaultPageSetup();
        return document;
    }

    /// <summary>
    /// Gate in front of anything that discards the buffer. Returns false when
    /// the user backs out, or when the save they asked for did not happen.
    /// </summary>
    private async Task<bool> ConfirmDiscardChangesAsync()
    {
        if (!_modified) return true;

        var answer = await MessageBox.ShowUnsavedAsync(this, DocumentName);
        return answer switch
        {
            MessageBoxResult.Save => await SaveAsync(),
            MessageBoxResult.DontSave => true,
            _ => false,
        };
    }

    /// <summary>A new document, in a tab of its own.</summary>
    private void OnNew(object? sender, RoutedEventArgs e)
    {
        var tab = new DocumentTab();
        AddTab(tab, copyViewFrom: _tab);
        SwitchTo(tab);
        LoadDocument(NewDocument(), null);
        SetStatus($"New document: {tab.Name}");
    }

    private async void OnOpen(object? sender, RoutedEventArgs e)
    {
        var files = await OpenFilesAsync(new FilePickerOpenOptions
        {
            Title = "Open File",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("#Writer Documents") { Patterns = new[] { "*.swdoc" } },
                new FilePickerFileType("Word and RTF Documents") { Patterns = new[] { "*.docx", "*.rtf" } },
                new FilePickerFileType("OpenDocument Text") { Patterns = new[] { "*.odt" } },
                new FilePickerFileType("LaTeX Documents") { Patterns = new[] { "*.tex", "*.ltx" } },
                new FilePickerFileType("Markdown") { Patterns = new[] { "*.md", "*.markdown" } },
                new FilePickerFileType("Templates") { Patterns = new[] { "*.swdot", "*.dotx" } },
                new FilePickerFileType("Web Pages") { Patterns = new[] { "*.html", "*.htm" } },
                new FilePickerFileType("Text Files") { Patterns = new[] { "*.txt" } },
                new FilePickerFileType("All Files") { Patterns = new[] { "*.*" } },
            }
        });

        if (files.Count == 0) return;

        var file = files[0];
        var localPath = file.TryGetLocalPath();
        if (localPath != null && SwitchToOpen(localPath)) return;

        byte[] data;
        try
        {
            await using var stream = await file.OpenReadAsync();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            data = buffer.ToArray();
        }
        catch (Exception ex)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer",
                $"Could not open “{file.Name}”.", ex.Message);
            return;
        }

        Model.TextDocument document;
        try
        {
            document = ReadDocument(data, localPath ?? file.Name);
        }
        catch (Exception ex)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer",
                $"“{file.Name}” could not be read.", ex.Message);
            return;
        }

        if (TemplateStore.IsTemplatePath(file.Name))
        {
            // A template opened starts a new document from it, as in Word.
            StartFromTemplate(Model.Templates.FromTemplate(document), Path.GetFileNameWithoutExtension(file.Name));
            return;
        }

        PrepareTabForOpening();
        LoadDocument(document, localPath);
        RememberRecentFile(localPath);
        SetStatus(WithColumnsHint($"Opened {file.Name}"));
    }

    private async void OnSave(object? sender, RoutedEventArgs e) => await SaveAsync();

    private async void OnSaveAs(object? sender, RoutedEventArgs e) => await SaveAsAsync();

    /// <summary>Saves to the current path, in its own format, falling back to Save As. True if written.</summary>
    private async Task<bool> SaveAsync()
    {
        if (_currentFilePath == null) return await SaveAsAsync();

        switch (await ConfirmFormatAsync(_currentFilePath))
        {
            case false: return false;
            case null: return await SaveAsAsync(native: true);
        }

        try
        {
            await WriteDocumentAsync(_currentFilePath);
            _modified = false;
            UpdateTitle();

            // The document is safe on disk, so the crash snapshot is redundant.
            _autosave.Clear();
            RememberRecentFile(_currentFilePath);

            SetStatus($"Saved {DocumentName}");
            return true;
        }
        catch (Exception ex)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer",
                $"Could not save “{DocumentName}”.", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// False when the picker is cancelled or the write fails. With
    /// <paramref name="native"/>, the name offered is the current one as a
    /// #Writer document — the way out of saving back to a lossy format.
    /// </summary>
    private async Task<bool> SaveAsAsync(bool native = false)
    {
        var file = await SaveFileAsync(new FilePickerSaveOptions
        {
            Title = "Save File",
            SuggestedFileName = native && _currentFilePath != null
                ? Path.GetFileNameWithoutExtension(_currentFilePath) + "." + Model.DocumentFile.Extension
                : DocumentName,
            DefaultExtension = Model.DocumentFile.Extension,
            FileTypeChoices = new[]
            {
                new FilePickerFileType("#Writer Document (keeps formatting)")
                {
                    Patterns = new[] { "*.swdoc" },
                },
                new FilePickerFileType("Word Document") { Patterns = new[] { "*.docx" } },
                new FilePickerFileType("Rich Text Format") { Patterns = new[] { "*.rtf" } },
                new FilePickerFileType("OpenDocument Text") { Patterns = new[] { "*.odt" } },
                new FilePickerFileType("Markdown") { Patterns = new[] { "*.md" } },
                new FilePickerFileType("Text Files") { Patterns = new[] { "*.txt" } },
                new FilePickerFileType("Web Page") { Patterns = new[] { "*.html", "*.htm" } },
                new FilePickerFileType("All Files") { Patterns = new[] { "*.*" } },
            }
        });

        if (file == null) return false;

        try
        {
            var path = file.TryGetLocalPath();
            if (path != null)
            {
                await WriteDocumentAsync(path);
                _currentFilePath = path;

                // Choosing the format here is the answer the Save prompt would ask for.
                _formatConfirmed = true;
            }
            else
            {
                // Non-local target (a cloud provider, say). Truncate first:
                // an existing longer file would otherwise keep its tail.
                await using var stream = await file.OpenWriteAsync();
                stream.SetLength(0);
                await using var writer = new StreamWriter(stream);
                if (Model.DocumentFile.IsNativePath(file.Name)) RecordVersion();
                await writer.WriteAsync(
                    Model.DocumentFile.IsNativePath(file.Name)
                        ? Model.DocumentFile.Serialize(Editor.Document)
                        : Model.CrossReferences.PlainText(Model.Revisions.Resolved(Editor.Document), Editor.PageOfCrossRef));
                _currentFilePath = null;
            }

            _modified = false;
            UpdateTitle();

            _autosave.Clear();
            RememberRecentFile(_currentFilePath);

            SetStatus($"Saved {file.Name}");
            return true;
        }
        catch (Exception ex)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer",
                $"Could not save “{file.Name}”.", ex.Message);
            return false;
        }
    }

    // ========================================
    // EXPORT OPERATIONS
    // ========================================

    private async void OnExportPDF(object? sender, RoutedEventArgs e)
    {
        var file = await SaveFileAsync(new FilePickerSaveOptions
        {
            Title = "Export as PDF",
            DefaultExtension = "pdf",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("PDF Files") { Patterns = new[] { "*.pdf" } },
            }
        });

        if (file != null)
        {
            try
            {
                var path = file.TryGetLocalPath();
                if (path != null)
                {
                    ExportHelper.ExportToPdf(Editor.Document, path, DocumentName);
                    SetStatus($"PDF exported: {Path.GetFileName(path)}");
                }
            }
            catch (Exception ex)
            {
                SetStatus($"PDF export failed: {ex.Message}");
            }
        }
    }

    private async void OnExportDOCX(object? sender, RoutedEventArgs e)
    {
        var file = await SaveFileAsync(new FilePickerSaveOptions
        {
            Title = "Export as DOCX",
            DefaultExtension = "docx",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Word Documents") { Patterns = new[] { "*.docx" } },
            }
        });

        if (file != null)
        {
            try
            {
                var path = file.TryGetLocalPath();
                if (path != null)
                {
                    ExportHelper.ExportToDocx(Editor.Document, path, DocumentName, Editor.HeadingPageNumbers, Editor.IndexPageNumbers);
                    SetStatus($"DOCX exported: {Path.GetFileName(path)}");
                }
            }
            catch (Exception ex)
            {
                SetStatus($"DOCX export failed: {ex.Message}");
            }
        }
    }

    private async void OnExportLaTeX(object? sender, RoutedEventArgs e)
    {
        var file = await SaveFileAsync(new FilePickerSaveOptions
        {
            Title = "Export as LaTeX",
            DefaultExtension = "tex",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("LaTeX Documents") { Patterns = new[] { "*.tex" } },
            }
        });

        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            // The .tex, and each picture as a file beside it.
            LatexWriter.Export(Editor.Document, path, DocumentName);
            var pictures = Editor.Document.Images().Count(i => i.Image.Data.Length > 0);
            SetStatus(pictures == 0
                ? $"LaTeX exported: {Path.GetFileName(path)}"
                : $"LaTeX exported: {Path.GetFileName(path)}, with {pictures} picture file{(pictures == 1 ? "" : "s")} beside it");
        }
        catch (Exception ex)
        {
            SetStatus($"LaTeX export failed: {ex.Message}");
        }
    }

    private async void OnExportRTF(object? sender, RoutedEventArgs e)
    {
        var file = await SaveFileAsync(new FilePickerSaveOptions
        {
            Title = "Export as RTF",
            DefaultExtension = "rtf",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Rich Text Files") { Patterns = new[] { "*.rtf" } },
            }
        });

        if (file != null)
        {
            try
            {
                var path = file.TryGetLocalPath();
                if (path != null)
                {
                    ExportHelper.ExportToRtf(Editor.Document, path, DocumentName, Editor.HeadingPageNumbers, Editor.IndexPageNumbers);
                    SetStatus($"RTF exported: {Path.GetFileName(path)}");
                }
            }
            catch (Exception ex)
            {
                SetStatus($"RTF export failed: {ex.Message}");
            }
        }
    }

    /// <summary>File > Export as Web Page (Phase 57): the page alone, as Word's "filtered", for a browser or a web site.</summary>
    private async void OnExportHtml(object? sender, RoutedEventArgs e)
    {
        var file = await SaveFileAsync(new FilePickerSaveOptions
        {
            Title = "Export as Web Page",
            SuggestedFileName = Path.GetFileNameWithoutExtension(DocumentName) + ".html",
            DefaultExtension = "html",
            FileTypeChoices = new[] { new FilePickerFileType("Web Page") { Patterns = new[] { "*.html", "*.htm" } } },
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            ExportHelper.ExportToHtml(Editor.Document, path, DocumentName);
            SetStatus($"Web page exported: {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            SetStatus($"Web page export failed: {ex.Message}");
        }
    }

    /// <summary>File > Export as OpenDocument (Phase 56): a .odt, for LibreOffice and the rest.</summary>
    private async void OnExportOdt(object? sender, RoutedEventArgs e)
    {
        var file = await SaveFileAsync(new FilePickerSaveOptions
        {
            Title = "Export as OpenDocument Text",
            SuggestedFileName = Path.GetFileNameWithoutExtension(DocumentName) + ".odt",
            DefaultExtension = "odt",
            FileTypeChoices = new[] { new FilePickerFileType("OpenDocument Text") { Patterns = new[] { "*.odt" } } },
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            ExportHelper.ExportToOdt(Editor.Document, path, DocumentName);
            SetStatus($"OpenDocument exported: {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            SetStatus($"OpenDocument export failed: {ex.Message}");
        }
    }

    private async void OnExportMarkdown(object? sender, RoutedEventArgs e)
    {
        var file = await SaveFileAsync(new FilePickerSaveOptions
        {
            Title = "Export as Markdown",
            SuggestedFileName = Path.GetFileNameWithoutExtension(DocumentName) + ".md",
            DefaultExtension = "md",
            FileTypeChoices = new[] { new FilePickerFileType("Markdown") { Patterns = new[] { "*.md" } } },
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            WriteMarkdown(Editor.Document, path);
            SetStatus($"Markdown exported: {Path.GetFileName(path)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Markdown export failed: {ex.Message}");
        }
    }

    private async void OnPrintPreview(object? sender, RoutedEventArgs e)
    {
        Editor.UpdateDateFields();   // Word updates date fields as it prints (Phase 52)
        var wantsPrint = await PrintPreviewWindow.ShowAsync(
            this, Editor.Document, ThemeCatalog.Get(_currentTheme));

        if (wantsPrint) OnPrint(sender, e);
    }

    private async void OnPrint(object? sender, RoutedEventArgs e)
    {
        Editor.UpdateDateFields();
        // Where printing is not wired up, fall back to handing a PDF to the
        // system viewer rather than pretending the menu item does nothing.
        // Tested directly so the platform-compatibility analyzer sees the guard.
        if (!OperatingSystem.IsWindows())
        {
            PrintViaPdf();
            return;
        }

        var job = await PrintDialogWindow.ShowAsync(this, Editor.PageCount);
        if (job == null) return;

        try
        {
            SetStatus("Printing...");
            var pages = DocumentPrinter.Print(Editor.Document, job);
            SetStatus($"Sent {pages} page{(pages == 1 ? "" : "s")} to {job.PrinterName}");
        }
        catch (Exception ex)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer", "Could not print the document.", ex.Message);
            SetStatus("Print failed");
        }
    }

    /// <summary>Last resort: export a PDF and let the system open it.</summary>
    private void PrintViaPdf()
    {
        try
        {
            var tempPath = Path.Combine(Path.GetTempPath(), $"SharpWriter_Print_{Guid.NewGuid():N}.pdf");
            ExportHelper.ExportToPdf(Editor.Document, tempPath, DocumentName);

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = tempPath,
                UseShellExecute = true,
            });
            SetStatus("Document opened for printing");
        }
        catch (Exception ex)
        {
            SetStatus($"Print failed: {ex.Message}");
        }
    }

    private void OnExit(object? sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Last line of defence for unsaved work. The prompt is async, so the first
    /// close is cancelled and a second one is issued once the user has answered.
    /// </summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);

        if (!_forceClose && _tabs.Any(t => t.Modified))
        {
            e.Cancel = true;

            // Each unsaved document in turn, brought to the front to be asked about.
            foreach (var tab in _tabs.Where(t => t.Modified).ToList())
            {
                SwitchTo(tab);
                if (!await ConfirmDiscardChangesAsync()) return;
            }
            _forceClose = true;
            Close();
            return;
        }

        SavePreferences();

        // A clean exit means there is nothing to recover from.
        _autosaveTimer.Stop();
        foreach (var tab in _tabs) tab.Autosave.Clear();

        _findWindow?.Close();
    }

    // ========================================
    // EDIT OPERATIONS
    // ========================================

    private void OnUndo(object? sender, RoutedEventArgs e) => Editor.PerformUndo();
    private void OnRedo(object? sender, RoutedEventArgs e) => Editor.PerformRedo();
    private async void OnCut(object? sender, RoutedEventArgs e) => await Editor.CutAsync();
    private async void OnCopy(object? sender, RoutedEventArgs e) => await Editor.CopyAsync();
    private async void OnPaste(object? sender, RoutedEventArgs e) => await Editor.PasteAsync();

    /// <summary>Edit ▸ Paste Text Only: the clipboard's text, in the formatting at the caret.</summary>
    private async void OnPasteTextOnly(object? sender, RoutedEventArgs e) => await Editor.PasteAsync(plain: true);

    /// <summary>Edit ▸ Paste Special (Phase 50): the clipboard's forms, as Word lists them, one chosen.</summary>
    private async void OnPasteSpecial(object? sender, RoutedEventArgs e)
    {
        var (source, choices) = await Editor.PasteChoicesAsync();
        if (choices.Count == 0)
        {
            SetStatus("There is nothing on the Clipboard that #Writer can paste");
            return;
        }
        var chosen = await PasteSpecialWindow.ShowAsync(this, source, choices);
        if (chosen == null) return;
        SetStatus(await Editor.PasteAsAsync(chosen.Kind) ? $"Pasted as {chosen.Name}" : $"The Clipboard's {chosen.Name} would not paste");
        Editor.Focus();
    }

    /// <summary>
    /// Copying to other programs as RTF, and pasting theirs, go through the
    /// app's RTF writer and reader, which the editor does not carry itself.
    /// </summary>
    static MainWindow()
    {
        DocumentEditor.RtfWriter = document => ExportHelper.RtfText(document, "Clipboard", closingMark: false);
        DocumentEditor.RtfReader = SharpWriter.Import.ClipboardImport.FromRtf;
    }

    private void OnSelectAll(object? sender, RoutedEventArgs e)
    {
        Editor.Focus();
        Editor.SelectAll();
    }

    private void OnFind(object? sender, RoutedEventArgs e) => ShowFindReplace(focusReplace: false);

    private void OnReplace(object? sender, RoutedEventArgs e) => ShowFindReplace(focusReplace: true);

    /// <summary>
    /// Opens the single Find/Replace dialog, or brings the open one forward.
    /// It is modeless, so the document stays editable while it is up.
    /// </summary>
    private void ShowFindReplace(bool focusReplace)
    {
        if (InTextScreen)
        {
            _ = ShowTextFindAsync(focusReplace);
            return;
        }

        if (_findWindow == null)
        {
            _findWindow = new FindReplaceWindow(this, _prefs, focusReplace);
            _findWindow.Closed += (_, _) => _findWindow = null;
            _findWindow.Show(this);
            return;
        }

        _findWindow.Activate();
        if (focusReplace) _findWindow.FocusReplaceBox();
        else _findWindow.FocusFindBox();
    }

    // ========================================
    // VIEW OPERATIONS
    // ========================================

    private void OnToggleToolbar(object? sender, RoutedEventArgs e)
    {
        var shown = ToggleChrome(ToolbarBorder, c => c.Toolbar, (c, on) => c with { Toolbar = on });
        MenuToolbar.Header = shown ? "✓ _Toolbar" : "  _Toolbar";
    }

    private void OnToggleStatusBar(object? sender, RoutedEventArgs e)
    {
        var shown = ToggleChrome(StatusBarBorder, c => c.Status, (c, on) => c with { Status = on });
        MenuStatusBar.Header = shown ? "✓ _Status Bar" : "  _Status Bar";
    }

    private void SetZoom(double zoom, string? label = null)
    {
        if (InTextScreen)
        {
            // The screen's size is the window's: 80×25 cells, as large as fit.
            SetStatus("Text mode fits the screen to the window");
            return;
        }

        _zoom = Math.Clamp(zoom, 0.25, 5.0);
        Editor.Zoom = _zoom;
        UpdatePageStatus();
        UpdateZoomStatus();
        SetStatus(label ?? $"Zoom: {(int)Math.Round(_zoom * 100)}%");
    }

    private void OnZoomIn(object? sender, RoutedEventArgs e) => SetZoom(_zoom + 0.1);
    private void OnZoomOut(object? sender, RoutedEventArgs e) => SetZoom(_zoom - 0.1);
    private void OnZoomReset(object? sender, RoutedEventArgs e) => SetZoom(1.0);

    private void OnFitWidth(object? sender, RoutedEventArgs e)
    {
        var zoom = Editor.ZoomToFitWidth(EditorScroller.Viewport.Width);
        SetZoom(zoom, $"Fit width ({(int)Math.Round(zoom * 100)}%)");
    }

    private void OnFitPage(object? sender, RoutedEventArgs e)
    {
        if (Editor.ViewMode != EditorViewMode.Page) SetViewMode(EditorViewMode.Page, announce: false);

        var zoom = Editor.ZoomToFitPage(EditorScroller.Viewport.Width, EditorScroller.Viewport.Height);
        SetZoom(zoom, $"Fit page ({(int)Math.Round(zoom * 100)}%)");
    }

    // ========================================
    // VIEW MODE AND PAGE SETUP
    // ========================================

    private void SetViewMode(EditorViewMode mode, bool announce = true)
    {
        // Leaving text mode first, so the graphical zoom is back before the
        // view that uses it is laid out.
        if (mode != EditorViewMode.Text) LeaveTextScreen();
        else if (_tab.IsSplit) RemoveSplit(_tab);   // text mode is one screen

        Editor.ViewMode = mode;
        if (mode == EditorViewMode.Text) EnterTextScreen();

        MenuViewDraft.Header = mode == EditorViewMode.Draft ? "● _Draft" : "  _Draft";
        MenuViewPage.Header = mode == EditorViewMode.Page ? "● _Page Layout" : "  _Page Layout";
        MenuViewText.Header = mode == EditorViewMode.Text ? "● Te_xt Mode" : "  Te_xt Mode";

        // The desk only exists in page view; in draft the scroller should read
        // as the page itself, and in text mode as the screen.
        var palette = PagePalette;
        EditorScroller.Background = MakeBrush(mode switch
        {
            EditorViewMode.Page => palette.Desk,
            EditorViewMode.Text => palette.Text.Background,
            _ => palette.EditorBg,
        });

        UpdatePageStatus();
        if (announce)
        {
            SetStatus(mode switch
            {
                EditorViewMode.Page => "Page layout view",
                EditorViewMode.Text => "Text mode",
                _ => WithColumnsHint("Draft view"),
            });
        }
    }

    /// <summary>
    /// A status message, and when the view is draft and the document has
    /// columns, that it does: draft view runs them as one, as Word's does,
    /// and only Page Layout (and print, and PDF) shows them.
    /// </summary>
    private string WithColumnsHint(string message)
    {
        if (Editor.ViewMode != EditorViewMode.Draft) return message;
        var most = Editor.Document.Sections().Max(s => s.Setup.Columns);
        if (most < 2) return message;
        var count = most == 2 ? "two" : most == 3 ? "three" : most.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $"{message}. It is in {count} columns: draft view runs them as one; View ▸ Page Layout shows them";
    }

    private void OnViewDraft(object? sender, RoutedEventArgs e) => SetViewMode(EditorViewMode.Draft);
    private void OnViewPage(object? sender, RoutedEventArgs e) => SetViewMode(EditorViewMode.Page);
    private void OnViewText(object? sender, RoutedEventArgs e) => SetViewMode(EditorViewMode.Text);

    private void OnToggleMarginGuides(object? sender, RoutedEventArgs e)
    {
        Editor.ShowMarginGuides = !Editor.ShowMarginGuides;
        MenuMarginGuides.Header = Editor.ShowMarginGuides ? "✓ _Margin Guides" : "  _Margin Guides";
    }

    /// <summary>The page new documents start with: the saved preference.</summary>
    private Model.PageSetup DefaultPageSetup() => new Model.PageSetup
    {
        Paper = Model.PaperSize.ByName(_prefs.PaperSize),
        Orientation = string.Equals(_prefs.PageOrientation, "Landscape", StringComparison.OrdinalIgnoreCase)
            ? Model.PageOrientation.Landscape
            : Model.PageOrientation.Portrait,
        MarginTop = _prefs.MarginTop,
        MarginBottom = _prefs.MarginBottom,
        MarginLeft = _prefs.MarginLeft,
        MarginRight = _prefs.MarginRight,
    }.Sanitized();

    private async void OnPageSetup(object? sender, RoutedEventArgs e)
    {
        var sections = Editor.Sections.Count;
        var result = await PageSetupWindow.ShowAsync(this, Editor.PageSetup, sections);
        if (result == null) return;

        var updated = result.Setup;
        Editor.ApplyPageSetup(updated, result.WholeDocument);
        _modified = true;
        UpdateTitle();

        if (result.MakeDefault)
        {
            _prefs.PaperSize = updated.Paper.Name;
            _prefs.PageOrientation = updated.Orientation.ToString();
            _prefs.MarginTop = updated.MarginTop;
            _prefs.MarginBottom = updated.MarginBottom;
            _prefs.MarginLeft = updated.MarginLeft;
            _prefs.MarginRight = updated.MarginRight;
        }

        UpdatePageStatus();
        var scope = sections == 1 ? "" : result.WholeDocument ? " for every section" : $" for section {Editor.CurrentSection.Index + 1}";
        SetStatus($"Page setup: {updated.Paper.Name} {updated.Orientation}{scope}{(result.MakeDefault ? ", and the default for new documents" : "")}");
    }

    private void OnBreak(object? sender, RoutedEventArgs e)
    {
        var column = (sender as MenuItem)?.Tag as string == "Column";
        if (!Editor.CanInsertBreak)
        {
            SetStatus(column ? "A column break cannot go inside a table" : "A page break cannot go inside a table");
            return;
        }

        Editor.InsertBreak(column ? Model.BreakKind.Column : Model.BreakKind.Page);
        Editor.Focus();
        UpdatePageStatus();
        SetStatus(column ? "Column break inserted" : "Page break inserted");
    }

    private void OnSectionBreak(object? sender, RoutedEventArgs e)
    {
        if (!Editor.CanInsertSectionBreak)
        {
            SetStatus("A section break cannot go inside a table");
            return;
        }

        var next = Enum.TryParse<Model.SectionStart>((sender as MenuItem)?.Tag as string, out var start) ? start : Model.SectionStart.NextPage;
        Editor.InsertSectionBreak(next);
        Editor.Focus();
        UpdatePageStatus();
        SetStatus(next switch
        {
            Model.SectionStart.Continuous => "Continuous section break inserted",
            Model.SectionStart.OddPage => "Section break (odd page) inserted",
            Model.SectionStart.EvenPage => "Section break (even page) inserted",
            _ => "Section break (next page) inserted",
        });
    }

    private async void OnHeaderFooter(object? sender, RoutedEventArgs e)
    {
        var section = Editor.CurrentSection;
        var result = await HeaderFooterWindow.ShowAsync(this, section, Editor.Sections.Count);

        if (result == null) return;

        // Different odd and even pages is the document's, as Word's: every section takes it.
        Editor.SetSectionFormat(section.Index, section.Format with
        {
            Header = result.Header,
            Footer = result.Footer,
            HeaderLinked = result.HeaderLinked,
            FooterLinked = result.FooterLinked,
            PageNumberStart = result.PageNumberStart,
            PageNumberFormat = result.PageNumberFormat,
            DifferentFirst = result.DifferentFirst,
            FirstHeader = result.DifferentFirst ? result.FirstHeader : null,
            FirstFooter = result.DifferentFirst ? result.FirstFooter : null,
            EvenHeader = result.OddEven ? result.EvenHeader : section.Format.EvenHeader,
            EvenFooter = result.OddEven ? result.EvenFooter : section.Format.EvenFooter,
        }, result.OddEven);
        _modified = true;
        UpdateTitle();

        var described = result.Header.IsEmpty && result.Footer.IsEmpty
            ? "Header and footer cleared"
            : "Header and footer updated";

        // They only show on the page, so say so rather than appearing to do nothing.
        if (Editor.ViewMode != EditorViewMode.Page && !(result.Header.IsEmpty && result.Footer.IsEmpty))
            described += " — switch to Page Layout to see them";

        SetStatus(described);
    }

    private void UpdatePageStatus()
    {
        var pages = Editor.PageCount;
        var text = Editor.ViewMode == EditorViewMode.Page
            ? $"Page {Editor.CaretPage} of {pages}"
            : $"{pages} page{(pages == 1 ? "" : "s")}";

        // The section only once there is more than one.
        var sections = Editor.Sections.Count;
        if (sections > 1) text += $"  Sec {Editor.CurrentSection.Index + 1}/{sections}";
        PageText.Text = text;
    }

    // ========================================
    // FORMAT OPERATIONS
    // ========================================

    /// <summary>
    /// Toggles a character attribute across the selection. The new value is the
    /// negation of what the whole selection currently agrees on, so a mixed
    /// selection turns the attribute on rather than flipping each run.
    /// </summary>
    private void ToggleCharacterAttribute(
        Func<Model.CharacterFormat, bool> read,
        Func<Model.CharacterFormat, bool, Model.CharacterFormat> write,
        string name)
    {
        var turningOn = !Editor.SelectionHas(read);
        Editor.ApplyCharacterFormat(f => write(f, turningOn));

        SyncToolbarToCaret();
        SetStatus(Editor.HasSelection
            ? $"{name} {(turningOn ? "on" : "off")}"
            : $"{name} {(turningOn ? "on" : "off")} for new text");
    }

    private void OnBold(object? sender, RoutedEventArgs e) =>
        ToggleCharacterAttribute(f => f.Bold, (f, on) => f.WithBold(on), "Bold");

    private void OnItalic(object? sender, RoutedEventArgs e) =>
        ToggleCharacterAttribute(f => f.Italic, (f, on) => f.WithItalic(on), "Italic");

    private void OnUnderline(object? sender, RoutedEventArgs e) =>
        ToggleCharacterAttribute(f => f.Underline, (f, on) => f.WithUnderline(on), "Underline");

    private void OnStrikethrough(object? sender, RoutedEventArgs e) =>
        ToggleCharacterAttribute(f => f.Strikethrough, (f, on) => f.WithStrikethrough(on), "Strikethrough");

    // ---- text colour and highlight ----

    private ColorPickerFlyout? _textColorPicker;
    private ColorPickerFlyout? _highlightPicker;

    /// <summary>
    /// Both pickers hang off their toolbar button, so the Format menu items can
    /// open the same thing rather than duplicating the palette in a dialog.
    /// </summary>
    private void OnTextColorClick(object? sender, RoutedEventArgs e)
    {
        if (InTextScreen)
        {
            _ = ShowTextColourAsync("Text Colour", "_Automatic", Editor.CurrentFormat.Foreground, hex =>
            {
                Editor.ApplyCharacterFormat(f => f with { Foreground = hex ?? "" });
                SetStatus(hex == null ? "Text colour: automatic" : $"Text colour: {ColourName(hex)}");
            });
            return;
        }

        _textColorPicker ??= BuildPicker("Automatic", hex =>
        {
            Editor.ApplyCharacterFormat(f => f with { Foreground = hex ?? "" });
            SetStatus(hex == null ? "Text colour: automatic" : $"Text colour: {hex}");
        });

        _textColorPicker.ShowCurrent(Editor.CurrentFormat.Foreground);
        _textColorPicker.ShowAt(Anchor(BtnTextColor));
    }

    private void OnHighlightClick(object? sender, RoutedEventArgs e)
    {
        if (InTextScreen)
        {
            _ = ShowTextColourAsync("Highlight", "_No Highlight", Editor.CurrentFormat.Highlight, hex =>
            {
                Editor.ApplyCharacterFormat(f => f with { Highlight = hex });
                SetStatus(hex == null ? "Highlight removed" : $"Highlight: {ColourName(hex)}");
            });
            return;
        }

        _highlightPicker ??= BuildPicker("No Highlight", hex =>
        {
            Editor.ApplyCharacterFormat(f => f with { Highlight = hex });
            SetStatus(hex == null ? "Highlight removed" : $"Highlight: {hex}");
        });

        _highlightPicker.ShowCurrent(Editor.CurrentFormat.Highlight);
        _highlightPicker.ShowAt(Anchor(BtnHighlight));
    }

    /// <summary>
    /// Where to hang a picker. Normally its toolbar button — but the toolbar can
    /// be switched off from the View menu, and a flyout anchored to a hidden
    /// control has nowhere to appear, so it falls back to the editor.
    /// </summary>
    private Control Anchor(Control button) =>
        ToolbarBorder.IsVisible ? button : Editor;

    private ColorPickerFlyout BuildPicker(string clearLabel, Action<string?> apply)
    {
        var picker = PickerFor(clearLabel);
        picker.Selected += hex =>
        {
            apply(hex);

            // The formatting moved, so the swatch bars and the toggles both
            // need re-reading from the caret.
            SyncToolbarToCaret();
            Editor.Focus();
        };

        return picker;
    }

    /// <summary>A colour picker of the colours this screen can show, doing nothing yet when one is picked.</summary>
    private ColorPickerFlyout PickerFor(string clearLabel)
    {
        // A CGA screen is offered what it can show: the sixteen, eight to a row.
        // A few-colour machine is offered just its own.
        var palette = PagePalette;
        var picker = palette.Colours == TextMode.DisplayColours.Cga
            ? new ColorPickerFlyout(clearLabel, TextMode.TextModePalette.Cga, 8)
            : palette.Colours == TextMode.DisplayColours.Limited && palette.ScreenColours is { } screen
                ? new ColorPickerFlyout(clearLabel, screen, screen.Count)
                : new ColorPickerFlyout(clearLabel);
        return picker;
    }

    /// <summary>
    /// Paints the bars under the two picker glyphs. An automatic foreground
    /// follows the theme, and no highlight shows as a hollow bar rather than a
    /// white one — white is a highlight a user can actually pick.
    /// </summary>
    private void UpdateColorSwatches(Model.CharacterFormat format)
    {
        TextColorBar.Background = ColorPalette.Normalize(format.Foreground) is { } foreground
            ? new SolidColorBrush(Color.Parse(foreground))
            : this.FindResource("SwEditorForeground") as IBrush ?? Brushes.Black;

        var highlight = ColorPalette.Normalize(format.Highlight);
        HighlightBar.Background = highlight != null
            ? new SolidColorBrush(Color.Parse(highlight))
            : Brushes.Transparent;
        HighlightBar.BorderBrush = this.FindResource("SwChromeBorder") as IBrush;
        HighlightBar.BorderThickness = new Thickness(highlight != null ? 0 : 1);
    }

    private void OnFontFamilyChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingToolbar) return;
        if (FontFamilyBox.SelectedItem is not string family) return;

        _currentFontFamily = family;
        Editor.ApplyCharacterFormat(f => f with { FontFamily = family });
        SetStatus($"Font: {family}");
    }

    private void OnFontSizeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingToolbar) return;
        if (FontSizeBox.SelectedItem is not string sizeText) return;
        if (!double.TryParse(sizeText, NumberStyles.Float, CultureInfo.InvariantCulture, out var size)) return;

        _baseFontSize = size;
        Editor.ApplyCharacterFormat(f => f with { FontSize = size });
        SetStatus($"Size: {sizeText}pt");
    }

    // ---- paragraph formatting ----

    private void SetAlignment(Model.ParagraphAlignment alignment)
    {
        Editor.ApplyParagraphFormat(f => f with { Alignment = alignment });
        SyncToolbarToCaret();
        SetStatus($"Alignment: {alignment}");
    }

    // ---- lists ----

    private void OnBulletList(object? sender, RoutedEventArgs e) => ToggleList(Model.ListKind.Bullet);
    private void OnNumberList(object? sender, RoutedEventArgs e) => ToggleList(Model.ListKind.Number);

    private void ToggleList(Model.ListKind kind)
    {
        Editor.ToggleListKind(kind);
        SyncToolbarToCaret();

        var now = Editor.CurrentParagraphFormat.List;
        SetStatus(now == Model.ListKind.None
            ? "List removed"
            : $"{(now == Model.ListKind.Bullet ? "Bulleted" : "Numbered")} list");
    }

    // ---- images ----

    /// <summary>Formats the storage layer can decode; the picker offers these.</summary>
    private static readonly string[] ImagePatterns =
        { "*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.webp" };

    /// <summary>
    /// Insert > Equation (Alt+=): a new equation at the caret, or, with one
    /// selected, that one to edit.
    /// </summary>
    private async void OnInsertEquation(object? sender, RoutedEventArgs e)
    {
        if (Editor.Selection.Length == 1 && Editor.CurrentEquation != null)
        {
            OnEditEquation(sender, e);
            return;
        }

        var equation = await EquationWindow.ShowAsync(this);
        if (equation == null) return;

        Editor.InsertEquation(equation);
        Editor.Focus();
        SetStatus(equation.Display ? "Display equation inserted" : "Equation inserted");
    }

    /// <summary>Edits the equation at the caret: double-click, or Insert > Equation with one selected.</summary>
    private async void OnEditEquation(object? sender, RoutedEventArgs e)
    {
        if (Editor.CurrentEquation is not { } current) return;

        var edited = await EquationWindow.ShowAsync(this, current);
        if (edited == null || edited == current) return;

        // Changing to or from display style moves it to its own line or back,
        // so that is a fresh insertion in place of the old one.
        if (edited.Display != current.Display)
        {
            Editor.SelectCurrentEquation();
            Editor.InsertEquation(edited);
        }
        else
        {
            Editor.ReplaceCurrentEquation(edited);
        }
        Editor.Focus();
        SetStatus("Equation updated");
    }

    private async void OnInsertFootnote(object? sender, RoutedEventArgs e) => await InsertNoteAsync(Model.NoteKind.Footnote);
    private async void OnInsertEndnote(object? sender, RoutedEventArgs e) => await InsertNoteAsync(Model.NoteKind.Endnote);

    /// <summary>
    /// Insert > Footnote or Endnote: the note's text first, then its reference
    /// at the caret. A note's text starts a little smaller than the text it
    /// is in, as Word's does.
    /// </summary>
    private async Task InsertNoteAsync(Model.NoteKind kind)
    {
        var here = Editor.Document.CharacterFormatAt(Editor.Selection.Start);
        var noteFormat = here with { FontSize = Math.Max(8, Math.Round(here.FontSize * 0.8 * 2) / 2) };

        var note = await NoteWindow.ShowAsync(this, kind, null, null, Editor, noteFormat);
        if (note == null) return;

        Editor.InsertNote(note);
        Editor.Focus();
        SetStatus(kind == Model.NoteKind.Footnote ? "Footnote inserted" : "Endnote inserted");
    }

    /// <summary>Edits the note at the caret: a double-click on its reference.</summary>
    private async void OnEditNote(object? sender, RoutedEventArgs e)
    {
        if (Editor.CurrentNote is not { } current) return;

        var edited = await NoteWindow.ShowAsync(this, current.Kind, current, Editor.CurrentNoteMarker, Editor, Editor.Document.CharacterFormatAt(Editor.Selection.Start));
        if (edited == null || ReferenceEquals(edited, current) || edited.SameAs(current)) return;

        Editor.ReplaceCurrentNote(edited);
        Editor.Focus();
        SetStatus(current.Kind == Model.NoteKind.Footnote ? "Footnote updated" : "Endnote updated");
    }

    /// <summary>A picture chosen from a file, at its natural size; null when none was chosen or it would not read (Phase 53: for a watermark).</summary>
    private async Task<Model.ImageContent?> PickPictureAsync(string title)
    {
        var files = await OpenFilesAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Images") { Patterns = ImagePatterns },
                new FilePickerFileType("All Files") { Patterns = new[] { "*.*" } },
            },
        });
        if (files.Count == 0) return null;
        try
        {
            await using var stream = await files[0].OpenReadAsync();
            await using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            var bytes = buffer.ToArray();
            using var bitmap = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(bytes));
            var (width, height) = Model.ImageContent.NaturalSize(bitmap.PixelSize.Width, bitmap.PixelSize.Height);
            return new Model.ImageContent
            {
                Data = Convert.ToBase64String(bytes),
                Format = FormatOf(files[0].Name),
                PixelWidth = bitmap.PixelSize.Width,
                PixelHeight = bitmap.PixelSize.Height,
                Width = width,
                Height = height,
                AltText = Path.GetFileNameWithoutExtension(files[0].Name),
            };
        }
        catch (Exception ex)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer", $"Could not read “{files[0].Name}”.", ex.Message);
            return null;
        }
    }

    private async void OnInsertImage(object? sender, RoutedEventArgs e)
    {
        var files = await OpenFilesAsync(new FilePickerOpenOptions
        {
            Title = "Insert Picture",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Images") { Patterns = ImagePatterns },
                new FilePickerFileType("All Files") { Patterns = new[] { "*.*" } },
            },
        });

        if (files.Count == 0) return;
        var file = files[0];

        try
        {
            byte[] bytes;
            await using (var stream = await file.OpenReadAsync())
            await using (var buffer = new MemoryStream())
            {
                await stream.CopyToAsync(buffer);
                bytes = buffer.ToArray();
            }

            // Decoding here rather than in the model: the pixel dimensions are
            // needed to set a sensible initial size and preserve aspect ratio,
            // and decoding is a UI-layer concern.
            int pixelWidth, pixelHeight;
            using (var decode = new MemoryStream(bytes))
            {
                var bitmap = new Avalonia.Media.Imaging.Bitmap(decode);
                pixelWidth = bitmap.PixelSize.Width;
                pixelHeight = bitmap.PixelSize.Height;
                bitmap.Dispose();
            }

            var (width, height) = Model.ImageContent.NaturalSize(pixelWidth, pixelHeight);

            Editor.InsertImage(new Model.ImageContent
            {
                Data = Convert.ToBase64String(bytes),
                Format = FormatOf(file.Name),
                PixelWidth = pixelWidth,
                PixelHeight = pixelHeight,
                Width = width,
                Height = height,
                AltText = Path.GetFileNameWithoutExtension(file.Name),
            });

            Editor.Focus();
            SetStatus($"Inserted {file.Name} ({pixelWidth} × {pixelHeight})");
        }
        catch (Exception ex)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer",
                $"Could not insert “{file.Name}”.", ex.Message);
        }
    }

    private static string FormatOf(string fileName) =>
        Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant() switch
        {
            "jpg" or "jpeg" => "jpeg",
            "gif" => "gif",
            "bmp" => "bmp",
            "webp" => "webp",
            _ => "png",
        };

    private async void OnImageSize(object? sender, RoutedEventArgs e)
    {
        var image = Editor.CurrentImage;
        if (image == null)
        {
            SetStatus("Select a picture first");
            return;
        }

        var result = await ImageSizeWindow.ShowAsync(this, image);
        if (result == null) return;

        // One undo step for the whole dialog, not one per field: the size and
        // the wrapping are applied together.
        var wrapChanged = result.Wrap != image.Wrap || result.WrapStyle != image.WrapStyle;

        if (!Editor.ChangeCurrentImage(i => i.Resized(result.Width, result.Height, result.KeepAspect) with
            {
                Wrap = result.Wrap,
                WrapStyle = result.WrapStyle,
            }))
            return;

        var size = $"{Model.PageSetup.PointsToInches(result.Width):0.##} × " +
                   $"{Model.PageSetup.PointsToInches(result.Height):0.##} in";

        SetStatus(wrapChanged
            ? $"Picture {size}, {WrapName(result.Wrap)}{StyleName(result.Wrap, result.WrapStyle)}"
            : $"Picture resized to {size}");
    }

    private static string WrapName(Model.ImageWrap wrap) => wrap switch
    {
        Model.ImageWrap.Left => "wrapped left",
        Model.ImageWrap.Right => "wrapped right",
        _ => "in line with text",
    };

    private static string StyleName(Model.ImageWrap wrap, Model.ImageWrapStyle style) =>
        wrap == Model.ImageWrap.None ? "" : style switch
        {
            Model.ImageWrapStyle.Tight => ", tight to its outline",
            Model.ImageWrapStyle.Through => ", through",
            _ => "",
        };

    private void OnImageWrapStyle(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } ||
            !Enum.TryParse<Model.ImageWrapStyle>(tag, out var style))
            return;

        if (Editor.CurrentImage is not { } image)
        {
            SetStatus("Select a picture first");
            return;
        }

        if (Editor.SetCurrentImageWrapStyle(style))
            SetStatus(image.IsFloating
                ? $"Text follows the picture's {(style == Model.ImageWrapStyle.Square ? "square" : "outline")}"
                : "Wrapping style set; it applies once the picture floats");
    }

    private void OnImageWrap(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } ||
            !Enum.TryParse<Model.ImageWrap>(tag, out var wrap))
            return;

        if (Editor.CurrentImage == null)
        {
            SetStatus("Select a picture first");
            return;
        }

        if (Editor.SetCurrentImageWrap(wrap)) SetStatus($"Picture {WrapName(wrap)}");
    }

    // ---- tables ----

    private async void OnInsertTable(object? sender, RoutedEventArgs e)
    {
        var request = await InsertTableWindow.ShowAsync(this);
        if (request == null) return;

        Editor.InsertTable(request.Rows, request.Columns);

        if (request.HeaderRow)
            Editor.UpdateTableFormat(f => f with { HeaderRow = true });

        UpdateTableMenu();
        SetStatus($"Inserted a {request.Rows} × {request.Columns} table");
    }

    /// <summary>Runs a table command, reporting when the caret is not in one.</summary>
    private void OnTable(Action action, string done)
    {
        if (Editor.CurrentTable == null)
        {
            SetStatus("The caret is not in a table");
            return;
        }

        action();
        UpdateTableMenu();
        SetStatus(done);
    }

    private void OnInsertRowAbove(object? sender, RoutedEventArgs e) =>
        OnTable(() => Editor.InsertTableRow(below: false), "Row inserted above");

    private void OnInsertRowBelow(object? sender, RoutedEventArgs e) =>
        OnTable(() => Editor.InsertTableRow(below: true), "Row inserted below");

    private void OnInsertColumnLeft(object? sender, RoutedEventArgs e) =>
        OnTable(() => Editor.InsertTableColumn(after: false), "Column inserted left");

    private void OnInsertColumnRight(object? sender, RoutedEventArgs e) =>
        OnTable(() => Editor.InsertTableColumn(after: true), "Column inserted right");

    private void OnDeleteRow(object? sender, RoutedEventArgs e) =>
        OnTable(Editor.DeleteTableRow, "Row deleted");

    private void OnDeleteColumn(object? sender, RoutedEventArgs e) =>
        OnTable(Editor.DeleteTableColumn, "Column deleted");

    private void OnDeleteTable(object? sender, RoutedEventArgs e) =>
        OnTable(Editor.DeleteTable, "Table deleted");

    private void OnMergeCells(object? sender, RoutedEventArgs e)
    {
        if (Editor.CurrentTable == null)
        {
            SetStatus("The caret is not in a table");
            return;
        }

        if (!Editor.CanMergeSelection)
        {
            SetStatus("Select across two or more cells to merge them");
            return;
        }

        Editor.MergeSelectedCells();
        UpdateTableMenu();
        SetStatus("Cells merged");
    }

    private async void OnSplitCells(object? sender, RoutedEventArgs e)
    {
        if (Editor.CurrentCell is not { } cell)
        {
            SetStatus("The caret is not in a table");
            return;
        }

        var request = await SplitCellsWindow.ShowAsync(this, cell, Editor.CanSplitCurrentCell);
        if (request == null) return;

        if (!Editor.SplitCurrentCell(request.Rows, request.Columns))
        {
            SetStatus("That cell cannot be split that way");
            return;
        }

        UpdateTableMenu();
        SetStatus($"Cell split into {request.Rows} × {request.Columns}");
    }

    /// <summary>
    /// Makes the rows from the top down to the caret's the header, as Word's
    /// "Repeat as header row" marks the rows selected; the same rows again
    /// turn it off. With the caret in the first row this is the old toggle.
    /// </summary>
    private void OnToggleHeaderRow(object? sender, RoutedEventArgs e)
    {
        var rows = Editor.CurrentCell is { } cell ? cell.Row + cell.RowSpan : 1;
        var off = Editor.CurrentTable?.Format.HeaderRows == rows;
        OnTable(() => Editor.UpdateTableFormat(f => f with { HeaderRows = off ? 0 : rows }),
                off ? "Header rows turned off" : rows == 1 ? "First row is the header" : $"First {rows} rows are the header");
    }

    private void OnDistributeColumns(object? sender, RoutedEventArgs e) =>
        OnTable(() => Editor.UpdateTableFormat(f => f with
                {
                    ColumnWidths = Array.Empty<double>(),
                }),
                "Columns distributed evenly");

    private void OnToggleBorders(object? sender, RoutedEventArgs e) =>
        OnTable(() => Editor.UpdateTableFormat(f => f with
                {
                    BorderWidth = f.BorderWidth > 0 ? 0 : 0.75,
                }),
                "Borders toggled");

    /// <summary>Ticks the header-row item to match the caret's table.</summary>
    private void UpdateTableMenu()
    {
        var table = Editor.CurrentTable;
        MenuHeaderRow.Header = table is { Format.HeaderRows: > 1 and var rows }
            ? $"✓ _Header Rows ({rows})"
            : table is { Format.HeaderRow: true }
                ? "✓ _Header Row"
                : "  _Header Row";
    }

    // ---- named styles ----

    private void ApplyStyle(string name)
    {
        Editor.ApplyStyle(name);
        SyncToolbarToCaret();
        SetStatus($"Style: {name}");
    }

    private void OnStyleNormal(object? sender, RoutedEventArgs e) => ApplyStyle("Normal");
    private void OnStyleTitle(object? sender, RoutedEventArgs e) => ApplyStyle("Title");
    private void OnStyleHeading1(object? sender, RoutedEventArgs e) => ApplyStyle("Heading 1");
    private void OnStyleHeading2(object? sender, RoutedEventArgs e) => ApplyStyle("Heading 2");
    private void OnStyleHeading3(object? sender, RoutedEventArgs e) => ApplyStyle("Heading 3");
    private void OnStyleQuote(object? sender, RoutedEventArgs e) => ApplyStyle("Quote");

    private void OnStyleChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingToolbar) return;
        if (StyleBox.SelectedItem is string name) ApplyStyle(name);
    }

    private void OnAlignLeft(object? sender, RoutedEventArgs e) => SetAlignment(Model.ParagraphAlignment.Left);
    private void OnAlignCenter(object? sender, RoutedEventArgs e) => SetAlignment(Model.ParagraphAlignment.Center);
    private void OnAlignRight(object? sender, RoutedEventArgs e) => SetAlignment(Model.ParagraphAlignment.Right);
    private void OnAlignJustify(object? sender, RoutedEventArgs e) => SetAlignment(Model.ParagraphAlignment.Justify);

    private void SetLineSpacing(double spacing, string label)
    {
        Editor.ApplyParagraphFormat(f => f with { LineSpacing = spacing });
        SetStatus($"Line spacing: {label}");
    }

    private void OnLineSpacingSingle(object? sender, RoutedEventArgs e) => SetLineSpacing(1.0, "single");
    private void OnLineSpacingOneAndHalf(object? sender, RoutedEventArgs e) => SetLineSpacing(1.5, "1.5 lines");
    private void OnLineSpacingDouble(object? sender, RoutedEventArgs e) => SetLineSpacing(2.0, "double");

    private const double IndentStep = 36;   // half an inch at 72dpi

    private void OnIndent(object? sender, RoutedEventArgs e)
    {
        Editor.ApplyParagraphFormat(f => f with { IndentLeft = f.IndentLeft + IndentStep });
        SetStatus("Indented");
    }

    private void OnOutdent(object? sender, RoutedEventArgs e)
    {
        Editor.ApplyParagraphFormat(f => f with
        {
            IndentLeft = Math.Max(0, f.IndentLeft - IndentStep),
        });
        SetStatus("Outdented");
    }

    private void OnClearFormatting(object? sender, RoutedEventArgs e)
    {
        Editor.ApplyCharacterFormat(_ => DefaultCharacterFormat());
        Editor.ApplyParagraphFormat(_ => Model.ParagraphFormat.Default);
        SyncToolbarToCaret();
        SetStatus("Formatting cleared");
    }

    private async void OnWordCount(object? sender, RoutedEventArgs e)
    {
        var (start, length) = Selection;
        var selection = length > 0 ? DocumentText.Substring(start, length) : null;
        await WordCountWindow.ShowAsync(this, DocumentText, selection);
    }

    private async void OnAbout(object? sender, RoutedEventArgs e) => await AboutWindow.ShowAsync(this);

    /// <summary>The user manual's file name, beside the program once installed.</summary>
    public const string UserManualFile = "SharpWriter-User-Manual.pdf";

    /// <summary>
    /// Where the user manual is: beside the program, where the build and the
    /// installer put it, or else in the repository's docs folder when run
    /// from a checkout. Null when there is none.
    /// </summary>
    public static string? UserManualPath()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, UserManualFile);
        if (File.Exists(beside)) return beside;

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var docs = Path.Combine(dir.FullName, "docs", UserManualFile);
            if (File.Exists(docs)) return docs;
        }
        return null;
    }

    /// <summary>
    /// Opens a file in the program the system has for it. Settable so a
    /// harness can see what would be opened without a viewer starting.
    /// </summary>
    public Func<string, Task<bool>>? OpenExternally { get; set; }

    private async Task<bool> OpenWithSystemAsync(string path)
    {
        if (OpenExternally != null) return await OpenExternally(path);
        var launcher = GetTopLevel(this)?.Launcher;
        return launcher != null && await launcher.LaunchFileInfoAsync(new FileInfo(path));
    }

    /// <summary>Help > User Manual: the PDF, in the system's PDF viewer.</summary>
    private async void OnUserManual(object? sender, RoutedEventArgs e)
    {
        var path = UserManualPath();
        if (path == null)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer", "The user manual could not be found.",
                $"It should be beside the program, as {UserManualFile}. Reinstalling #Writer puts it back.");
            return;
        }

        if (await OpenWithSystemAsync(path)) SetStatus("Opened the user manual");
        else await MessageBox.ShowInfoAsync(this, "#Writer", "The user manual could not be opened.",
            $"There may be no PDF viewer set up. The manual is at {path}.");
    }
}

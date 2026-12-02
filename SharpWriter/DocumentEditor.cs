using System;
using System.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.Utilities;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>A caret motion, resolved by <see cref="DocumentEditor.TargetOf"/>.</summary>
public enum CaretMove
{
    None,
    CharLeft,
    CharRight,
    WordLeft,
    WordRight,
    LineUp,
    LineDown,
    LineStart,
    LineEnd,
    PageUp,
    PageDown,

    /// <summary>The first and last visible lines — WordStar's ^QE and ^QX.</summary>
    ScreenTop,
    ScreenBottom,

    DocumentStart,
    DocumentEnd,
}

public enum EditorViewMode
{
    /// <summary>Continuous text wrapped to the window. Fast, no page furniture.</summary>
    Draft,

    /// <summary>Discrete sheets with margins, paginated against the page setup.</summary>
    Page,

    /// <summary>A character-cell screen: 10 cells and 6 lines to the inch, attributes for emphasis.</summary>
    Text,
}

/// <summary>
/// The editing surface: renders a <see cref="TextDocument"/> with per-run
/// formatting and handles caret, selection, keyboard and mouse.
///
/// This replaces the Avalonia TextBox, which could only carry one font for the
/// whole control. Each paragraph becomes a <see cref="TextLayout"/> built with
/// per-run style overrides, which is what makes bold-this-word possible.
/// </summary>
public partial class DocumentEditor : Control
{
    // ========================================
    // PROPERTIES
    // ========================================

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(Foreground), Brushes.Black);

    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(Background), Brushes.White);

    public static readonly StyledProperty<IBrush?> SelectionBrushProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(SelectionBrush),
            new SolidColorBrush(Color.Parse("#0078D4")));

    public static readonly StyledProperty<IBrush?> SelectionForegroundProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(SelectionForeground), Brushes.White);

    public static readonly StyledProperty<IBrush?> CaretBrushProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(CaretBrush), Brushes.Black);

    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<DocumentEditor, double>(nameof(Zoom), 1.0);

    public static readonly StyledProperty<EditorViewMode> ViewModeProperty =
        AvaloniaProperty.Register<DocumentEditor, EditorViewMode>(nameof(ViewMode), EditorViewMode.Draft);

    /// <summary>The desk the sheets sit on, in page view.</summary>
    public static readonly StyledProperty<IBrush?> DeskBackgroundProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(DeskBackground),
            new SolidColorBrush(Color.Parse("#7A7A7A")));

    /// <summary>The paper itself. Falls back to <see cref="Background"/>.</summary>
    public static readonly StyledProperty<IBrush?> PageBackgroundProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(PageBackground), Brushes.White);

    public static readonly StyledProperty<IBrush?> PageBorderProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(PageBorder),
            new SolidColorBrush(Color.Parse("#555555")));

    public static readonly StyledProperty<IBrush?> MarginGuideProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(MarginGuide),
            new SolidColorBrush(Color.Parse("#B0B0B0")));

    public static readonly StyledProperty<bool> ShowMarginGuidesProperty =
        AvaloniaProperty.Register<DocumentEditor, bool>(nameof(ShowMarginGuides), true);

    public EditorViewMode ViewMode
    {
        get => GetValue(ViewModeProperty);
        set => SetValue(ViewModeProperty, value);
    }

    public IBrush? DeskBackground
    {
        get => GetValue(DeskBackgroundProperty);
        set => SetValue(DeskBackgroundProperty, value);
    }

    public IBrush? PageBackground
    {
        get => GetValue(PageBackgroundProperty);
        set => SetValue(PageBackgroundProperty, value);
    }

    public IBrush? PageBorder
    {
        get => GetValue(PageBorderProperty);
        set => SetValue(PageBorderProperty, value);
    }

    public IBrush? MarginGuide
    {
        get => GetValue(MarginGuideProperty);
        set => SetValue(MarginGuideProperty, value);
    }

    public bool ShowMarginGuides
    {
        get => GetValue(ShowMarginGuidesProperty);
        set => SetValue(ShowMarginGuidesProperty, value);
    }

    // ========================================
    // SECTIONS AND THE PAGE
    // ========================================

    /// <summary>
    /// Paper, orientation and margins of the section the caret is in — the
    /// whole document's, when it has one section. Setting it changes that
    /// section only, and re-flows.
    /// </summary>
    public PageSetup PageSetup
    {
        get => CurrentSection.Setup;
        set
        {
            var section = CurrentSection;
            SetSectionFormat(section.Index, section.Format with { Setup = value.Sanitized() });
        }
    }

    /// <summary>
    /// Takes on how another editor shows its document — view, zoom, colours,
    /// theme, spelling, the text screen's palette — but not the document itself.
    /// A window's documents each have an editor, and the one coming forward is
    /// made to look like the one going back, so a theme or zoom chosen while
    /// another document was in front still applies.
    /// </summary>
    public void CopyViewFrom(DocumentEditor other)
    {
        Foreground = other.Foreground;
        Background = other.Background;
        DeskBackground = other.DeskBackground;
        PageBackground = other.PageBackground;
        PageBorder = other.PageBorder;
        MarginGuide = other.MarginGuide;
        SelectionBrush = other.SelectionBrush;
        SelectionForeground = other.SelectionForeground;
        CaretBrush = other.CaretBrush;
        SpellErrorBrush = other.SpellErrorBrush;
        SpellChecker = other.SpellChecker;
        DisplayColours = other.DisplayColours;
        ScreenColours = other.ScreenColours;
        Phosphor = other.Phosphor;
        TextPalette = other.TextPalette;
        ContextMenuHandler = other.ContextMenuHandler;
        ShowMarginGuides = other.ShowMarginGuides;
        ViewMode = other.ViewMode;
        Zoom = other.Zoom;
    }

    /// <summary>A page setup for the caret's section, or for every section.</summary>
    public void ApplyPageSetup(PageSetup setup, bool wholeDocument)
    {
        setup = setup.Sanitized();
        if (!wholeDocument)
        {
            PageSetup = setup;
            return;
        }

        ApplySectionFormats(_document.SectionFormats().Select(f => f with { Setup = setup }).ToList());
    }

    /// <summary>Raised when any section's page setup, header or footer changes.</summary>
    public event EventHandler? PageSetupChanged;

    /// <summary>The document's sections, in order.</summary>
    public IReadOnlyList<SectionRegion> Sections => _document.Sections();

    /// <summary>The section the caret is in.</summary>
    public SectionRegion CurrentSection => _document.SectionOf(_document.Locate(_caretIndex).Index);

    /// <summary>Replaces one section's own properties, and re-flows, as one undo step.</summary>
    public void SetSectionFormat(int index, SectionFormat format)
    {
        var formats = _document.SectionFormats().ToList();
        if (index < 0 || index >= formats.Count) return;
        formats[index] = format;
        ApplySectionFormats(formats);
    }

    /// <summary>
    /// One section's properties, and Different odd and even pages on every
    /// section, as Word's is the document's (Phase 47). One undo step.
    /// </summary>
    public void SetSectionFormat(int index, SectionFormat format, bool oddEven)
    {
        var formats = _document.SectionFormats().ToList();
        if (index < 0 || index >= formats.Count) return;
        formats[index] = format;
        ApplySectionFormats(formats.Select(f => f with { OddEven = oddEven }).ToList());
    }

    /// <summary>
    /// Every section's own properties at once, through the undo stack — so
    /// page setup, headers and footers and page numbering undo like text.
    /// </summary>
    private void ApplySectionFormats(IReadOnlyList<SectionFormat> formats)
    {
        Undo.ApplySections(_document, formats, _caretIndex);
        InvalidateLayoutCache();
        PageSetupChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A section break may not go inside a table.</summary>
    public bool CanInsertSectionBreak => CurrentTable == null;

    /// <summary>
    /// Ends the section at the caret, as one undo step: the paragraph is split
    /// there, and the first half's mark becomes the break. Both sections start
    /// with the properties the one being split had.
    /// </summary>
    public void InsertSectionBreak(SectionStart next)
    {
        if (!CanInsertSectionBreak) return;

        var section = CurrentSection;
        var format = _document.ParagraphFormatAt(Selection.Start) with { SectionEnd = null };
        ReplaceSelection(new DocumentFragment(new[]
        {
            new Paragraph(Array.Empty<Run>(), format with { SectionEnd = section.Format with { Break = next } }),
            new Paragraph(Array.Empty<Run>(), format),
        }));
        PageSetupChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A page or column break may not go inside a table either.</summary>
    public bool CanInsertBreak => CurrentTable == null;

    /// <summary>
    /// Breaks to the next page or column at the caret, as one undo step: the
    /// paragraph is split there, and the second half starts after the break.
    /// </summary>
    public void InsertBreak(BreakKind kind)
    {
        if (!CanInsertBreak || kind == BreakKind.None) return;

        var format = _document.ParagraphFormatAt(Selection.Start) with { SectionEnd = null, BreakBefore = BreakKind.None };
        ReplaceSelection(new DocumentFragment(new[]
        {
            new Paragraph(Array.Empty<Run>(), format),
            new Paragraph(Array.Empty<Run>(), format with { BreakBefore = kind }),
        }));
    }

    /// <summary>
    /// The break Backspace or Delete at the caret would remove, rather than
    /// joining paragraphs, as deleting Word's break character does: Backspace
    /// at the start of a paragraph after a break, or Delete at the end of the
    /// one before it. The index of the paragraph with the break, or -1.
    /// </summary>
    private int BreakAtCaret(int direction)
    {
        var (index, offset) = _document.Locate(_caretIndex);
        var target = direction < 0
            ? (offset == 0 ? index : -1)
            : (offset == _document.Paragraphs[index].Length ? index + 1 : -1);

        return target >= 0 && target < _document.Paragraphs.Count &&
               _document.Paragraphs[target].Format.BreakBefore != BreakKind.None
            ? target
            : -1;
    }

    /// <summary>The sections as of the last layout, and which one each paragraph is in.</summary>
    private IReadOnlyList<SectionRegion> _sections = Array.Empty<SectionRegion>();
    private int[] _sectionOf = Array.Empty<int>();

    private void BuildSections()
    {
        _sections = _document.Sections();
        _sectionOf = new int[_document.Paragraphs.Count];
        foreach (var section in _sections)
            for (var i = section.FirstParagraph; i <= section.LastParagraph && i < _sectionOf.Length; i++)
                _sectionOf[i] = section.Index;
    }

    /// <summary>The section a paragraph is in, as laid out.</summary>
    private SectionRegion SectionFor(int paragraph)
    {
        if (_sections.Count == 0 || _sectionOf.Length != _document.Paragraphs.Count) BuildSections();
        return _sections[_sectionOf[Math.Clamp(paragraph, 0, _sectionOf.Length - 1)]];
    }

    /// <summary>
    /// The width a paragraph's text runs to, in DIPs: one column of its
    /// section's text area on paper or on the grid, the window in draft view
    /// (which, like Word's, does not show columns).
    /// </summary>
    private double ColumnWidthOf(int paragraph, double controlWidth) =>
        ViewMode is EditorViewMode.Page or EditorViewMode.Text
            ? ColumnGeometry(SectionFor(paragraph).Setup).Width
            : Math.Max(40, controlWidth - PadLeft - PadRight);

    /// <summary>
    /// A section's columns in DIPs: how wide one is, and how far it is from
    /// one column's left edge to the next. For unequal columns, the narrowest,
    /// which is what a table — formatted before it is placed — is sized to.
    /// </summary>
    private (double Width, double Step) ColumnGeometry(PageSetup setup)
    {
        var (lefts, widths) = ColumnLayout(setup);
        return (widths.Min(), lefts.Length > 1 ? lefts[1] : widths[0]);
    }

    /// <summary>
    /// Where each of a section's columns starts, from the left of its text
    /// area, and how wide it is, in DIPs. On the grid both are whole cells,
    /// and the gap at least one.
    /// </summary>
    private (double[] Lefts, double[] Widths) ColumnLayout(PageSetup setup)
    {
        var columns = Math.Max(1, setup.Columns);
        var lefts = new double[columns];
        var widths = new double[columns];

        if (ViewMode == EditorViewMode.Text)
        {
            var cell = TextCell.Width;
            var total = TextModeProjection.ColumnsFor(setup.ContentWidth);
            if (columns == 1) return (new[] { 0.0 }, new[] { total * cell });

            var gap = Math.Max(1, (int)Math.Round(setup.ColumnSpacing / TextModeProjection.CellWidth));
            var room = total - gap * (columns - 1);
            var shares = setup.HasUnequalColumns ? setup.ColumnShares!.Values : null;
            var x = 0;
            for (var c = 0; c < columns; c++)
            {
                // Whole cells: equal columns as they always were; unequal ones
                // shared out, the last taking what rounding leaves.
                var each = shares == null
                    ? Math.Max(4, room / columns)
                    : c == columns - 1
                        ? Math.Max(4, room - widths.Take(c).Sum(w => (int)Math.Round(w / cell)))
                        : Math.Max(4, (int)Math.Round(room * shares[c] / shares.Sum()));
                lefts[c] = x * cell;
                widths[c] = each * cell;
                x += each + gap;
            }
            return (lefts, widths);
        }

        var scale = Scale;
        if (!setup.HasUnequalColumns)
        {
            // Equal columns: exactly the step they have always had.
            for (var c = 0; c < columns; c++)
            {
                lefts[c] = c * (setup.ColumnWidth + setup.ColumnSpacing) * scale;
                widths[c] = setup.ColumnWidth * scale;
            }
            return (lefts, widths);
        }

        var points = setup.ColumnWidths();
        var starts = setup.ColumnLefts();
        for (var c = 0; c < columns; c++)
        {
            lefts[c] = starts[c] * scale;
            widths[c] = points[c] * scale;
        }
        return (lefts, widths);
    }

    /// <summary>
    /// Evens out a section's columns on the page it ends on, before a
    /// continuous break — as Word does, so the next section starts below
    /// columns of about equal length rather than one full and one empty.
    ///
    /// Columns are all one width, so a line formatted for one fits any other:
    /// lines are moved, not re-wrapped. The shortest height that lets the
    /// lines fill the columns in order is found by halving. A page whose
    /// part of the section holds a table or a floating picture is left as it
    /// is: those cannot simply be moved. Returns where the columns end.
    /// </summary>
    private double BalanceColumns(int pageIndex, int sectionIndex, double regionTop, int columns)
    {
        var page = _pages[pageIndex];
        var lines = _lines.Where(l => l.Page == pageIndex && SectionFor(l.Para).Index == sectionIndex).ToList();
        double Bottom() => lines.Count == 0 ? regionTop : lines.Max(l => l.Y + l.Height);

        if (lines.Count == 0) return regionTop;

        // A line wrapped for one column fits another only when they are one
        // width; unequal columns are left as they fell.
        if (_sections[sectionIndex].Setup.HasUnequalColumns) return Bottom();

        if (lines.Any(l => Laid[l.Para].Format.InTable) ||
            _floats.Any(f => f.Page == pageIndex && lines.Any(l => l.Para == SectionParagraphOf(f))))
            return Bottom();

        var scale = Scale;
        var (_, step) = ColumnGeometry(_sections[sectionIndex].Setup);

        // Each line's height, and the paragraph spacing above it — which is
        // dropped when the line starts a column.
        var gaps = new double[lines.Count];
        for (var k = 1; k < lines.Count; k++)
        {
            if (!lines[k].First) continue;
            gaps[k] = (SpaceAfterOf(lines[k - 1].Para) + SpaceBeforeOf(lines[k].Para)) * scale;
        }

        int Pack(double height, double[]? tops = null, int[]? at = null)
        {
            var c = 0;
            var y = 0.0;
            for (var k = 0; k < lines.Count; k++)
            {
                var need = (y > 0 ? gaps[k] : 0) + lines[k].Height;
                if (y > 0 && y + need > height + 0.01) { c++; y = 0; need = lines[k].Height; }
                if (tops != null) { tops[k] = y + (y > 0 ? gaps[k] : 0); at![k] = c; }
                y += need;
            }
            return c + 1;
        }

        var low = lines.Max(l => l.Height);
        var high = lines.Sum(l => l.Height) + gaps.Sum();
        for (var n = 0; n < 40 && high - low > 0.5; n++)
        {
            var middle = (low + high) / 2;
            if (Pack(middle) <= columns) high = middle; else low = middle;
        }

        var newTops = new double[lines.Count];
        var newColumns = new int[lines.Count];
        Pack(high, newTops, newColumns);

        for (var k = 0; k < lines.Count; k++)
        {
            var line = lines[k];
            var x = page.Content.X + newColumns[k] * step;
            line.X = line.X - line.Clip.X + x;
            line.Y = regionTop + newTops[k];
            line.Clip = new Rect(x, line.Y, line.Clip.Width, line.Clip.Height);
        }

        return Bottom();
    }

    /// <summary>The paragraph a floating picture is anchored in.</summary>
    private int SectionParagraphOf(FloatBox box)
    {
        for (var i = 0; i < _paras.Count; i++)
            if (box.AbsOffset >= _paras[i].Start && box.AbsOffset <= _paras[i].Start + _paras[i].Length) return i;
        return -1;
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IBrush? SelectionBrush
    {
        get => GetValue(SelectionBrushProperty);
        set => SetValue(SelectionBrushProperty, value);
    }

    public IBrush? SelectionForeground
    {
        get => GetValue(SelectionForegroundProperty);
        set => SetValue(SelectionForegroundProperty, value);
    }

    public IBrush? CaretBrush
    {
        get => GetValue(CaretBrushProperty);
        set => SetValue(CaretBrushProperty, value);
    }

    public double Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    static DocumentEditor()
    {
        FocusableProperty.OverrideDefaultValue<DocumentEditor>(true);

        AffectsRender<DocumentEditor>(
            ForegroundProperty, BackgroundProperty,
            SelectionBrushProperty, SelectionForegroundProperty, CaretBrushProperty,
            DeskBackgroundProperty, PageBackgroundProperty, PageBorderProperty,
            MarginGuideProperty, ShowMarginGuidesProperty);

        // A palette or zoom change re-flows the text, not just its colours.
        ForegroundProperty.Changed.AddClassHandler<DocumentEditor>((x, _) => x.InvalidateLayoutCache());
        SelectionBrushProperty.Changed.AddClassHandler<DocumentEditor>((x, _) => x.InvalidateSelectionCache());
        SelectionForegroundProperty.Changed.AddClassHandler<DocumentEditor>((x, _) => x.InvalidateSelectionCache());
        ZoomProperty.Changed.AddClassHandler<DocumentEditor>((x, _) => x.InvalidateLayoutCache());
        ViewModeProperty.Changed.AddClassHandler<DocumentEditor>((x, _) => x.InvalidateLayoutCache());
    }

    // ========================================
    // STATE
    // ========================================

    private TextDocument _document = new();
    private int _caretIndex;
    private int _anchorIndex;

    /// <summary>
    /// Format that the next typed character should take when the caret is
    /// collapsed and the user has just pressed Bold (etc.) without a selection.
    /// Cleared whenever the caret moves.
    /// </summary>
    private CharacterFormat? _pendingFormat;

    private readonly DispatcherTimer _caretBlink;
    private bool _caretOn = true;

    /// <summary>
    /// Last thing copied from this control, kept so an internal paste can
    /// restore formatting that the plain-text clipboard cannot carry.
    /// </summary>
    private static DocumentFragment? _internalClipboard;
    private static string? _internalClipboardText;

    /// <summary>The documents edits, to undo and redo: one stack for both panes of a split window (Phase 51).</summary>
    public UndoStack Undo { get; private set; } = new();

    public TextDocument Document
    {
        get => _document;
        set
        {
            _document = value;
            _caretIndex = _anchorIndex = 0;
            _pendingFormat = null;
            Undo.Clear();
            SeedAuthorColours();
            TrackChangesChanged?.Invoke(this, EventArgs.Empty);
            InvalidateLayoutCache();
            RaiseTextChanged();
            RaiseSelectionChanged();
            _twin?.FollowTwin();
        }
    }

    public event EventHandler? TextChanged;
    public event EventHandler? SelectionChanged;

    public DocumentEditor()
    {
        _caretBlink = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(530) };
        _caretBlink.Tick += (_, _) =>
        {
            _caretOn = !_caretOn;
            InvalidateVisual();
        };

        Undo.Changed += () =>
        {
            InvalidateLayoutCache();
            RaiseTextChanged();
        };
    }

    // ========================================
    // PUBLIC API
    // ========================================

    public string Text => _document.GetText();

    public int TextLength => _document.Length;

    public int CaretIndex
    {
        get => _caretIndex;
        set => SetSelection(value, value);
    }

    public (int Start, int Length) Selection
    {
        get
        {
            var start = Math.Min(_anchorIndex, _caretIndex);
            var end = Math.Max(_anchorIndex, _caretIndex);
            return (start, end - start);
        }
    }

    public bool HasSelection => _anchorIndex != _caretIndex;

    public string SelectedText
    {
        get
        {
            var (start, length) = Selection;
            return length == 0 ? "" : _document.GetText(start, length);
        }
    }

    /// <summary>Replaces the whole document, discarding history. Used by New/Open.</summary>
    public void LoadText(string text)
    {
        Document = TextDocument.FromText(text, CurrentDefaultFormat());
    }

    public void SetSelection(int anchor, int caret)
    {
        var length = _document.Length;
        anchor = Math.Clamp(anchor, 0, length);
        caret = Math.Clamp(caret, 0, length);

        if (anchor == _anchorIndex && caret == _caretIndex) return;

        _anchorIndex = anchor;
        _caretIndex = caret;
        _pendingFormat = null;
        Undo.BreakCoalescing();

        InvalidateSelectionCache();
        RestartCaretBlink();
        RaiseSelectionChanged();
        BringCaretIntoView();
        InvalidateVisual();
    }

    public void SelectRange(int start, int length) => SetSelection(start, start + length);

    public void SelectAll() => SetSelection(0, _document.Length);

    /// <summary>Formatting in effect at the caret, for the toolbar's toggle state.</summary>
    public CharacterFormat CurrentFormat
    {
        get
        {
            if (_pendingFormat != null) return _pendingFormat;
            var (start, length) = Selection;
            return length > 0
                ? _document.CharacterFormatsIn(start, length).First()
                : _document.CharacterFormatAt(start);
        }
    }

    public ParagraphFormat CurrentParagraphFormat => _document.ParagraphFormatAt(Selection.Start);

    /// <summary>True only when every character in the range agrees.</summary>
    public bool SelectionHas(Func<CharacterFormat, bool> predicate)
    {
        if (_pendingFormat != null && !HasSelection) return predicate(_pendingFormat);

        var (start, length) = Selection;
        if (length == 0) return predicate(_document.CharacterFormatAt(start));
        return _document.CharacterFormatsIn(start, length).All(predicate);
    }

    private CharacterFormat CurrentDefaultFormat() => CharacterFormat.Default;

    // ========================================
    // EDITING
    // ========================================

    /// <summary>Replaces the selection (or inserts at the caret) and records one undo entry.</summary>
    public void ReplaceSelection(DocumentFragment fragment, bool coalescable = false)
    {
        var (start, length) = Selection;
        var edit = EditFor(start, length, fragment);
        Undo.Apply(_document, edit.Start, edit.Length, edit.Fragment, _caretIndex, coalescable);
        var caret = Math.Clamp(edit.Caret, 0, _document.Length);

        _anchorIndex = _caretIndex = caret;
        _pendingFormat = null;

        InvalidateLayoutCache();
        RaiseSelectionChanged();
        BringCaretIntoView();
    }

    /// <summary>
    /// Overtype: typing replaces the character to the right instead of pushing
    /// it along. Toggled by the Insert key, shown as OVR in the status bar.
    /// </summary>
    public bool OvertypeMode
    {
        get => _overtype;
        set
        {
            if (_overtype == value) return;
            _overtype = value;
            RestartCaretBlink();
            InvalidateVisual();
            OvertypeModeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool _overtype;

    public event EventHandler? OvertypeModeChanged;

    /// <summary>
    /// A keystroke a typewriter would have made a noise for: a character, the
    /// space bar, Return, Backspace — and the margin bell, when typing carries
    /// the line close to its end. Only keys typed, never edits made any other
    /// way: a paste or a replace-all is silent.
    /// </summary>
    public event Action<Sound.TypewriterSound>? Typed;

    /// <summary>Reports a typewriter keystroke, for key handlers that edit through the public methods.</summary>
    public void Strike(Sound.TypewriterSound sound) => Typed?.Invoke(sound);

    /// <summary>A character typed: its strike, and the bell if it carried the line past the warning point.</summary>
    private void StrikeTyped(string text)
    {
        if (Typed == null) return;
        Strike(text == " " ? Sound.TypewriterSound.Space : Sound.TypewriterSound.Key);
        if (PassesMarginBell()) Strike(Sound.TypewriterSound.Bell);
    }

    /// <summary>
    /// Whether the character just typed took the line past the bell: true
    /// only at the end of a line, where a carriage would be, and only for the
    /// one character that crossed the point — so the bell rings once a line.
    /// </summary>
    private bool PassesMarginBell()
    {
        if (_lines.Count == 0 || _caretIndex == 0) return false;
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);

        var placed = LineForOffset(_caretIndex);
        if (placed == null) return false;
        var inner = InnerOn(placed, _caretIndex);
        if (inner == placed.InnerStart || inner != placed.InnerStart + placed.InnerLength) return false;

        var width = XOnLine(placed, inner) - XOnLine(placed, inner - 1);
        var room = placed.ColumnWidth - placed.Line.WidthIncludingTrailingWhitespace;
        return Sound.MarginBell.Rings(room, width);
    }

    public void InsertText(string text, bool coalescable = false)
    {
        if (text.Length == 0) return;

        // In overtype, consume the character to the right — but never a
        // paragraph break, or typing at the end of a line would silently join
        // it to the next one.
        if (_overtype && !HasSelection && text.Length == 1)
        {
            var caret = _caretIndex;
            var (index, inner) = _document.Locate(caret);

            if (inner < _document.Paragraphs[index].Length)
                SetSelectionSilently(caret, caret + 1);
        }

        var format = Hyperlinks.ForTyping(_document, Selection.Start, _pendingFormat ?? _document.CharacterFormatAt(Selection.Start));
        var paragraphFormat = _document.ParagraphFormatAt(Selection.Start);
        ReplaceSelection(DocumentFragment.FromText(text, format, paragraphFormat), coalescable);
    }

    public void InsertParagraphBreak()
    {
        var start = Selection.Start;
        var format = _document.ParagraphFormatAt(start);
        var (index, _) = _document.Locate(start);

        // Enter on an empty list item leaves the list, the way every word
        // processor behaves — otherwise there is no way out but the toolbar.
        // (Not a numbered heading: its list is its style's, and Enter gives the style's next.)
        if (format.IsList && !format.ListFromStyle && _document.Paragraphs[index].Length == 0)
        {
            if (format.ListLevel > 0) ChangeListLevel(-1);
            else SetListKind(ListKind.None);
            return;
        }

        // A style can nominate what follows it, so a heading is followed by
        // body text rather than another heading.
        var next = _document.Styles.Get(format.StyleName).NextStyle;
        if (next != null && (!format.IsList || format.ListFromStyle))
        {
            var (_, offsetInParagraph) = _document.Locate(start);
            var atEnd = offsetInParagraph == _document.Paragraphs[index].Length;

            if (atEnd)
            {
                var style = _document.Styles.Get(next);
                ReplaceSelection(DocumentFragment.ParagraphBreak(
                    StyleSheet.ApplyTo(format, style)));

                // The break carried the old paragraph's format into both
                // halves; restore the heading on the one the user just left.
                var restored = _document.Styles.Get(format.StyleName);
                _document.ApplyStyle(_document.StartOfParagraph(index), 0, restored);

                // What is typed next is in the new style's lettering, not the
                // heading's that the caret has just come from.
                _pendingFormat = style.Character;
                InvalidateLayoutCache();
                RaiseSelectionChanged();
                return;
            }
        }

        // A restart stays with the item that has it: the next one counts on.
        ReplaceSelection(DocumentFragment.ParagraphBreak(format with { ListStartAt = null, DropCap = null }));   // a drop cap stays with its own paragraph too
    }

    // ========================================
    // LISTS AND STYLES
    // ========================================

    /// <summary>Turns the selected paragraphs into (or out of) a list.</summary>
    public void SetListKind(ListKind kind)
    {
        // The plain bullets or numbers: an item of a definition leaves it, as the toolbar's buttons do in Word.
        ApplyParagraphFormat(f => kind == ListKind.None
            ? ListNumbering.Unlisted(f)
            : f with { List = kind, ListLevel = f.IsList ? f.ListLevel : 0, ListId = null, ListStartAt = null, ListTextAt = null, ListFromStyle = false });
    }

    /// <summary>Toggles a list kind: applying the kind it already has removes it.</summary>
    public void ToggleListKind(ListKind kind)
    {
        var current = _document.ParagraphFormatAt(Selection.Start).List;
        SetListKind(current == kind ? ListKind.None : kind);
    }

    /// <summary>Nests or un-nests list items. Levels are capped at 8 deep.</summary>
    public void ChangeListLevel(int delta)
    {
        // A numbered heading changes its heading level, as in Word: Tab makes Heading 1 Heading 2.
        var here = _document.ParagraphFormatAt(Selection.Start);
        if (here.ListFromStyle && _document.Styles.List(here.ListId) is { } headings)
        {
            var to = here.ListLevel + delta;
            if (to >= 0 && to < ListLibrary.Levels && headings.Level(to).LinkedStyle is { } style && _document.Styles.Contains(style)) ApplyStyle(style);
            return;
        }

        // An item of a definition takes its new level's kind and indent from it.
        ApplyParagraphFormat(f => !f.IsList ? f
            : _document.Styles.List(f.ListId) is { } definition ? ListNumbering.Stamp(f, definition, f.ListLevel + delta)
            : f with { ListLevel = Math.Clamp(f.ListLevel + delta, 0, 8) });
    }

    /// <summary>True when Tab should nest rather than insert a tab character.</summary>
    private bool TabShouldNest()
    {
        var (start, length) = Selection;
        if (length > 0) return _document.ParagraphFormatAt(start).IsList;

        var format = _document.ParagraphFormatAt(start);
        if (!format.IsList) return false;

        // Only at the very start of an item; further in, Tab is still a tab.
        var (index, offset) = _document.Locate(start);
        return offset == 0 && index >= 0;
    }

    /// <summary>Applies a named style to the selected paragraphs, as one undo step.</summary>
    public void ApplyStyle(string styleName)
    {
        var style = _document.Styles.Get(styleName);
        var (start, length) = Selection;

        var (fromIndex, _) = _document.Locate(start);
        var (toIndex, _) = _document.Locate(start + length);

        var spanStart = _document.StartOfParagraph(fromIndex);
        var spanEnd = _document.StartOfParagraph(toIndex) + _document.Paragraphs[toIndex].Length;
        var spanLength = spanEnd - spanStart;

        // Authoritative both ways, or a lone paragraph would keep the format
        // being rewound, and undo would not restore the one it had.
        var before = _document.Extract(spanStart, spanLength).AsAuthoritative();
        _document.ApplyStyle(start, length, style);
        var after = _document.Extract(spanStart, spanLength).AsAuthoritative();

        _document.Replace(spanStart, spanLength, before);
        Undo.Apply(_document, spanStart, spanLength, after, _caretIndex);

        SetSelectionSilently(start, start + length);

        // An empty paragraph has no text to restyle: what is typed into it
        // next takes the style's lettering instead.
        if (length == 0 && _document.Paragraphs[fromIndex].Length == 0) _pendingFormat = style.Character;

        InvalidateLayoutCache();
        RaiseSelectionChanged();
    }

    /// <summary>The style name in force at the caret.</summary>
    public string CurrentStyleName => _document.ParagraphFormatAt(Selection.Start).StyleName;

    // ========================================
    // SPELL CHECKING
    // ========================================

    private IReadOnlyList<Spelling.SpellError> _spellErrors = Array.Empty<Spelling.SpellError>();

    /// <summary>
    /// The checker, used for the right-click suggestions. The window owns it
    /// and refreshes <see cref="SpellErrors"/> on its own debounce, so the
    /// editor never blocks a keystroke on a dictionary lookup.
    /// </summary>
    public Spelling.SpellCheckService? SpellChecker { get; set; }

    /// <summary>Misspelled ranges to underline, as absolute offsets.</summary>
    public IReadOnlyList<Spelling.SpellError> SpellErrors
    {
        get => _spellErrors;
        set
        {
            _spellErrors = value;
            InvalidateVisual();
        }
    }

    /// <summary>Colour of the squiggle. Themed, so it stays visible on a dark palette.</summary>
    public static readonly StyledProperty<IBrush?> SpellErrorBrushProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(SpellErrorBrush),
            new SolidColorBrush(Color.Parse("#D13438")));

    public IBrush? SpellErrorBrush
    {
        get => GetValue(SpellErrorBrushProperty);
        set => SetValue(SpellErrorBrushProperty, value);
    }

    /// <summary>The misspelling under an offset, if any.</summary>
    public Spelling.SpellError? SpellErrorAt(int offset)
    {
        foreach (var error in _spellErrors)
        {
            if (offset >= error.Start && offset <= error.Start + error.Length) return error;
        }
        return null;
    }

    /// <summary>Replaces a misspelling with a suggestion, as one undo step.</summary>
    public void ApplySuggestion(Spelling.SpellError error, string replacement)
    {
        if (error.Start < 0 || error.Start + error.Length > _document.Length) return;

        var format = _document.CharacterFormatAt(error.Start + 1);
        SetSelectionSilently(error.Start, error.Start + error.Length);

        ReplaceSelection(DocumentFragment.FromText(
            replacement, format, _document.ParagraphFormatAt(error.Start)));
    }

    /// <summary>
    /// Underlines every misspelling with a red zigzag, drawn under the text
    /// rather than over it so descenders stay readable.
    /// </summary>
    private void DrawSpellErrors(DrawingContext context)
    {
        if (_spellErrors.Count == 0) return;

        var brush = SpellErrorBrush;
        if (brush == null) return;

        var pen = new Pen(brush, Math.Max(1, 1.1 * Zoom));

        foreach (var error in _spellErrors)
        {
            var end = error.Start + error.Length;

            foreach (var placed in _lines)
            {
                if (!OnScreen(placed.Y, placed.Y + placed.Height)) continue;

                // Only the part of the error that falls on this line.
                var from = Math.Max(error.Start, placed.AbsStart);
                var to = Math.Min(end, placed.AbsEnd);
                if (to <= from) continue;

                var innerFrom = InnerOn(placed, from);
                var innerTo = InnerOn(placed, to);
                if (innerTo <= innerFrom) continue;

                using (context.PushClip(placed.Clip))
                {
                    foreach (var bounds in placed.Line.GetTextBounds(innerFrom, innerTo - innerFrom))
                    {
                        var rect = bounds.Rectangle;
                        DrawSquiggle(
                            context, pen,
                            placed.X + rect.X,
                            placed.X + rect.Right,
                            placed.Y + placed.Height - 1);
                    }
                }
            }
        }
    }

    /// <summary>A zigzag along the baseline, the conventional misspelling mark.</summary>
    private void DrawSquiggle(DrawingContext context, IPen pen, double x1, double x2, double y)
    {
        var period = Math.Max(3, 3 * Zoom);
        var amplitude = Math.Max(1, 1.2 * Zoom);

        var up = true;
        for (var x = x1; x < x2; x += period)
        {
            var nextX = Math.Min(x + period, x2);
            context.DrawLine(
                pen,
                new Point(x, up ? y : y - amplitude),
                new Point(nextX, up ? y - amplitude : y));
            up = !up;
        }
    }

    // ========================================
    // IMAGES
    // ========================================

    /// <summary>The picture at the caret, or the one selected. Null otherwise.</summary>
    public ImageContent? CurrentImage
    {
        get
        {
            var (start, length) = Selection;

            // A selected image, or the one immediately left of the caret — the
            // position the caret lands in after inserting one.
            if (length == 1) return _document.ImageAt(start);
            if (length == 0 && start > 0) return _document.ImageAt(start - 1);
            return null;
        }
    }

    /// <summary>Offset of the picture <see cref="CurrentImage"/> refers to.</summary>
    private int? CurrentImageOffset
    {
        get
        {
            var (start, length) = Selection;
            if (length == 1 && _document.ImageAt(start) != null) return start;
            if (length == 0 && start > 0 && _document.ImageAt(start - 1) != null) return start - 1;
            return null;
        }
    }

    /// <summary>
    /// Inserts a picture at the caret, scaled down if it would overrun the text
    /// column — the commonest way to end up with an image running off the page.
    /// </summary>
    public void InsertImage(ImageContent image)
    {
        var available = Paginated
            ? PageSetup.ContentWidth
            : Math.Max(72, (Bounds.Width - PadLeft - PadRight) / Scale);

        var fitted = image.FitTo(available);
        var format = Hyperlinks.ForTyping(_document, Selection.Start, _pendingFormat ?? _document.CharacterFormatAt(Selection.Start));

        ReplaceSelection(new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForImage(fitted, format) },
                          _document.ParagraphFormatAt(Selection.Start)),
        }));
    }

    /// <summary>Resizes the current picture in place, as one undo step.</summary>
    public bool ResizeCurrentImage(double width, double height, bool keepAspect) =>
        ReplaceCurrentImage(image => image.Resized(width, height, keepAspect));

    /// <summary>Changes how text flows around the current picture, as one undo step.</summary>
    public bool SetCurrentImageWrap(ImageWrap wrap) =>
        ReplaceCurrentImage(image => image with { Wrap = wrap });

    /// <summary>Changes how closely text follows the current picture, as one undo step.</summary>
    public bool SetCurrentImageWrapStyle(ImageWrapStyle style) =>
        ReplaceCurrentImage(image => image with { WrapStyle = style });

    /// <summary>Any change to the current picture, as one undo step.</summary>
    public bool ChangeCurrentImage(Func<ImageContent, ImageContent> change) => ReplaceCurrentImage(change);

    /// <summary>
    /// Swaps the current picture for a changed one.
    ///
    /// Expressed as a one-character replacement, so resizing and re-wrapping
    /// ride the undo stack like any other edit rather than needing their own
    /// history.
    /// </summary>
    private bool ReplaceCurrentImage(Func<ImageContent, ImageContent> change)
    {
        var offset = CurrentImageOffset;
        if (offset == null) return false;

        var image = _document.ImageAt(offset.Value);
        if (image == null) return false;

        var format = _document.CharacterFormatAt(offset.Value + 1);
        var fragment = new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForImage(change(image), format) },
                          _document.ParagraphFormatAt(offset.Value)),
        });

        Undo.Apply(_document, offset.Value, 1, fragment, _caretIndex);

        SetSelectionSilently(offset.Value, offset.Value + 1);
        InvalidateLayoutCache();
        RaiseTextChanged();
        RaiseSelectionChanged();
        return true;
    }

    // ========================================
    // EQUATIONS
    // ========================================

    /// <summary>Raised when an equation is double-clicked: the window opens it for editing.</summary>
    public event Action? EquationActivated;

    /// <summary>
    /// The equation the selection or caret is on: selected alone, or with the
    /// caret just after it (or, failing that, just before it).
    /// </summary>
    public EquationContent? CurrentEquation => CurrentEquationOffset is { } at ? _document.EquationAt(at) : null;

    private int? CurrentEquationOffset
    {
        get
        {
            var (start, length) = Selection;
            if (length == 1 && _document.EquationAt(start) != null) return start;
            if (length != 0) return null;
            if (start > 0 && _document.EquationAt(start - 1) != null) return start - 1;
            if (_document.EquationAt(start) != null) return start;
            return null;
        }
    }

    /// <summary>
    /// Inserts an equation at the caret, replacing any selection, in the
    /// formatting there. A display equation gets a centred paragraph of its
    /// own, splitting the one it lands in, as LaTeX's \[ … \] would.
    /// </summary>
    public void InsertEquation(EquationContent equation)
    {
        var format = Hyperlinks.ForTyping(_document, Selection.Start, _pendingFormat ?? _document.CharacterFormatAt(Selection.Start));
        var run = Run.ForEquation(equation, format);
        var paragraphFormat = _document.ParagraphFormatAt(Selection.Start);

        if (!equation.Display)
        {
            ReplaceSelection(new DocumentFragment(new[] { new Paragraph(new[] { run }, paragraphFormat) }));
            return;
        }

        var (start, length) = Selection;
        var (index, inner) = _document.Locate(start);
        var paragraph = _document.Paragraphs[index];
        var textBefore = inner > 0;
        var textAfter = inner + length < paragraph.Length && _document.Locate(start + length).Index == index;

        // Its own paragraph, centred; the text either side keeps its own.
        var own = paragraphFormat with { Alignment = ParagraphAlignment.Center, BreakBefore = textBefore ? BreakKind.None : paragraphFormat.BreakBefore };
        var parts = new List<Paragraph>();
        if (textBefore) parts.Add(new Paragraph(Array.Empty<Run>(), paragraphFormat));
        parts.Add(new Paragraph(new[] { run }, own));
        if (textAfter) parts.Add(new Paragraph(Array.Empty<Run>(), paragraphFormat with { BreakBefore = BreakKind.None }));

        var fragment = new DocumentFragment(parts).AsAuthoritative();
        Undo.Apply(_document, start, length, fragment, _caretIndex);

        // The caret after the equation, in its paragraph.
        var at = _document.StartOfParagraph(index + (textBefore ? 1 : 0)) + 1;
        SetSelectionSilently(at, at);
        InvalidateLayoutCache();
        RaiseTextChanged();
        RaiseSelectionChanged();
    }

    /// <summary>Selects the current equation alone, so what follows replaces it.</summary>
    public bool SelectCurrentEquation()
    {
        if (CurrentEquationOffset is not { } offset) return false;
        SetSelection(offset, offset + 1);
        return true;
    }

    /// <summary>Replaces the current equation with an edited one, keeping its formatting, as one undo step.</summary>
    public bool ReplaceCurrentEquation(EquationContent equation)
    {
        if (CurrentEquationOffset is not { } offset) return false;

        var format = _document.CharacterFormatAt(offset + 1);
        var fragment = new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForEquation(equation, format) }, _document.ParagraphFormatAt(offset)),
        });

        Undo.Apply(_document, offset, 1, fragment, _caretIndex);

        SetSelectionSilently(offset, offset + 1);
        InvalidateLayoutCache();
        RaiseTextChanged();
        RaiseSelectionChanged();
        return true;
    }

    // ========================================
    // FOOTNOTES AND ENDNOTES
    // ========================================

    /// <summary>Raised when a note's reference is double-clicked: the window opens the note.</summary>
    public event Action? NoteActivated;

    /// <summary>The note whose reference the selection or caret is on: selected alone, just after it, or just before it.</summary>
    public NoteContent? CurrentNote => CurrentNoteOffset is { } at ? _document.NoteAt(at) : null;

    /// <summary>The number the current note shows, as of the last layout.</summary>
    public string? CurrentNoteMarker => CurrentNote is { } note && _noteMarkers.TryGetValue(note, out var marker) ? marker : null;

    /// <summary>What a note's reference shows, as of the last layout; null for one not in the document.</summary>
    public string? MarkerOf(NoteContent note) => _noteMarkers.TryGetValue(note, out var marker) ? marker : null;

    private int? CurrentNoteOffset
    {
        get
        {
            var (start, length) = Selection;
            if (length == 1 && _document.NoteAt(start) != null) return start;
            if (length != 0) return null;
            if (start > 0 && _document.NoteAt(start - 1) != null) return start - 1;
            if (_document.NoteAt(start) != null) return start;
            return null;
        }
    }

    /// <summary>
    /// Inserts a note's reference at the caret, replacing any selection, in
    /// the formatting there; the caret goes after it, as one undo step.
    /// </summary>
    public void InsertNote(NoteContent note)
    {
        var format = Hyperlinks.ForTyping(_document, Selection.Start, _pendingFormat ?? _document.CharacterFormatAt(Selection.Start));
        ReplaceSelection(new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForNote(note, format) }, _document.ParagraphFormatAt(Selection.Start)),
        }));
    }

    /// <summary>Replaces the current note's text, keeping its reference where it is and its formatting, as one undo step.</summary>
    public bool ReplaceCurrentNote(NoteContent note)
    {
        if (CurrentNoteOffset is not { } offset) return false;

        var format = _document.CharacterFormatAt(offset + 1);
        var fragment = new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForNote(note, format) }, _document.ParagraphFormatAt(offset)),
        });

        Undo.Apply(_document, offset, 1, fragment, _caretIndex);

        SetSelectionSilently(offset, offset + 1);
        InvalidateLayoutCache();
        RaiseTextChanged();
        RaiseSelectionChanged();
        return true;
    }

    /// <summary>A note's text as set on the page: its number raised, then its paragraphs, wrapped to the width.</summary>
    private sealed class NoteBlock
    {
        public NoteContent Note = null!;
        public List<TextLayout> Layouts = new();
        public double Height;
        public int Page = -1;
        public Rect Bounds;

        /// <summary>
        /// The column whose foot a footnote stands at, in a section of more than
        /// one, as Word sets them; -1 for the page's whole width.
        /// </summary>
        public int Column = -1;
        public double SlotX, SlotWidth;

        /// <summary>Where its reference stands in the text, for a double-click on the note to find it.</summary>
        public int Offset;

        /// <summary>The first endnote draws the rule above the notes, as a page's footnotes do.</summary>
        public bool RuleAbove;

        /// <summary>
        /// The note's number, drawn raised over the room kept for it in the
        /// first line: a text layout will not raise a run of its own.
        /// </summary>
        public TextLayout? Marker;
        public double MarkerRaise;

        /// <summary>The note's links: which of its layouts, where in that layout's text, and the address.</summary>
        public List<(int Layout, int Start, int Length, string Address)> Links = new();
    }

    /// <summary>Footnotes and endnotes as placed by the last page layout.</summary>
    private readonly List<NoteBlock> _noteBlocks = new();

    /// <summary>
    /// Per page, and column (-1 for the page's width): the height its
    /// footnotes take at the foot, rule included.
    /// </summary>
    private readonly Dictionary<(int Page, int Column), double> _noteRoom = new();

    /// <summary>Space for the rule above a page's footnotes, in points.</summary>
    private const double NoteRuleSpace = 12;

    /// <summary>
    /// Lays out a note's text to a width: its number small and raised, a
    /// space, then its runs in their own formatting; each paragraph wraps.
    /// </summary>
    private NoteBlock LayOutNote(NoteContent note, int offset, double width)
    {
        var scale = Scale;
        var block = new NoteBlock { Note = note, Offset = offset };
        var marker = _noteMarkers.TryGetValue(note, out var m) ? m : "*";

        TextRunProperties Properties(CharacterFormat f, bool raised = false) => new GenericTextRunProperties(
            typeface: TypefaceFor(f),
            fontRenderingEmSize: f.FontSize * scale * (raised ? NoteReferenceRun.SizeShare : 1),
            textDecorations: raised ? null : DecorationsFor(LinkShown(f)),
            foregroundBrush: BrushFor(raised ? f : LinkShown(f)),
            backgroundBrush: raised ? null : HighlightFor(f),
            baselineAlignment: raised ? BaselineAlignment.Superscript : BaselineAlignment.Baseline,
            cultureInfo: CultureInfo.CurrentCulture);

        for (var k = 0; k < note.Paragraphs.Count; k++)
        {
            var paragraph = note.Paragraphs[k];
            var first = paragraph.Runs.FirstOrDefault()?.Format ?? note.Paragraphs.SelectMany(p => p.Runs).FirstOrDefault()?.Format ?? CharacterFormat.Default;
            var text = new StringBuilder();
            var spans = new List<ValueSpan<TextRunProperties>>();

            void Add(string s, TextRunProperties properties)
            {
                if (s.Length == 0) return;
                spans.Add(new ValueSpan<TextRunProperties>(text.Length, s.Length, properties));
                text.Append(s);
            }

            if (k == 0)
            {
                // Room for the number, kept by an invisible copy of it; the number itself is drawn raised.
                var room = Properties(first, raised: true);
                Add(marker, new GenericTextRunProperties(room.Typeface, room.FontRenderingEmSize, foregroundBrush: Brushes.Transparent, cultureInfo: CultureInfo.CurrentCulture));
                block.Marker = new TextLayout(marker, room.Typeface, room.FontRenderingEmSize, BrushFor(first));
                block.MarkerRaise = first.FontSize * scale * NoteReferenceRun.RaiseShare;
                Add(" ", Properties(first));
            }
            foreach (var run in paragraph.Runs)
            {
                var s = run.Equation is { } equation ? "$" + equation.Latex + "$"
                      : run.IsObject ? ""
                      : run.Text.Replace(TextDocument.LineBreak, '\n');
                if (run.Format.Link is { } address && s.Length > 0) block.Links.Add((block.Layouts.Count, text.Length, s.Length, address));
                Add(s, Properties(run.Format));
            }
            if (text.Length == 0) Add("​", Properties(first));

            var layout = new TextLayout(text.ToString(), TypefaceFor(first), first.FontSize * scale, BrushFor(first),
                textWrapping: TextWrapping.Wrap, maxWidth: Math.Max(20, width), textStyleOverrides: spans);
            block.Layouts.Add(layout);
            block.Height += layout.Height;
        }
        return block;
    }

    /// <summary>The footnotes whose references stand in [from, to) of a paragraph, with their offsets in it.</summary>
    private static List<(int Inner, NoteContent Note)>? FootnotesIn(Paragraph paragraph, int from, int to)
    {
        List<(int, NoteContent)>? found = null;
        var pos = 0;
        foreach (var run in paragraph.Runs)
        {
            if (pos >= to) break;
            if (run.Note is { Kind: NoteKind.Footnote } note && pos >= from) (found ??= new()).Add((pos, note));
            pos += run.Length;
        }
        return found;
    }

    /// <summary>The footnotes in a band of a table's rows, nested tables' included, with their offsets.</summary>
    private IEnumerable<(int Offset, NoteContent Note)> BandFootnotes(TableRegion region, int firstRow, int rowCount)
    {
        for (var i = region.FirstParagraph; i <= region.LastParagraph; i++)
        {
            var paragraph = Laid[i];
            if (paragraph.Format.Cell is not { } cell || cell.Row < firstRow || cell.Row >= firstRow + rowCount) continue;
            if (FootnotesIn(paragraph, 0, int.MaxValue) is not { } found) continue;
            var start = _paras[i].Start;
            foreach (var (inner, note) in found) yield return (start + inner, note);
        }
    }

    /// <summary>Draws a page's footnotes at its foot and any endnotes placed on it, each under its short rule.</summary>
    private void DrawNotes(DrawingContext context, int pageIndex)
    {
        if (_noteBlocks.Count == 0 || pageIndex < 0 || pageIndex >= _pages.Count) return;
        var page = _pages[pageIndex];
        var pen = new Pen(Foreground ?? Brushes.Black, Math.Max(0.5, 0.5 * Scale));
        var footnotesDrawn = new HashSet<int>();   // the columns whose rule is drawn

        foreach (var block in _noteBlocks)
        {
            if (block.Page != pageIndex) continue;

            var footnote = block.Note.Kind == NoteKind.Footnote;
            if ((footnote && footnotesDrawn.Add(block.Column)) || block.RuleAbove)
            {
                var ruleY = block.Bounds.Y - NoteRuleSpace * Scale / 2;
                var ruleWidth = Math.Min(page.Content.Width / 3, block.Bounds.Width);
                context.DrawLine(pen, new Point(block.Bounds.X, ruleY), new Point(block.Bounds.X + ruleWidth, ruleY));
            }

            var y = block.Bounds.Y;
            foreach (var layout in block.Layouts)
            {
                layout.Draw(context, new Point(block.Bounds.X, y));
                y += layout.Height;
            }

            // The number, raised over the room kept for it on the first line.
            if (block.Marker != null && block.Layouts.Count > 0 && block.Layouts[0].TextLines.Count > 0)
            {
                var baseline = block.Bounds.Y + block.Layouts[0].TextLines[0].Baseline;
                block.Marker.Draw(context, new Point(block.Bounds.X, baseline - block.MarkerRaise - block.Marker.Baseline));
            }
        }
    }

    // ========================================
    // TABLES
    // ========================================

    /// <summary>The table containing the caret, or null.</summary>
    public TableRegion? CurrentTable => _document.TableAt(Selection.Start);

    /// <summary>
    /// The caret's cell within <see cref="CurrentTable"/>, spans included, or
    /// null. Read back through the region rather than straight off the
    /// paragraph, so it is the span layout actually used.
    /// </summary>
    public TableCellRef? CurrentCell => CellAtOffset(Selection.Start);

    private TableCellRef? CellAtOffset(int offset)
    {
        var region = _document.TableAt(offset);
        var tagged = region == null ? null : _document.ParagraphFormatAt(offset).TableLevelAt(region.Depth)?.Cell;
        if (tagged == null) return null;
        return region!.CellAt(tagged.Row, tagged.Column);
    }

    /// <summary>
    /// The block of cells the selection reaches, from the cell holding its
    /// start to the cell holding its last character, or null when the
    /// selection does not lie within one table. Bounds are inclusive.
    /// </summary>
    private (TableRegion Region, int Top, int Left, int Bottom, int Right)? SelectedCellBlock()
    {
        var (start, length) = Selection;
        var region = _document.TableAt(start);
        if (region == null) return null;

        var last = Math.Max(start, start + length - 1);
        if (_document.TableAt(last) is not { } other || other.FirstParagraph != region.FirstParagraph)
            return null;

        var from = CellAtOffset(start);
        var to = CellAtOffset(last);
        if (from == null || to == null) return null;

        return (region,
                Math.Min(from.Row, to.Row), Math.Min(from.Column, to.Column),
                Math.Max(from.LastRow, to.LastRow), Math.Max(from.LastColumn, to.LastColumn));
    }

    /// <summary>Whether Merge Cells has more than one cell to work with.</summary>
    public bool CanMergeSelection =>
        SelectedCellBlock() is { } block &&
        block.Region.Enclose(block.Top, block.Left, block.Bottom, block.Right)
            is var (top, left, bottom, right) &&
        block.Region.CellAt(top, left) is { } corner &&
        !(corner.LastRow >= bottom && corner.LastColumn >= right);

    /// <summary>
    /// Merges the cells the selection reaches into one, as a single undo step,
    /// and leaves the caret in it.
    /// </summary>
    public bool MergeSelectedCells()
    {
        if (SelectedCellBlock() is not { } block) return false;

        var (top, left, bottom, right) =
            block.Region.Enclose(block.Top, block.Left, block.Bottom, block.Right);

        var merged = TableOperations.MergeCells(
            block.Region, _document.Paragraphs, top, left, bottom, right);
        if (merged == null) return false;

        ReshapeTable(_ => merged, (top, left));
        return true;
    }

    /// <summary>Whether the caret's cell can be split into rows × columns.</summary>
    public bool CanSplitCurrentCell(int rows, int columns) =>
        CurrentTable is { } region && CurrentCell is { } cell &&
        TableOperations.CanSplit(region, cell, rows, columns);

    /// <summary>Splits the caret's cell, as one undo step, leaving the caret in its first part.</summary>
    public bool SplitCurrentCell(int rows, int columns)
    {
        var region = CurrentTable;
        var cell = CurrentCell;
        if (region == null || cell == null) return false;

        // Widths become concrete when a column is divided. Resolve them against
        // the page's text column, not the draft window: the window's width is
        // a viewing choice, and would otherwise be frozen into the document.
        var split = TableOperations.SplitCell(
            region, _document.Paragraphs, cell, rows, columns, PageSetup.ContentWidth);
        if (split == null) return false;

        ReshapeTable(_ => split, (cell.Row, cell.Column));
        return true;
    }

    public void InsertTable(int rows, int columns)
    {
        var fragment = TableOperations.BuildTable(
            TableOperations.NextTableId(_document), rows, columns);

        // In a table cell the new one nests there, a level deeper.
        fragment = TableOperations.NestIn(fragment, _document.ParagraphFormatAt(Selection.Start));

        ReplaceSelection(fragment);

        // Land the caret in the first cell rather than after the table.
        var table = _document.TableAt(_caretIndex - fragment.Length + 1)
                    ?? _document.Tables().LastOrDefault();

        if (table != null)
        {
            var first = table.Cell(0, 0).FirstOrDefault();
            var at = _document.StartOfParagraph(first);
            SetSelection(at, at);
        }
    }

    /// <summary>
    /// Runs a structural change against the caret's table, as one undo step.
    /// With <paramref name="landIn"/>, the caret goes to the start of that cell
    /// afterwards rather than the end of the table.
    /// </summary>
    private void ReshapeTable(Func<TableRegion, DocumentFragment> reshape,
                              (int Row, int Column)? landIn = null)
    {
        var region = CurrentTable;
        if (region == null) return;

        var (start, length) = _document.SpanOf(region);
        var fragment = reshape(region);

        var caret = Undo.Apply(_document, start, length, fragment, _caretIndex);

        if (landIn is var (row, column) &&
            _document.TableAt(start) is { } reshaped &&
            reshaped.Cell(row, column) is { Count: > 0 } paragraphs)
        {
            caret = _document.StartOfParagraph(paragraphs[0]);
        }

        SetSelectionSilently(Math.Min(caret, _document.Length), Math.Min(caret, _document.Length));
        InvalidateLayoutCache();
        RaiseTextChanged();
        RaiseSelectionChanged();
    }

    public void InsertTableRow(bool below)
    {
        var cell = CurrentCell;
        if (cell == null) return;

        // Below a tall cell means below all of it.
        var at = below ? cell.LastRow + 1 : cell.Row;

        ReshapeTable(region => TableOperations.InsertRow(region, _document.Paragraphs, at));
    }

    /// <summary>Deletes every row the caret's cell spans.</summary>
    public void DeleteTableRow()
    {
        var cell = CurrentCell;
        if (cell == null) return;

        ReshapeTable(region => TableOperations.DeleteRow(
            region, _document.Paragraphs, cell.Row, cell.RowSpan));
    }

    public void InsertTableColumn(bool after)
    {
        var cell = CurrentCell;
        if (cell == null) return;
        var at = after ? cell.LastColumn + 1 : cell.Column;

        ReshapeTable(region => TableOperations.InsertColumn(region, _document.Paragraphs, at));
    }

    /// <summary>Deletes every column the caret's cell spans.</summary>
    public void DeleteTableColumn()
    {
        var cell = CurrentCell;
        if (cell == null) return;

        ReshapeTable(region => TableOperations.DeleteColumn(
            region, _document.Paragraphs, cell.Column, cell.ColumnSpan));
    }

    public void DeleteTable()
    {
        var region = CurrentTable;
        if (region == null) return;

        // One plain paragraph in its place — in the cell the table was nested
        // in, if it was. Authoritative, or it would keep the table's tagging.
        var (start, length) = _document.SpanOf(region);
        var empty = new DocumentFragment(new[]
        {
            new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default.WithTableLevels(region.Outer)),
        }) { FormatIsAuthoritative = true };
        var caret = Undo.Apply(_document, start, length, empty, _caretIndex);

        SetSelectionSilently(caret, caret);
        InvalidateLayoutCache();
        RaiseTextChanged();
        RaiseSelectionChanged();
    }

    /// <summary>Applies a table-wide format change, as one undo step.</summary>
    public void UpdateTableFormat(Func<TableFormat, TableFormat> transform)
    {
        // Only the format changes, never the text, so the selection stays
        // where it was rather than landing at the end of the table.
        var (anchor, caret) = (_anchorIndex, _caretIndex);
        ReshapeTable(region => TableOperations.WithFormat(
            region, _document.Paragraphs, transform(region.Format)));
        SetSelectionSilently(anchor, caret);
        RaiseSelectionChanged();
    }

    /// <summary>
    /// Moves to the next or previous cell, the way Tab does in every table.
    /// Tabbing past the last cell adds a row, which is how tables grow.
    /// </summary>
    public bool MoveToAdjacentCell(int direction)
    {
        var region = CurrentTable;
        var cell = CurrentCell;
        if (region == null || cell == null) return false;

        // Reading order, with the positions a merge covers left out.
        var cells = region.Cells().ToList();
        var index = cells.IndexOf(cell) + direction;

        if (index < 0)
        {
            // Before the first cell: step out to whatever precedes the table.
            var before = Math.Max(0, _document.StartOfParagraph(region.FirstParagraph) - 1);
            SetSelection(before, before);
            return true;
        }

        if (index >= cells.Count)
        {
            // Always a whole new last row, whatever the old last row spans.
            var rows = region.RowCount;
            ReshapeTable(r => TableOperations.InsertRow(r, _document.Paragraphs, rows));
            var grown = CurrentTable ?? _document.TableAt(_caretIndex);
            if (grown == null) return true;

            SelectCell(grown, grown.RowCount - 1, 0);
            return true;
        }

        SelectCell(region, cells[index].Row, cells[index].Column);
        return true;
    }

    /// <summary>Moves the caret into a cell, selecting its text the way Tab does.</summary>
    private void SelectCell(TableRegion region, int row, int column)
    {
        var paragraphs = region.Cell(row, column);
        if (paragraphs.Count == 0) return;

        var start = _document.StartOfParagraph(paragraphs[0]);
        var last = paragraphs[^1];
        var end = _document.StartOfParagraph(last) + _document.Paragraphs[last].Length;

        SetSelection(start, end);
    }

    /// <summary>
    /// Up/Down inside a table move between rows in the same column, rather than
    /// following document order into the next cell along.
    /// </summary>
    private int? OffsetInAdjacentRow(int direction)
    {
        var region = CurrentTable;
        var cell = CurrentCell;
        if (region == null || cell == null) return null;

        var line = LocateCaretLine();
        if (line < 0) return null;

        // Only leave the cell from its first or last line.
        var atEdge = direction < 0 ? IsFirstLineOfParagraph(line) : IsLastLineOfParagraph(line);
        if (!atEdge) return null;

        // Step clear of a tall cell, then into whichever cell owns the column there.
        var row = direction < 0 ? cell.Row - 1 : cell.LastRow + 1;
        if (region.CellAt(row, cell.Column) is not { } owner) return null;

        var target = region.Cell(owner.Row, owner.Column);
        if (target.Count == 0) return null;

        var paragraph = direction < 0 ? target[^1] : target[0];
        return _document.StartOfParagraph(paragraph);
    }

    /// <summary>Backspace / Delete. A collapsed caret removes one character in the given direction.</summary>
    public void DeleteSelectionOr(int direction)
    {
        var (start, length) = Selection;

        // A page or column break goes before the paragraphs it separates do.
        if (length == 0 && BreakAtCaret(direction) is var broken and >= 0)
        {
            var caret = _caretIndex;
            ApplyParagraphFormatSpan(_document.StartOfParagraph(broken), 0, f => f with { BreakBefore = BreakKind.None });
            SetSelection(caret, caret);
            return;
        }

        if (length == 0)
        {
            if (direction < 0)
            {
                if (start == 0) return;
                start -= 1;
            }
            else
            {
                if (start >= _document.Length) return;
            }
            length = 1;
            SetSelection(start, start + length);
            _backspacing = direction < 0;
        }

        try { ReplaceSelection(DocumentFragment.Empty); }
        finally { _backspacing = false; }
    }

    /// <summary>
    /// Applies a character-format change: to the selection if there is one,
    /// otherwise to whatever gets typed next.
    /// </summary>
    public void ApplyCharacterFormat(Func<CharacterFormat, CharacterFormat> transform)
    {
        var (start, length) = Selection;

        if (length == 0)
        {
            _pendingFormat = transform(CurrentFormat);
            RaiseSelectionChanged();
            return;
        }

        // Captured as a fragment replace so the change is undoable and restores
        // the exact original runs.
        var before = _document.Extract(start, length);
        _document.MapCharacterFormat(start, length, transform);
        var after = _document.Extract(start, length);

        _document.Replace(start, length, before);
        Undo.Apply(_document, start, length, after, _caretIndex);

        SetSelectionSilently(start, start + length);
        InvalidateLayoutCache();
        RaiseSelectionChanged();
    }

    /// <summary>
    /// Changes the case of the selection, or with none of the word at the
    /// caret, as one undo step, every run keeping its formatting. False when
    /// there was nothing to change.
    /// </summary>
    public bool ChangeCase(CaseChange change)
    {
        var (start, length) = Selection;
        if (length == 0)
        {
            (start, length) = WordToPaint(_caretIndex);
            if (length == 0) return false;
        }

        var text = _document.GetText(start, length);
        var before = start == 0 ? "" : _document.GetText(Math.Max(0, start - 80), Math.Min(80, start));
        var letters = Lettering.ChangeCase(text, change, before);
        if (letters == text) return false;

        var old = _document.Extract(start, length);
        _document.ReplaceLetters(start, letters);
        var changed = _document.Extract(start, length);

        _document.Replace(start, length, old);
        Undo.Apply(_document, start, length, changed, _caretIndex);

        SetSelectionSilently(start, start + length);
        InvalidateLayoutCache();
        RaiseSelectionChanged();
        return true;
    }

    public void ApplyParagraphFormat(Func<ParagraphFormat, ParagraphFormat> transform)
    {
        var (start, length) = Selection;
        ApplyParagraphFormatSpan(start, length, transform);
    }

    /// <summary>A paragraph-format change to the paragraphs a range touches, as one undo step.</summary>
    private void ApplyParagraphFormatSpan(int start, int length, Func<ParagraphFormat, ParagraphFormat> transform)
    {
        // Paragraph formatting spans whole paragraphs, so the undo entry has to
        // cover them entirely rather than just the selected characters.
        var (fromIndex, _) = _document.Locate(start);
        var (toIndex, _) = _document.Locate(start + length);

        var spanStart = _document.StartOfParagraph(fromIndex);
        var spanEnd = _document.StartOfParagraph(toIndex) + _document.Paragraphs[toIndex].Length;
        var spanLength = spanEnd - spanStart;

        // Authoritative both ways: see ApplyStyle.
        var before = _document.Extract(spanStart, spanLength).AsAuthoritative();
        _document.MapParagraphFormat(start, length, transform);
        var after = _document.Extract(spanStart, spanLength).AsAuthoritative();

        _document.Replace(spanStart, spanLength, before);
        Undo.Apply(_document, spanStart, spanLength, after, _caretIndex);

        SetSelectionSilently(start, start + length);
        InvalidateLayoutCache();
        RaiseSelectionChanged();
    }

    private void SetSelectionSilently(int anchor, int caret)
    {
        var length = _document.Length;
        _anchorIndex = Math.Clamp(anchor, 0, length);
        _caretIndex = Math.Clamp(caret, 0, length);
        InvalidateSelectionCache();
    }

    /// <summary>
    /// Replaces each span (in document order, not overlapping) as one undoable
    /// edit, keeping the formatting at each. Replacing back-to-front keeps the
    /// offsets from the forward scan valid as the text shifts. A replacement
    /// with a paragraph mark in it makes paragraphs like the one it is in.
    /// </summary>
    public int ReplaceSpans(IReadOnlyList<TextReplacement> replacements, Func<NoteContent, NoteContent?>? notes = null)
    {
        var wholeLength = _document.Length;
        var matches = replacements.Where(r => r.Start >= 0 && r.Length >= 0 && r.Start + r.Length <= wholeLength).ToList();
        if (matches.Count == 0 && notes == null) return 0;

        var before = _document.Extract(0, wholeLength);

        for (var i = matches.Count - 1; i >= 0; i--)
        {
            var (at, length, replacement, given, keep) = matches[i];
            var newLength = replacement.Length;
            if (keep)
            {
                // Replace with formatting and nothing typed: the text stays, given the format (Phase 62.2).
                if (given != null) _document.MapCharacterFormat(at, length, given.Apply);
                newLength = length;
            }
            else
            {
                var format = _document.CharacterFormatAt(at + 1);
                if (given != null) format = given.Apply(format);
                // Tracked, when the document tracks changes, as any other edit is.
                var edit = EditFor(at, length, DocumentFragment.FromText(replacement, format, _document.ParagraphFormatAt(at)));
                _document.Replace(edit.Start, edit.Length, edit.Fragment);
            }
            // A style to replace with is its paragraphs'.
            if (given?.StyleName is { } style && _document.Styles.Contains(style))
                _document.ApplyStyle(at, Math.Max(0, newLength), _document.Styles.Get(style));
        }

        // The notes' own replacements (Phase 62.3): each note's mark given the note as changed, in the same step.
        if (notes != null)
            foreach (var (offset, note) in _document.Notes().Reverse().ToList())
                if (notes(note) is { } changed)
                    _document.Replace(offset, 1, new DocumentFragment(new[] { new Paragraph(new[] { Run.ForNote(changed, _document.CharacterFormatAt(offset + 1)) }) }));

        var after = _document.Extract(0, _document.Length);

        // Rewind, then re-apply through the undo stack so it lands as one entry.
        _document.Replace(0, _document.Length, before);
        Undo.Apply(_document, 0, wholeLength, after, _caretIndex);

        var caret = Math.Min(_caretIndex, _document.Length);
        SetSelectionSilently(caret, caret);
        InvalidateLayoutCache();
        RaiseSelectionChanged();

        return matches.Count;
    }

    public void PerformUndo()
    {
        var caret = Undo.Undo(_document);
        if (caret < 0) return;
        SetSelectionSilently(caret, caret);
        InvalidateLayoutCache();
        if (Undo.LastWasSectionEdit) PageSetupChanged?.Invoke(this, EventArgs.Empty);
        RaiseSelectionChanged();
        BringCaretIntoView();
    }

    public void PerformRedo()
    {
        var caret = Undo.Redo(_document);
        if (caret < 0) return;
        SetSelectionSilently(caret, caret);
        InvalidateLayoutCache();
        if (Undo.LastWasSectionEdit) PageSetupChanged?.Invoke(this, EventArgs.Empty);
        RaiseSelectionChanged();
        BringCaretIntoView();
    }

    // ========================================
    // CLIPBOARD
    // ========================================

    /// <summary>The clipboard's name for RTF, as Windows and Word know it.</summary>
    public const string RtfFormat = "Rich Text Format";

    /// <summary>The clipboard's name for HTML (Windows' CF_HTML).</summary>
    public const string HtmlFormat = "HTML Format";

    /// <summary>
    /// A document as RTF, for copying to other programs; set by the app, whose
    /// RTF writer the editor does not carry. No RTF is offered while unset.
    /// </summary>
    public static Func<TextDocument, string>? RtfWriter { get; set; }

    /// <summary>
    /// The clipboard's RTF as a fragment to paste into a document; set by the
    /// app, whose RTF reader the editor does not carry. Null for none.
    /// </summary>
    public static Func<byte[], TextDocument, DocumentFragment?>? RtfReader { get; set; }

    public async Task CopyAsync()
    {
        var (start, length) = Selection;
        if (length == 0) return;

        _internalClipboard = _document.Extract(start, length);

        // Other programs get each caption's number as it shows here; #Writer's own paste keeps them counting.
        var outward = WithCaptionNumbers(_internalClipboard, start);

        // Other programs see a line break as a new line, and an equation as its LaTeX.
        _internalClipboardText = PlainText(outward).Replace(TextDocument.LineBreak, '\n');

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;

        // And the same as rich text, RTF and HTML, for programs that take it.
        var data = new DataObject();
        data.Set(DataFormats.Text, _internalClipboardText);
        foreach (var (format, bytes) in RichCopy(outward)) data.Set(format, bytes);
        await clipboard.SetDataObjectAsync(data);
    }

    /// <summary>A copied stretch with each caption's number as the text it shows, counted from where the stretch starts in the document.</summary>
    private DocumentFragment WithCaptionNumbers(DocumentFragment fragment, int start)
    {
        if (!fragment.Paragraphs.Any(p => p.Runs.Any(r => r.IsSequence))) return fragment;
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var run in _document.Extract(0, start).Paragraphs.SelectMany(p => p.Runs))
            if (run.Sequence is { } before) counts[Captions.FieldLabel(before.Label)] = counts.GetValueOrDefault(Captions.FieldLabel(before.Label)) + 1;
        var paragraphs = fragment.Paragraphs.Select(p => new Paragraph(p.Runs.Select(r =>
        {
            if (r.Sequence is not { } sequence) return r;
            var key = Captions.FieldLabel(sequence.Label);
            counts[key] = counts.GetValueOrDefault(key) + 1;
            return new Run(PageNumbering.Format(counts[key], sequence.Format), r.Format);
        }).ToList(), p.Format)).ToList();
        return new DocumentFragment(paragraphs);
    }

    /// <summary>
    /// A fragment as rich text for other programs: RTF (when the app has said
    /// how) and HTML. A cross-reference goes as the words it shows here, since
    /// its heading may not go with it; the last paragraph's mark is left off,
    /// so pasting part of a paragraph starts no new one.
    /// </summary>
    public IEnumerable<(string Format, byte[] Data)> RichCopy(DocumentFragment fragment)
    {
        var paragraphs = fragment.Paragraphs.Select(p => p.Runs.Any(r => r.IsCrossRef)
            ? new Paragraph(p.Runs.Select(r => r.CrossRef is { } reference ? new Run(ShownCrossRef(p, reference), r.Format) : r).ToList(), p.Format)
            : p).ToList();
        var copied = new TextDocument(paragraphs) { Styles = _document.Styles };

        if (RtfWriter != null)
        {
            byte[]? rtf = null;
            try { rtf = Encoding.ASCII.GetBytes(RtfWriter(copied)); }
            catch (Exception exception) when (exception is not OutOfMemoryException) { /* the text and HTML still go */ }
            if (rtf != null) yield return (RtfFormat, rtf);
        }
        yield return (HtmlFormat, HtmlWriter.ClipboardHtml(HtmlWriter.Body(copied, ObjectText)));
    }

    /// <summary>
    /// A fragment as plain text: each equation as LaTeX between dollars, each
    /// note's text in brackets, a table of contents as its entries.
    /// </summary>
    private string PlainText(DocumentFragment fragment)
    {
        if (!fragment.Paragraphs.Any(p => p.Runs.Any(r => r.IsEquation || r.IsNote || r.IsToc || r.IsStatBlock || r.IsCrossRef || r.IsSequence || r.IsIndex || r.IsIndexMark || r.IsDateField || r.IsCitation || r.IsBibliography))) return fragment.Text;
        return string.Join("\n", fragment.Paragraphs.Select(p => string.Concat(p.Runs.Select(r => r.IsObject && !r.IsImage ? ObjectText(p, r) : r.Text))));
    }

    /// <summary>An object's text, for plain text and HTML: an equation's LaTeX, a note in brackets, the contents' entries.</summary>
    private string ObjectText(Paragraph p, Run r) =>
        r.Equation is { } equation
            ? (equation.Display ? "$$" + equation.Latex + "$$" : "$" + equation.Latex + "$")
            : r.Note is { } note
                ? " [" + note.Text.Replace('\n', ' ') + "]"
                : r.Toc is { } toc
                    ? ContentsText(toc)
                    : r.StatBlock is { } block
                        ? block.PlainText()
                        : r.CrossRef is { } reference
                            ? ShownCrossRef(p, reference)
                            : r.Index is { } index
                                ? IndexText(index)
                                : r.IsIndexMark
                                    ? ""
                                    : r.DateField is { } date
                                        ? DateFields.Shown(date, _document.Properties)
                                        : r.Citation is { } citation
                                            ? Citations.Shown(_document, citation)
                                            : r.IsBibliography
                                                ? BibliographyText()
                                                : r.Text;

    public async Task CutAsync()
    {
        if (!HasSelection) return;
        await CopyAsync();
        ReplaceSelection(DocumentFragment.Empty);
    }

    /// <summary>
    /// Pastes: what #Writer copied, as it was; else another program's rich
    /// text (RTF), its formatting kept as Word keeps it; else plain text, in
    /// the formatting at the caret; else a picture (Phase 50), as Word pastes
    /// a screenshot. <paramref name="plain"/> takes the text only, whatever
    /// else is there (Edit ▸ Paste Text Only).
    /// </summary>
    public async Task PasteAsync(bool plain = false)
    {
        if (plain)
        {
            await PasteAsAsync(PasteKind.UnformattedText);
            return;
        }
        // The first form that reads, in Paste Special's order: RTF that will
        // not read falls back to its text.
        var (_, choices) = await PasteChoicesAsync();
        foreach (var choice in choices)
            if (await PasteAsAsync(choice.Kind)) return;
    }

    /// <summary>
    /// One format's data from the clipboard. A clipboard that answers with
    /// the whole data object (Avalonia's headless one does) is asked for the format.
    /// </summary>
    private static async Task<object?> ClipboardDataAsync(Avalonia.Input.Platform.IClipboard clipboard, string format)
    {
        var data = await clipboard.GetDataAsync(format);
        return data is IDataObject whole ? whole.Get(format) : data;
    }

    /// <summary>The clipboard's text: as text, or as the Text format of a data object put there.</summary>
    private static async Task<string?> ClipboardTextAsync(Avalonia.Input.Platform.IClipboard clipboard)
    {
        var text = await clipboard.GetTextAsync();
        if (!string.IsNullOrEmpty(text)) return text;
        try
        {
            return (await clipboard.GetFormatsAsync()).Contains(DataFormats.Text) ? await ClipboardDataAsync(clipboard, DataFormats.Text) as string : text;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return text;
        }
    }

    /// <summary>The clipboard's RTF, if another program put some there.</summary>
    private static async Task<byte[]?> ClipboardRtfAsync(Avalonia.Input.Platform.IClipboard clipboard)
    {
        try
        {
            var formats = await clipboard.GetFormatsAsync();
            if (!formats.Contains(RtfFormat)) return null;
            return await ClipboardDataAsync(clipboard, RtfFormat) switch
            {
                byte[] bytes => bytes,
                string text => Encoding.Latin1.GetBytes(text),
                _ => null,
            };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;   // a clipboard another program holds, or a format it would not give
        }
    }

    // ========================================
    // LAYOUT
    // ========================================

    /// <summary>What is fixed about a paragraph, whatever its lines turn out to be.</summary>
    private sealed class ParaInfo
    {
        public int Start;             // absolute offset of the paragraph
        public int Length;

        /// <summary>The list marker, drawn in the hanging indent. Null when not a list item.</summary>
        public TextLayout? Marker;

        /// <summary>Where a definition's level puts the marker (Phase 46); null to draw it just before the text, as plain lists do.</summary>
        public ListMarker? MarkerPlace;

        /// <summary>
        /// How much further in the item's first line starts, in DIPs, when its
        /// number runs past the text's position: as Word's tab after the number
        /// goes on to the next half-inch stop. Zero almost always.
        /// </summary>
        public double ListLead;

        /// <summary>A drop cap (Phase 48): its letter laid out large, how many lines it spans, and how far it pushes them in (DIPs; 0 in the margin).</summary>
        public TextLayout? DropCap;
        public int DropLines;
        public double DropLead;
        public double DropGap;
        public bool DropInMargin;

        /// <summary>Wrapping width when nothing intrudes, in DIPs.</summary>
        public double NominalWidth;

        /// <summary>
        /// Height to give each of this paragraph's lines, or NaN for natural.
        ///
        /// Line spacing is a multiple of the natural height, so the natural
        /// height has to be measured before it can be scaled — and it is
        /// measured once, at the nominal width, rather than per line. A
        /// floating picture therefore narrows a 1.5-spaced paragraph's lines
        /// without changing how tall they are, which is what you want anyway.
        /// </summary>
        public double LineHeight = double.NaN;

        /// <summary>Cell paragraphs are laid out up front: their width never depends on where they land.</summary>
        public bool InCell;

        /// <summary>For a paragraph in a cell, the cell's content width, in DIPs.</summary>
        public double CellWidth;

        /// <summary>Floating pictures anchored in this paragraph, in offset order.</summary>
        public List<(int Offset, ImageContent Image)> Floats = new();
    }

    /// <summary>One visual line, formatted but not yet placed.</summary>
    private readonly record struct FormattedLine(
        TextLine Line,
        TextLineBreak? Incoming,
        int InnerStart,
        int InnerLength,
        double Height,
        double ColumnWidth,
        bool Justified,
        double XOffset = 0);   // how far right of its usual start a floated picture moved it

    /// <summary>
    /// A picture floated inside a table cell, positioned relative to the
    /// cell's content area when the cell is laid out up front.
    /// </summary>
    private readonly record struct CellFloat(int Para, int AbsOffset, ImageContent Image, Rect Bounds);

    /// <summary>Per cell (keyed by its first paragraph): its floated pictures, and its content height when it has any.</summary>
    private readonly Dictionary<(int Depth, int First), List<CellFloat>> _cellFloats = new();
    private readonly Dictionary<(int Depth, int First), double> _cellContentHeights = new();

    /// <summary>Every table at every depth, as of the last layout: the body's, and those nested in cells.</summary>
    private IReadOnlyList<TableRegion> _nestedRegions = Array.Empty<TableRegion>();

    /// <summary>
    /// A cell's contents in order: its own paragraphs, and each table nested
    /// directly in it as one item. A nested table's paragraphs are in the
    /// cell's list too — the document is flat — so they are gathered up here.
    /// </summary>
    private IEnumerable<(int Paragraph, TableRegion? Table)> CellItems(TableRegion region, TableCellRef cell)
    {
        var paragraphs = region.Cell(cell.Row, cell.Column);
        for (var k = 0; k < paragraphs.Count; k++)
        {
            var index = paragraphs[k];
            if (Laid[index].Format.TableDepth <= region.Depth + 1)
            {
                yield return (index, null);
                continue;
            }

            var inner = _nestedRegions.FirstOrDefault(r => r.Depth == region.Depth + 1 && r.Contains(index));
            if (inner == null) { yield return (index, null); continue; }
            yield return (-1, inner);
            while (k + 1 < paragraphs.Count && inner.Contains(paragraphs[k + 1])) k++;
        }
    }

    /// <summary>A cell's own paragraphs, without those of the tables nested in it.</summary>
    private List<int> OwnParagraphs(TableRegion region, TableCellRef cell) =>
        region.Cell(cell.Row, cell.Column).Where(i => Laid[i].Format.TableDepth <= region.Depth + 1).ToList();

    /// <summary>
    /// One visual line, formatted and positioned.
    ///
    /// This replaced the old band — a contiguous slice of a paragraph's single
    /// <see cref="TextLayout"/>, drawn clipped so the right lines showed. A line
    /// has to be able to carry its own width and its own x now, because a
    /// floating picture makes both vary down a single paragraph, and a layout
    /// wraps to one width for all of its lines.
    /// </summary>
    private sealed class PlacedLine
    {
        public int Para;
        public TextLine Line = null!;

        /// <summary>The same line re-formatted with selection colours, when it is selected.</summary>
        public TextLine? Selected;

        /// <summary>
        /// The break the line was formatted after, kept so the line can be
        /// re-formatted on its own — which is how the selection is coloured
        /// without re-flowing the paragraph.
        /// </summary>
        public TextLineBreak? Incoming;

        public int InnerStart;        // within the paragraph
        public int InnerLength;

        public double X;              // where Line.Draw is called, control coords
        public double Y;
        public double Height;
        public double ColumnWidth;    // the width it was wrapped to, for alignment

        /// <summary>Whether the line was stretched, so a re-format can be stretched the same way.</summary>
        public bool Justified;

        public Rect Clip;
        public bool First;            // first line of its paragraph: carries the marker
        public int Page = -1;

        public int AbsStart;
        public int AbsEnd;
    }

    /// <summary>
    /// A floating picture, once it is known where it sits.
    ///
    /// Positioned during arrangement rather than layout, because a float's
    /// rectangle depends on where its anchor paragraph landed — and everything
    /// below it then has to wrap around that rectangle.
    /// </summary>
    private sealed class FloatBox
    {
        public int Para;
        public int AbsOffset;         // the anchor character
        public ImageContent Image = null!;

        public Rect Bounds;           // where the picture is drawn
        public Rect Reserved;         // Bounds plus the gutter, which text keeps out of
        public int Page = -1;

        /// <summary>Floated inside a table cell: it narrows only that cell's lines, laid out up front.</summary>
        public bool InCell;
    }

    private sealed class PageBox
    {
        public Rect Paper;         // the whole sheet, screen coords
        public Rect Content;       // inside the margins

        /// <summary>The section that began the page, whose header and footer it shows.</summary>
        public int Section;

        /// <summary>The section's first page, where a header can be left off.</summary>
        public bool FirstOfSection;

        /// <summary>
        /// A page left blank so a section can start on an odd or even page: no
        /// text, and no header or footer, as Word prints it. It counts in the
        /// page numbers, as part of the section before.
        /// </summary>
        public bool Blank;

        public FurnitureLine? Header;
        public FurnitureLine? Footer;
    }

    /// <summary>
    /// A section's page, laid out: sizes in DIPs, and where the sheet sits on
    /// the desk. Two sections with equal sheets can share a page.
    /// </summary>
    private readonly record struct Sheet(
        double PaperWidth, double PaperHeight, double ContentWidth, double ContentHeight,
        double MarginLeft, double MarginTop, double X);

    /// <summary>Section breaks as draft view shows them: where, and of which kind.</summary>
    private readonly List<(Rect Area, string Label, bool Double)> _sectionMarks = new();

    /// <summary>Whether a paragraph's mark ends a section other than the last.</summary>
    private bool EndsSection(int paragraph)
    {
        var section = SectionFor(paragraph);
        return section.LastParagraph == paragraph && section.Index < _sections.Count - 1;
    }

    /// <summary>Laid-out header or footer text for one page, in three slots.</summary>
    private sealed class FurnitureLine
    {
        public TextLayout? Left;
        public TextLayout? Center;
        public TextLayout? Right;
        public double Y;

        /// <summary>What the three slots say once fields are filled in, left|centre|right.</summary>
        public string Text = "";

        public bool IsEmpty => Left == null && Center == null && Right == null;
    }

    /// <summary>One cell's rectangle, for shading and borders.</summary>
    private sealed class TableCellBox
    {
        public Rect Bounds;
        public bool Header;

        /// <summary>A header row repeated at the top of a page the table continues onto.</summary>
        public bool Repeat;

        public TableFormat Format = new();

        /// <summary>The cell's look under its table's style (Phase 61.2); null for the table's own border and shading.</summary>
        public CellLook? Look;
    }

    private readonly List<TableCellBox> _tableCells = new();

    private readonly List<ParaInfo> _paras = new();
    private readonly List<PlacedLine> _lines = new();

    /// <summary>
    /// The lines of header rows repeated on the pages a table continues onto.
    /// Drawn and printed, but never hit-tested or searched for the caret: the
    /// text they show lives once, in row 0, and <see cref="_lines"/> must run
    /// in text order.
    /// </summary>
    private readonly List<PlacedLine> _repeatedLines = new();
    private readonly List<FloatBox> _floats = new();
    private readonly List<PageBox> _pages = new();

    /// <summary>
    /// Lines for paragraphs inside table cells, formatted before arrangement.
    ///
    /// A cell's width is settled by its column, not by where the row lands, so
    /// these can be measured up front — and a row's height is the tallest cell
    /// in it, which has to be known before the row can be placed at all.
    /// </summary>
    private readonly Dictionary<int, List<FormattedLine>> _cellLines = new();

    private double _builtForWidth = -1;
    private bool _layoutDirty = true;
    private bool _selectionDirty = true;
    private double _totalHeight;
    private double _totalWidth;

    // Draft-view padding, in DIPs.
    private const double PadLeft = 26;   // clear of the ruler's tab-kind box (22), so the margin's markers can be taken hold of
    private const double PadTop = 10;
    private const double PadRight = 14;
    private const double PadBottom = 24;

    // Page-view furniture, in DIPs (unscaled: gaps shouldn't grow with zoom).
    private const double PageGap = 16;
    private const double DeskMargin = 20;

    /// <summary>
    /// Points to screen pixels. Font sizes, margins and indents are stored in
    /// points; Avalonia draws in DIPs, so everything measured goes through this.
    /// Getting it wrong is why the editor used to render 12pt text at 9pt while
    /// exporting it at 12.
    /// </summary>
    private double Scale => Zoom * PageSetup.PointsToDips;

    private void InvalidateLayoutCache()
    {
        _layoutDirty = true;
        _selectionDirty = true;
        _estimatedPages = -1;
        _shownBookmarks = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void InvalidateSelectionCache()
    {
        _selectionDirty = true;
        InvalidateVisual();
    }

    private Typeface TypefaceFor(CharacterFormat f) => new(
        CloudFonts.FamilyFor(f.FontFamily),
        f.Italic ? FontStyle.Italic : FontStyle.Normal,
        f.Bold ? FontWeight.Bold : FontWeight.Normal);

    private TextDecorationCollection? DecorationsFor(CharacterFormat f, double scale = 1)
    {
        if (!f.Underline && !f.Strikethrough) return null;

        var decorations = new TextDecorationCollection();
        if (f.Underline)
        {
            // Its own colour, as the screen shows colours; else the text's.
            IBrush? stroke = f.UnderlineColour.Length > 0 && !InTextMode
                ? BrushFor(f with { Foreground = f.UnderlineColour, Highlight = null })
                : null;

            // A text screen has one underline: the cell's.
            var style = InTextMode ? UnderlineStyle.Single : f.UnderlineStyle;
            var thin = Math.Max(1, f.FontSize * scale / 16);
            var unit = TextDecorationUnit.Pixel;

            switch (style)
            {
                case UnderlineStyle.Double:
                    decorations.Add(new TextDecoration { Location = TextDecorationLocation.Underline, Stroke = stroke,
                                                         StrokeThickness = thin, StrokeThicknessUnit = unit });
                    decorations.Add(new TextDecoration { Location = TextDecorationLocation.Underline, Stroke = stroke,
                                                         StrokeThickness = thin, StrokeThicknessUnit = unit,
                                                         StrokeOffset = thin * 2, StrokeOffsetUnit = unit });
                    break;
                case UnderlineStyle.Thick:
                    decorations.Add(new TextDecoration { Location = TextDecorationLocation.Underline, Stroke = stroke,
                                                         StrokeThickness = thin * 2, StrokeThicknessUnit = unit });
                    break;
                case UnderlineStyle.Dotted or UnderlineStyle.Dashed:
                    decorations.Add(new TextDecoration
                    {
                        Location = TextDecorationLocation.Underline, Stroke = stroke,
                        StrokeThickness = thin, StrokeThicknessUnit = unit,
                        StrokeDashArray = style == UnderlineStyle.Dotted
                            ? new Avalonia.Collections.AvaloniaList<double> { 1, 1.5 }
                            : new Avalonia.Collections.AvaloniaList<double> { 4, 2 },
                    });
                    break;
                case UnderlineStyle.Wavy:
                    // Drawn by the line itself (DrawLine): a decoration is only ever straight.
                    break;
                default:
                    // Single, and under the words: the line leaves the spaces out (ParagraphTextSource).
                    decorations.Add(new TextDecoration { Location = TextDecorationLocation.Underline, Stroke = stroke });
                    break;
            }
        }
        if (f.Strikethrough)
            decorations.Add(new TextDecoration { Location = TextDecorationLocation.Strikethrough });
        return decorations.Count == 0 ? null : decorations;
    }

    /// <summary>The share of its size text is drawn at: smaller as superscript or subscript.</summary>
    private double ScriptShare(CharacterFormat f) =>
        f.Position == VerticalPosition.Normal || InTextMode ? 1 : CharacterFormat.ScriptSizeShare;

    /// <summary>
    /// How far superscript is raised and subscript lowered, in DIPs, up being
    /// positive: for <see cref="DrawLine"/>, since Avalonia 11.1 takes a run's
    /// <see cref="BaselineAlignment"/> and does nothing with it.
    /// </summary>
    private double ScriptRaise(CharacterFormat f, double scale) => InTextMode ? 0 : f.Position switch
    {
        VerticalPosition.Superscript => f.FontSize * scale * CharacterFormat.SuperscriptRaise,
        VerticalPosition.Subscript => -f.FontSize * scale * CharacterFormat.SubscriptDrop,
        _ => 0,
    };

    /// <summary>
    /// Draws a line: as Avalonia does, run by run, but superscript raised,
    /// subscript lowered and a wavy underline under its text. A line with none
    /// of them is Avalonia's own drawing, which this matches to the pixel.
    /// </summary>
    private static void DrawLine(DrawingContext context, TextLine line, Point origin)
    {
        var own = false;
        foreach (var run in line.TextRuns)
            if (run.Properties is DrawnRunProperties) { own = true; break; }
        if (!own)
        {
            line.Draw(context, origin);
            return;
        }

        var x = origin.X + line.Start;
        foreach (var run in line.TextRuns)
        {
            if (run is not DrawableTextRun drawable) continue;
            var drawn = drawable.Properties as DrawnRunProperties;
            var baseline = origin.Y + line.Baseline - (drawn?.Raise ?? 0);
            drawable.Draw(context, new Point(x, baseline - drawable.Baseline));

            if (drawn?.Wave is { } wave && drawable.Size.Width > 0)
                DrawWave(context, wave, x, x + drawable.Size.Width, baseline, drawn.FontRenderingEmSize);

            x += drawable.Size.Width;
        }
    }

    /// <summary>
    /// The formatting marks on one placed line: · in each space, → across each
    /// tab, ↵ at a line break, ° in a space that does not break, and ¶ after the
    /// paragraph's last character, all faint, in the text's own size.
    /// </summary>
    private void DrawMarks(DrawingContext context, PlacedLine placed)
    {
        var paragraph = Laid[placed.Para];
        var text = paragraph.Text;
        var line = placed.Selected ?? placed.Line;
        var baseline = placed.Y + line.Baseline;
        var ink = Foreground ?? Brushes.Black;
        var end = Math.Min(text.Length, placed.InnerStart + placed.InnerLength);
        var size = (paragraph.Runs.Count > 0 ? paragraph.Runs[^1].Format : paragraph.Format.MarkFormat ?? CharacterFormat.Default).FontSize * Scale;
        var typeface = new Typeface(InTextMode ? TextModeFont : new FontFamily("Segoe UI"));

        void Glyph(string mark, double x, double em)
        {
            var layout = new TextLayout(mark, typeface, em, ink);
            context.DrawText(new FormattedText(mark, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, em, ink),
                             new Point(x, baseline - layout.Baseline));
        }

        using (context.PushOpacity(0.5))
        {
            for (var i = placed.InnerStart; i < end; i++)
            {
                var c = text[i];
                if (c is not (' ' or '\t' or ' ' or TextDocument.LineBreak)) continue;
                var x0 = XOnLine(placed, i);
                var x1 = XOnLine(placed, i + 1);
                var em = RunAt(paragraph, i)?.Format.FontSize * Scale ?? size;
                switch (c)
                {
                    case ' ':
                        context.DrawEllipse(ink, null, new Point((x0 + x1) / 2, baseline - em * 0.3), Math.Max(0.8, em * 0.06), Math.Max(0.8, em * 0.06));
                        break;
                    case ' ':
                        context.DrawEllipse(null, new Pen(ink, Math.Max(0.6, em / 20)), new Point((x0 + x1) / 2, baseline - em * 0.55), em * 0.1, em * 0.1);
                        break;
                    case '\t':
                    {
                        // An arrow the tab's width; a narrow tab still gets one you can see.
                        var pen = new Pen(ink, Math.Max(0.7, em / 18));
                        var y = baseline - em * 0.32;
                        var right = Math.Max(x1 - em * 0.1, x0 + em * 0.6);
                        var left = Math.Min(x0 + em * 0.1, right - em * 0.5);
                        context.DrawLine(pen, new Point(left, y), new Point(right, y));
                        context.DrawLine(pen, new Point(right, y), new Point(right - em * 0.2, y - em * 0.15));
                        context.DrawLine(pen, new Point(right, y), new Point(right - em * 0.2, y + em * 0.15));
                        break;
                    }
                    default:
                        Glyph("↵", x0, em * 0.95);
                        break;
                }
            }

            // The paragraph's own end, after its last character, on its last line.
            if (placed.InnerStart + placed.InnerLength >= text.Length)
                Glyph("¶", XOnLine(placed, text.Length) + 1, size);
        }
    }

    /// <summary>The run a paragraph-relative offset is in.</summary>
    private static Run? RunAt(Paragraph paragraph, int offset)
    {
        var at = 0;
        foreach (var run in paragraph.Runs)
        {
            if (offset < at + run.Length) return run;
            at += run.Length;
        }
        return null;
    }

    /// <summary>A wavy underline from <paramref name="left"/> to <paramref name="right"/>, just under the baseline.</summary>
    private static void DrawWave(DrawingContext context, IBrush brush, double left, double right, double baseline, double em)
    {
        var thickness = Math.Max(1, em / 16);
        var step = Math.Max(2, em / 8);
        var top = baseline + em * 0.08;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(left, top), false);
            var up = false;
            for (var at = left + step; at < right + step; at += step, up = !up)
                g.LineTo(new Point(Math.Min(at, right), top + (up ? 0 : step * 0.7)));
            g.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(brush, thickness), geometry);
    }

    /// <summary>
    /// What colours the screen can show. A retro theme's screen cannot show
    /// every colour a document asks for; text mode handles that in its
    /// projection, and this does the same for the graphical views. Only what is
    /// drawn changes — never the document.
    /// </summary>
    public DisplayColours DisplayColours
    {
        get => _displayColours;
        set
        {
            if (_displayColours == value) return;
            _displayColours = value;
            InvalidateLayoutCache();
        }
    }

    private DisplayColours _displayColours = DisplayColours.Full;

    /// <summary>The phosphor a monochrome screen draws everything in.</summary>
    public string Phosphor
    {
        get => _phosphor;
        set
        {
            if (_phosphor == value) return;
            _phosphor = value;
            if (_displayColours == DisplayColours.Monochrome) InvalidateLayoutCache();
        }
    }

    private string _phosphor = "#FFB000";

    /// <summary>
    /// The few colours a <see cref="DisplayColours.Limited"/> screen has, the
    /// page's own among them. Ignored by every other kind of screen.
    /// </summary>
    public IReadOnlyList<string>? ScreenColours
    {
        get => _screenColours;
        set
        {
            if (ReferenceEquals(_screenColours, value)) return;
            _screenColours = value;
            InvalidateLayoutCache();
        }
    }

    private IReadOnlyList<string>? _screenColours;

    private bool LimitedScreen => !InTextMode && _displayColours == DisplayColours.Limited && _screenColours is { Count: > 0 };

    // Formatted by hand: Color.ToString() names the colours it knows ("White"), which no hex reader takes.
    private static string HexOf(IBrush? brush, string fallback) =>
        brush is ISolidColorBrush { Color: var c } ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : fallback;

    /// <summary>A highlight as a few-colour screen shows it: never the page's own colour, or it would vanish.</summary>
    private string LimitedHighlight(string highlight) =>
        DisplayColourMap.NearestOf(highlight, _screenColours!, avoid: HexOf(PageBackground, "#FFFFFF"));

    /// <summary>Word's colour for a link.</summary>
    public const string LinkColour = Hyperlinks.LinkColour;

    /// <summary>
    /// A link as it is shown: underlined, and in the link colour unless its
    /// text has a colour of its own. On the text screen, where colours are
    /// the palette's, only underlined.
    /// </summary>
    private CharacterFormat LinkShown(CharacterFormat f) =>
        f.Link == null ? f
        : InTextMode || f.Foreground.Length > 0 ? f with { Underline = true }
        : f with { Underline = true, Foreground = LinkColour };

    private IBrush BrushFor(CharacterFormat f)
    {
        // A few-colour screen: the nearest it has, but never the colour of
        // what is behind the text — the page, or the highlight as shown.
        if (LimitedScreen)
        {
            var behind = string.IsNullOrEmpty(f.Highlight) ? HexOf(PageBackground, "#FFFFFF") : LimitedHighlight(f.Highlight);
            var wanted = string.IsNullOrEmpty(f.Foreground) ? HexOf(Foreground, "#000000") : f.Foreground;
            return new SolidColorBrush(Color.Parse(DisplayColourMap.NearestOf(wanted, _screenColours!, avoid: behind)));
        }

        // On a dark page, text over a light highlight keeps its paper colour
        // (automatic being black), or it would not read on the highlight.
        if (!InTextMode && DisplayColourMap.OnLightHighlight(f.Highlight, _displayColours))
            return string.IsNullOrEmpty(f.Foreground) ? Brushes.Black : new SolidColorBrush(Color.Parse(f.Foreground));

        return string.IsNullOrEmpty(f.Foreground)
            ? Foreground ?? Brushes.Black
            : new SolidColorBrush(Color.Parse(InTextMode
                ? f.Foreground   // already one of the text palette's own
                : DisplayColourMap.Foreground(f.Foreground, _displayColours, Phosphor)));
    }

    /// <summary>
    /// Table shading, borders and the line between columns, as this screen
    /// shows them. A line on a few-colour screen must not vanish into the
    /// page; shading may, as light shading on paper all but does.
    /// </summary>
    private IBrush InkBrush(string hex, bool isLine = true) => new SolidColorBrush(Color.Parse(
        LimitedScreen
            ? DisplayColourMap.NearestOf(hex, _screenColours!, avoid: isLine ? HexOf(PageBackground, "#FFFFFF") : null)
            : DisplayColourMap.PageInk(hex, _displayColours)));

    private IBrush? HighlightFor(CharacterFormat f) =>
        string.IsNullOrEmpty(f.Highlight)
            ? null
            : LimitedScreen
                ? new SolidColorBrush(Color.Parse(LimitedHighlight(f.Highlight)))
                : new SolidColorBrush(Color.Parse(InTextMode
                ? f.Highlight
                : DisplayColourMap.Highlight(f.Highlight, _displayColours, Phosphor)));

    private static Avalonia.Media.TextAlignment MapAlignment(ParagraphAlignment a) => a switch
    {
        ParagraphAlignment.Center => Avalonia.Media.TextAlignment.Center,
        ParagraphAlignment.Right => Avalonia.Media.TextAlignment.Right,
        ParagraphAlignment.Justify => Avalonia.Media.TextAlignment.Justify,
        _ => Avalonia.Media.TextAlignment.Left,
    };

    /// <summary>
    /// Everything needed to format one paragraph's lines, one at a time.
    ///
    /// Held as a unit so a line can be re-formatted later — at a different
    /// width when a floating picture intrudes, or with selection colours — from
    /// exactly the state it was first formatted in.
    /// </summary>
    private sealed class ParagraphPlan
    {
        public ParagraphTextSource Source = null!;
        public TextParagraphProperties Properties = null!;
        public int SourceLength;

        /// <summary>The paragraph planned, to see which lines end at a line break.</summary>
        public Paragraph? Paragraph;

        /// <summary>For a layout plan, the lines already formatted from it, kept between layouts.</summary>
        public CachedParagraph? Cache;

        /// <summary>The document's hyphenation, when this paragraph's words may be broken (Phase 55); and its zone in DIPs.</summary>
        public HyphenationSettings? Hyphenation;
        public double ZoneDips;
    }

    /// <summary>
    /// A paragraph's formatted lines, kept from one layout to the next.
    ///
    /// Formatting lines is nearly all of a layout's time, and an edit changes
    /// one paragraph. Paragraphs are immutable — an edit replaces the ones it
    /// touches — so the paragraph object itself says the text is unchanged,
    /// and a line formatted from the same start at the same width is the same
    /// line. Everything else a line depends on (zoom, view, colours, the text
    /// screen's palette and font) is in the cache's stamp, and a change to any
    /// of it starts the cache afresh.
    /// </summary>
    private sealed class CachedParagraph
    {
        public ParagraphPlan Plan = null!;
        public double LineHeight = double.NaN;
        public readonly Dictionary<(int Start, long Width), TextLine> Lines = new();
        public double NaturalHeight = double.NaN;
        public double NaturalWidth = double.NaN;
        public int Generation;
    }

    private readonly Dictionary<Paragraph, CachedParagraph> _lineCache = new(ReferenceEqualityComparer.Instance);
    private object? _lineCacheStamp;
    private int _layoutGeneration;

    /// <summary>Lines already justified, so a kept line is never stretched twice.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextLine, object> Justified = new();

    private static void JustifyOnce(TextLine line, double width)
    {
        if (Justified.TryGetValue(line, out _)) return;
        TextJustification.Apply(line, JustifyWidth(line, width));
        Justified.AddOrUpdate(line, width);
    }

    /// <summary>
    /// The plan a layout formats a paragraph's lines from: the one kept from
    /// the last layout when the paragraph and its line height are unchanged.
    /// </summary>
    private ParagraphPlan LayoutPlan(Paragraph paragraph, double lineHeight)
    {
        if (_lineCache.TryGetValue(paragraph, out var cached) &&
            (cached.LineHeight.Equals(lineHeight)))
        {
            cached.Generation = _layoutGeneration;
            return cached.Plan;
        }

        var plan = PlanParagraph(paragraph, 0, 0, lineHeight);
        var entry = new CachedParagraph { Plan = plan, LineHeight = lineHeight, Generation = _layoutGeneration };
        plan.Cache = entry;
        _lineCache[paragraph] = entry;
        return plan;
    }

    /// <summary>
    /// Everything outside a paragraph that its formatted lines depend on. When
    /// any of it differs from the last layout's, no kept line can be trusted.
    /// </summary>
    private object FormattingStamp() =>
        (Scale, ViewMode, Foreground, _displayColours, _phosphor, _textPalette, _screenColours, PageBackground, (_noteSignature, _sequenceSignature, _datesUpdated, _document.Properties, _document.Hyphenation),
         (TextModeFont, TextFontPoints, TextLetterSpacing, TextCell), (_markupView, _showMarks), ResolvedComments(), CrossRefStamp(), CitationStamp());

    /// <summary>Each paragraph's place among the laid ones, for a cross-reference's "above" or "below".</summary>
    private readonly Dictionary<Paragraph, int> _laidIndex = new(ReferenceEqualityComparer.Instance);

    /// <summary>The page numbers cross-references show: the last page layout's, kept through draft view.</summary>
    private Dictionary<int, string> _refPages = new();

    /// <summary>What a cross-reference in a paragraph shows now.</summary>
    private string ShownCrossRef(Paragraph paragraph, CrossRefContent reference) =>
        CrossReferences.Shown(_document, _laidIndex.TryGetValue(paragraph, out var i) ? i : 0, reference,
                              heading => _refPages.TryGetValue(heading, out var page) ? page : null);

    /// <summary>
    /// What every cross-reference shows, as one string: when a heading is
    /// renamed or moves page, the lines that show it are no longer right, though
    /// their own paragraphs have not changed, so no kept line can be trusted.
    /// </summary>
    private string CrossRefStamp()
    {
        if (!_document.Paragraphs.Any(p => p.Runs.Any(r => r.IsCrossRef))) return "";
        var sb = new StringBuilder();
        foreach (var (paragraph, reference) in CrossReferences.All(_document))
            sb.Append(CrossReferences.Shown(_document, paragraph, reference, h => _refPages.TryGetValue(h, out var p) ? p : null)).Append("\n");
        return sb.ToString();
    }

    /// <summary>
    /// Builds the run properties and text source for a paragraph.
    /// <paramref name="selStart"/>/<paramref name="selLength"/> colour a selected
    /// span; pass 0 for the plain version.
    /// </summary>
    private ParagraphPlan PlanParagraph(
        Paragraph paragraph, int selStart, int selLength, double lineHeight)
    {
        var scale = Scale;
        var selEnd = selStart + selLength;

        TextRunProperties PropertiesFor(Run run, int from, int length)
        {
            // A picture is never split, so it counts as selected only when the
            // whole of it is.
            var selected = selLength > 0 && from >= selStart && from + length <= selEnd;

            // A tracked change, with its markup: in the All view only.
            var marked = run.Format.Revision != null && _markupView == MarkupView.All;

            var properties = new GenericTextRunProperties(
                typeface: TypefaceFor(run.Format),
                fontRenderingEmSize: run.Format.FontSize * scale * (run.IsNote ? 1 : ScriptShare(run.Format)),
                textDecorations: marked ? RevisionDecorations(run.Format)
                    : run.Format.Hidden ? DecorationsFor(LinkShown(run.Format) with { Underline = true, UnderlineStyle = UnderlineStyle.Dotted, UnderlineColour = "" }, scale)
                    : DecorationsFor(LinkShown(run.Format), scale),
                foregroundBrush: selected
                    ? (InTextMode ? PaletteBrush(_textPalette.SelectionForeground) : SelectionForeground ?? Brushes.White)
                    : marked ? RevisionBrush(run.Format) : BrushFor(LinkShown(run.Format)),
                backgroundBrush: selected
                    ? (InTextMode ? PaletteBrush(_textPalette.SelectionBackground) : SelectionBrush)
                    : HighlightFor(run.Format) ?? CommentShading(run.Format),
                baselineAlignment: BaselineAlignment.Baseline,
                cultureInfo: CultureInfo.CurrentCulture);

            // What Avalonia cannot draw by itself, DrawLine draws from these.
            // A note's reference is raised by its own run, whatever a file said of it.
            var raise = run.IsNote ? 0 : ScriptRaise(run.Format, scale);
            var wave = !marked && !InTextMode && run.Format.Underline && run.Format.UnderlineStyle == UnderlineStyle.Wavy
                ? (run.Format.UnderlineColour.Length > 0 ? BrushFor(run.Format with { Foreground = run.Format.UnderlineColour, Highlight = null }) : properties.ForegroundBrush)
                : null;
            return raise == 0 && wave == null ? properties : new DrawnRunProperties(properties, properties.FontRenderingEmSize, properties.TextDecorations, raise, wave);
        }

        // In text mode a picture is a label of cells, and every character is
        // padded out to exactly one cell.
        var textMode = InTextMode;
        // A drop cap's letter (Phase 48): its own run, taking no room in the line; it is drawn large beside the lines.
        var (laid, cap) = DropCapSplit(paragraph);
        Func<Run, bool>? hidden = _markupView == MarkupView.All && !paragraph.Runs.Any(r => r.Format.Hidden || r.IsIndexMark) ? null : LeftOut;
        if (cap != null) { var under = hidden; hidden = r => ReferenceEquals(r, cap) || under?.Invoke(r) == true; }
        var source = new ParagraphTextSource(
            laid, PropertiesFor, scale, Foreground, selStart, selLength,
            pictureLabelWidth: textMode ? TextCell.Width * TextModeProjection.PictureLabel.Length : 0,
            noteMarkers: _noteMarkers,
            hidden: hidden,
            crossRefs: r => ShownCrossRef(paragraph, r),
            sequences: at => _sequenceNumbers.TryGetValue(paragraph, out var own) && own.TryGetValue(at, out var shown) ? shown : "?",
            dates: date => DateFields.Shown(date, _document.Properties),
            citations: ShownCitation);

        var first = paragraph.Runs.Count > 0 ? paragraph.Runs[0] : new Run("", paragraph.Format.MarkFormat);
        var firstProperties = PropertiesFor(first, 0, first.Length);

        // Tabs measure their line's text without wrapping it, and on the grid end on a cell.
        source.MeasureProperties = new GenericTextParagraphProperties(
            firstProperties, Avalonia.Media.TextAlignment.Left, TextWrapping.NoWrap,
            lineHeight: lineHeight, letterSpacing: textMode ? TextLetterSpacing : 0);
        source.SnapWidth = textMode ? TextCell.Width : 0;

        var hyphenation = _document.Hyphenation;
        return new ParagraphPlan
        {
            Source = source,
            SourceLength = Math.Max(1, source.Length),
            Paragraph = paragraph,
            Hyphenation = !textMode && hyphenation.Automatic && !paragraph.Format.NoHyphenation ? hyphenation : null,
            ZoneDips = hyphenation.Zone * scale,
            Properties = new GenericTextParagraphProperties(
                firstProperties,
                MapAlignment(paragraph.Format.Alignment),
                TextWrapping.Wrap,
                lineHeight: lineHeight,
                letterSpacing: textMode ? TextLetterSpacing : 0),
        };
    }

    /// <summary>
    /// Walks a paragraph line by line, so each line can be given the width that
    /// is actually free where it lands.
    ///
    /// <see cref="Format"/> does not consume: the caller may format a line,
    /// find it will not fit on the page, and ask again at the new position's
    /// width. Only <see cref="Advance"/> moves on.
    /// </summary>
    private sealed class LineCursor
    {
        private readonly ParagraphPlan _plan;

        private int _index;
        private TextLineBreak? _break;

        public LineCursor(ParagraphPlan plan) => _plan = plan;

        public bool Done { get; private set; }
        public int Index => _index;
        public TextLineBreak? Incoming => _break;

        public TextLine? Format(double width)
        {
            if (Done) return null;
            width = Math.Max(8, width);

            // A line already formatted from here at this width, in this or an
            // earlier layout, is the same line.
            var key = (_index, (long)Math.Round(width * 64));
            if (_plan.Cache?.Lines.TryGetValue(key, out var kept) == true) return kept;

            // A tab's width depends on where its line starts: say where, and
            // never let a break hand on runs made for another line.
            _plan.Source.LineStart = _index;
            var incoming = _plan.Source.HasTabs ? null : _break;
            var line = TextFormatter.Current.FormatLine(_plan.Source, _index, width, _plan.Properties, incoming);

            // Hyphenation (Phase 55): part of the next word and a hyphen, or a line ending at an optional hyphen showing it.
            var limit = _plan.Hyphenation?.ConsecutiveLimit ?? 0;
            if (line != null && (limit == 0 || _consecutive < limit) && HyphenatedLine(_plan, _index, line, width, incoming) is { } hyphenated)
                line = hyphenated;
            else if (line != null) MarkOptionalHyphen(_plan, _index, line);

            // A limit on hyphens in a row makes a line depend on the lines before it: not kept then.
            if (line != null && _plan.Cache != null && limit == 0) _plan.Cache.Lines[key] = line;
            return line;
        }

        /// <summary>How many lines in a row, up to here, end in a hyphen: for Word's limit on them.</summary>
        private int _consecutive;

        /// <summary>
        /// Whether the line last advanced over ended at a line break — which,
        /// like a paragraph's last line, is not stretched when justified.
        /// </summary>
        public bool AtLineBreak { get; private set; }

        public void Advance(TextLine line)
        {
            AtLineBreak = line.Length > 0 && _plan.Paragraph?.CharAt(_index + line.Length - 1) == TextDocument.LineBreak;

            // A zero-length line would never finish the paragraph.
            _index += Math.Max(1, line.Length);
            var hyphenated = Hyphenated.TryGetValue(line, out _);
            _consecutive = hyphenated ? _consecutive + 1 : 0;
            // A line cut at a hyphen hands nothing on: the next starts afresh inside the word.
            _break = hyphenated ? null : line.TextLineBreak;
            if (_index >= _plan.SourceLength) Done = true;
        }
    }

    /// <summary>
    /// The height a paragraph's lines are each given, or NaN for each its own
    /// (single spacing): a multiple of the natural line, at least a height, or
    /// exactly one, as Word's rules. On the text screen, whole rows of cells.
    /// </summary>
    private double SpacedLineHeight(Paragraph paragraph, double width)
    {
        var pf = paragraph.Format;
        if (InTextMode)
            return TextCell.Height * (pf.LineRule == LineSpacingRule.Multiple ? pf.LineSpacing : Math.Max(1, Math.Round(pf.LinePoints / 12)));
        if (pf.LineRule == LineSpacingRule.Exactly && pf.LinePoints > 0) return pf.LinePoints * Scale;
        if (pf.SingleSpaced) return double.NaN;

        var natural = NaturalLineHeight(paragraph, width);
        if (double.IsNaN(natural)) return pf.LineRule == LineSpacingRule.AtLeast && pf.LinePoints > 0 ? pf.LinePoints * Scale : double.NaN;
        return pf.LineRule == LineSpacingRule.AtLeast ? Math.Max(natural, pf.LinePoints * Scale) : natural * pf.LineSpacing;
    }

    /// <summary>
    /// The natural height of a paragraph's lines, needed before line spacing
    /// can be applied as a multiple of it.
    /// </summary>
    private double NaturalLineHeight(Paragraph paragraph, double width)
    {
        var plan = LayoutPlan(paragraph, double.NaN);
        if (plan.Cache is { } kept && kept.NaturalWidth.Equals(width)) return kept.NaturalHeight;
        var cursor = new LineCursor(plan);

        var total = 0.0;
        var count = 0;
        var lines = 0;

        // A picture's line is as tall as the picture: spacing is a multiple of
        // the text's lines, as in Word, where 1.15 spacing never adds a sixth of
        // a picture's height above it. Only lines without one count.
        var pictures = new List<int>();
        var at = 0;
        foreach (var run in paragraph.Runs)
        {
            if (run.IsImage) pictures.Add(at);
            at += run.Length;
        }

        while (!cursor.Done && lines < 4096)
        {
            var line = cursor.Format(width);
            if (line == null) break;

            var from = cursor.Index;
            if (!pictures.Any(p => p >= from && p < from + Math.Max(1, line.Length)))
            {
                total += line.Height;
                count++;
            }
            lines++;
            cursor.Advance(line);
        }

        var natural = count == 0 ? double.NaN : total / count;
        if (plan.Cache != null) (plan.Cache.NaturalWidth, plan.Cache.NaturalHeight) = (width, natural);
        return natural;
    }

    /// <summary>
    /// Formats a paragraph at one fixed width, for content whose column cannot
    /// change under it — the inside of a table cell.
    /// </summary>
    private List<FormattedLine> FormatFixed(int index, double width)
    {
        var paragraph = Laid[index];
        var justifies = paragraph.Format.Alignment == ParagraphAlignment.Justify;

        var plan = LayoutPlan(paragraph, _paras[index].LineHeight);
        var cursor = new LineCursor(plan);

        var lines = new List<FormattedLine>();

        while (!cursor.Done && lines.Count < 4096)
        {
            var incoming = cursor.Incoming;
            var start = cursor.Index;
            var lead = (start == 0 ? paragraph.Format.FirstLineLead * Scale + ListLead(index) : 0) + DropLead(index, lines.Count);
            var lineWidth = Math.Max(8, width - lead);

            var line = cursor.Format(lineWidth);
            if (line == null) break;

            cursor.Advance(line);

            // Every line but the last of the paragraph.
            var justified = justifies && !cursor.Done && !cursor.AtLineBreak;
            if (justified) JustifyOnce(line, lineWidth);

            lines.Add(new FormattedLine(
                line, incoming, start,
                Math.Min(line.Length, Math.Max(0, _paras[index].Length - start)),
                line.Height, lineWidth, justified, lead));
        }

        return lines;
    }

    /// <summary>
    /// Lays out a list marker in the formatting of the text it labels, so a
    /// bullet next to a heading is the size of the heading.
    /// </summary>
    private TextLayout BuildMarkerLayout(Paragraph paragraph, string marker, string? font = null)
    {
        var format = paragraph.Runs.Count > 0
            ? paragraph.Runs[0].Format
            : CharacterFormat.Default;

        // The marker takes the text's font and colour but never its emphasis —
        // a bold word should not drag the bullet bold with it. A level may name
        // a font of its own, for a symbol bullet.
        var plain = format with { Underline = false, Strikethrough = false, Position = VerticalPosition.Normal };
        if (!string.IsNullOrEmpty(font)) plain = plain with { FontFamily = font, Bold = false, Italic = false };

        return new TextLayout(
            marker,
            TypefaceFor(plain),
            plain.FontSize * Scale,
            BrushFor(plain),
            Avalonia.Media.TextAlignment.Right,
            TextWrapping.NoWrap);
    }

    /// <summary>
    /// The width layout is keyed on, in DIPs: when it changes, everything is
    /// laid out again. On paper and on the grid each section has its own
    /// width (<see cref="ColumnWidthOf"/>); a change to any of them invalidates
    /// the layout directly, so this need only follow the window in draft view.
    /// </summary>
    private double TextWidthFor(double controlWidth) => ViewMode switch
    {
        EditorViewMode.Page => _document.PageSetup.ContentWidth * Scale,
        EditorViewMode.Text => TextModeProjection.ColumnsFor(_document.PageSetup.ContentWidth) * TextCell.Width,
        _ => Math.Max(40, controlWidth - PadLeft - PadRight),
    };

    /// <summary>Each note's number, by the note, as of the last layout.</summary>
    private IReadOnlyDictionary<NoteContent, string> _noteMarkers = new Dictionary<NoteContent, string>();
    private string _noteSignature = "";

    /// <summary>Each caption's number, by its paragraph and place, as of the last layout; and which labels stood where.</summary>
    private IReadOnlyDictionary<Paragraph, IReadOnlyDictionary<int, string>> _sequenceNumbers = new Dictionary<Paragraph, IReadOnlyDictionary<int, string>>();
    private string _sequenceSignature = "";

    /// <summary>Which notes stand where: the same only while no note has been added, removed or moved.</summary>
    private static string NoteSignature(TextDocument document)
    {
        var sb = new StringBuilder();
        foreach (var (_, note) in document.Notes())
            sb.Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(note)).Append(',');
        return sb.ToString();
    }

    private void EnsureLayout(double controlWidth)
    {
        var textWidth = TextWidthFor(controlWidth);
        if (!_layoutDirty && Math.Abs(textWidth - _builtForWidth) < 0.5) return;

        // Notes are numbered by where they stand; a reference laid out with an
        // old number must not be kept, so the numbering is part of the stamp.
        _noteMarkers = NoteNumbering.Markers(_document.Paragraphs);
        _noteSignature = NoteSignature(_document);
        _sequenceNumbers = Captions.Numbers(_document.Paragraphs);
        _sequenceSignature = Captions.Signature(_document.Paragraphs);

        // Kept lines are good only for the zoom, view and colours they were
        // formatted in; anything else, and the cache starts again.
        var stamp = FormattingStamp();
        if (!stamp.Equals(_lineCacheStamp))
        {
            _lineCache.Clear();
            _lineCacheStamp = stamp;
        }
        _layoutGeneration++;

        BuildSections();
        BuildLaid();
        _laidIndex.Clear();
        for (var i = 0; i < Laid.Count; i++) _laidIndex.TryAdd(Laid[i], i);

        // A table set beside a floated picture is narrowed, which means laying
        // its cells out again at that width: once the layout has found where
        // such tables are, it runs again with them so. Nothing before a table
        // moves when it narrows, so the pictures it meets stay where they were;
        // a third run settles one that a narrowed table above moved.
        _tableBeside.Clear();
        for (var pass = 0; ; pass++)
        {
            BuildParagraphInfo(controlWidth);
            PrefetchLines();   // a long document's lines, formatted ahead on every core (DocumentEditor.Prefetch.cs)
            if (ViewMode == EditorViewMode.Page) ArrangePages(controlWidth, PageGeometry.Sheets);
            else if (ViewMode == EditorViewMode.Text) ArrangePages(controlWidth, PageGeometry.Grid);
            else ArrangeDraft(controlWidth);

            var settled = _besideNext.Count == _tableBeside.Count &&
                          _besideNext.All(b => _tableBeside.TryGetValue(b.Key, out var was) && Math.Abs(was - b.Value) < 0.5);

            // Cross-references to pages show the numbers the last layout gave; when
            // this one moved a heading to another page, they are set again with the new.
            if (_pages.Count > 0 && CrossReferences.All(_document).Any(r => r.Reference.Kind == CrossRefKind.Page) &&
                !_headingPages.OrderBy(p => p.Key).SequenceEqual(_refPages.OrderBy(p => p.Key)))
            {
                _refPages = new Dictionary<int, string>(_headingPages);
                _lineCache.Clear();
                if (pass < 2) continue;
            }
            // An index shows the pages the last layout gave its marks; when this one moved one, it is set again.
            if (ResolveIndexPages() && pass < 2) continue;
            if (settled || pass >= 2) break;
            _tableBeside = new Dictionary<int, double>(_besideNext);
        }

        _builtForWidth = textWidth;
        _layoutDirty = false;
        _selectionDirty = true;

        // Paragraphs this layout did not use are gone, or changed: let them go.
        foreach (var gone in _lineCache.Where(e => e.Value.Generation != _layoutGeneration).Select(e => e.Key).ToList())
            _lineCache.Remove(gone);
    }

    /// <summary>
    /// Works out what is fixed about every paragraph, and formats the ones
    /// whose width cannot depend on where they land.
    /// </summary>
    private void BuildParagraphInfo(double controlWidth)
    {
        _paras.Clear();
        _cellLines.Clear();
        _cellFloats.Clear();
        _cellContentHeights.Clear();
        _tableCells.Clear();

        var scale = Scale;
        _regions = TableRegions.FindAll(Laid);
        _nestedRegions = TableRegions.FindNested(Laid);

        // Markers are derived from the whole document, never stored, so editing
        // one item cannot leave the rest numbered wrongly.
        var markers = _document.ListMarkerInfo();

        var offset = 0;
        for (var i = 0; i < Laid.Count; i++)
        {
            var paragraph = Laid[i];
            var pf = paragraph.Format;

            // A paragraph in a table wraps to its cell, not the page; and the
            // page is its own section's.
            var textWidth = ColumnWidthOf(i, controlWidth);
            var cellWidth = CellContentWidth(i, textWidth, scale);
            var column = cellWidth ?? textWidth;
            var nominal = Math.Max(20, column - (pf.EffectiveIndentLeft + pf.IndentRight) * scale);

            var info = new ParaInfo
            {
                Start = offset,
                Length = paragraph.Length,
                Marker = markers[i].Text.Length == 0 ? null : BuildMarkerLayout(paragraph, markers[i].Text, markers[i].Font),
                MarkerPlace = markers[i].NumberAt == null ? null : markers[i],
                NominalWidth = nominal,
                InCell = cellWidth != null,
                CellWidth = cellWidth ?? 0,
            };

            // A definition's number too wide for the room before the text: the first line goes on
            // to the next half-inch stop past it, from the paragraph's indent, as Word's tab does.
            if (info.Marker != null && info.MarkerPlace is { NumberAt: { } numberAt } place)
            {
                var width = info.Marker.Width / scale;
                var left = place.Align switch { ListNumberAlign.Right => numberAt - width, ListNumberAlign.Center => numberAt - width / 2, _ => numberAt };
                var textAt = pf.ListTextAt ?? (pf.ListLevel + 1) * ParagraphFormat.ListIndentPerLevel;
                var end = left + width;   // as Word's tab: to the text's position whenever the number ends short of it
                if (end > textAt + 0.01) info.ListLead = (Math.Ceiling(end / 36) * 36 - textAt) * scale;
            }

            info.LineHeight = SpacedLineHeight(paragraph, nominal);
            BuildDropCap(info, paragraph);

            // Floating pictures, in the body or in a cell: a cell's float
            // wraps the cell's own text, laid out below.
            var within = 0;
            foreach (var run in paragraph.Runs)
            {
                if (run.Image is { IsFloating: true } floating)
                    info.Floats.Add((offset + within, floating));

                within += run.Length;
            }

            _paras.Add(info);
            offset += paragraph.Length + 1;   // + the paragraph break
        }

        // Tables fitted to their contents (Phase 61): measured now each paragraph is known, their cells widened or narrowed to suit.
        FitTablesToContents(controlWidth);

        // Cell paragraphs up front, so a row's height is known before the row
        // has to be placed. A cell with a floated picture is laid out as a
        // whole, the picture narrowing the lines beside it.
        // Every table at every depth, each cell's own paragraphs: those of a
        // table nested in it are its own cells' business. A cell holding a
        // nested table formats its paragraphs plainly; one holding only
        // paragraphs can wrap them round a floated picture.
        foreach (var region in _nestedRegions)
        {
            foreach (var cell in region.Cells())
            {
                var paragraphs = OwnParagraphs(region, cell);
                if (paragraphs.Count == 0) continue;

                var nests = region.Cell(cell.Row, cell.Column).Count > paragraphs.Count;
                if (!nests && paragraphs.Any(i => _paras[i].Floats.Count > 0))
                {
                    LayOutCellWithFloats(paragraphs, region.Depth);
                    continue;
                }

                foreach (var i in paragraphs)
                    if (_paras[i].InCell) _cellLines[i] = FormatFixed(i, _paras[i].NominalWidth);
            }
        }

        // Anything in a cell the walk above did not reach, as it always was.
        for (var i = 0; i < _paras.Count; i++)
        {
            if (_paras[i].InCell && !_cellLines.ContainsKey(i)) _cellLines[i] = FormatFixed(i, _paras[i].NominalWidth);
        }

        BuildFlow();
    }

    /// <summary>
    /// A cell's paragraphs and its floated pictures, laid out down the cell's
    /// content area from its top, as the page lays out the body: each picture
    /// from the top of the paragraph it is anchored in, against the cell's
    /// side, and each line narrowed to what the pictures leave. The pictures'
    /// positions are kept relative to the cell, to be placed with it, and the
    /// cell is at least as tall as its lowest picture.
    /// </summary>
    private void LayOutCellWithFloats(IReadOnlyList<int> paragraphs, int depth)
    {
        var scale = Scale;
        var gutter = ImageContent.FloatGutter * scale;
        var width = _paras[paragraphs[0]].CellWidth;
        var floats = new List<CellFloat>();
        var y = 0.0;

        (double X, double Width) Free(double from, double span, double top, double height, double lineHeight = double.NaN)
        {
            var left = from;
            var right = from + span;
            foreach (var f in floats)
            {
                var reserved = f.Image.Wrap == ImageWrap.Left
                    ? f.Bounds.WithWidth(f.Bounds.Width + gutter)
                    : new Rect(f.Bounds.X - gutter, f.Bounds.Y, f.Bounds.Width + gutter, f.Bounds.Height);
                Narrow(ref left, ref right, f.Image, f.Bounds, reserved, top, height, lineHeight);
            }
            return (left, Math.Max(8, right - left));
        }

        foreach (var index in paragraphs)
        {
            var info = _paras[index];
            var pf = Laid[index].Format;
            y += pf.SpaceBefore * scale;

            var nominalHeight = double.IsNaN(info.LineHeight) ? 1 : info.LineHeight;
            foreach (var (absOffset, image) in info.Floats)
            {
                var (freeX, freeWidth) = Free(0, width, y, nominalHeight);
                var w = Math.Min(image.Width * scale, freeWidth);
                var x = image.Wrap == ImageWrap.Left ? freeX : freeX + freeWidth - w;
                floats.Add(new CellFloat(index, absOffset, image, new Rect(x, y, w, image.Height * scale)));
            }

            var indentLeft = pf.EffectiveIndentLeft * scale;
            var indentRight = pf.IndentRight * scale;
            var justifies = pf.Alignment == ParagraphAlignment.Justify;
            var cursor = new LineCursor(LayoutPlan(Laid[index], info.LineHeight));
            var lines = new List<FormattedLine>();

            while (!cursor.Done && lines.Count < 4096)
            {
                var lead = (cursor.Index == 0 ? pf.FirstLineLead * scale + ListLead(index) : 0) + DropLead(index, lines.Count);
                var span = Math.Max(20, width - indentLeft - lead - indentRight);
                var (freeX, freeWidth) = Free(indentLeft + lead, span, y, nominalHeight);
                var incoming = cursor.Incoming;
                var start = cursor.Index;

                var line = FormatToFit(cursor, ref freeX, ref freeWidth,
                    h => Free(indentLeft + lead, span, y, nominalHeight, h));
                if (line == null) break;
                cursor.Advance(line);

                var justified = justifies && !cursor.Done && !cursor.AtLineBreak;
                if (justified) JustifyOnce(line, freeWidth);

                lines.Add(new FormattedLine(
                    line, incoming, start,
                    Math.Min(line.Length, Math.Max(0, info.Length - start)),
                    line.Height, freeWidth, justified, freeX - indentLeft));
                y += line.Height;
            }

            _cellLines[index] = lines;
            y += pf.SpaceAfter * scale;
        }

        _cellFloats[(depth, paragraphs[0])] = floats;
        _cellContentHeights[(depth, paragraphs[0])] = Math.Max(y, floats.Count == 0 ? 0 : floats.Max(f => f.Bounds.Bottom));
    }

    /// <summary>Total height of a paragraph's pre-formatted cell lines.</summary>
    private double CellHeight(int index) =>
        _cellLines.TryGetValue(index, out var lines) ? lines.Sum(l => l.Height) : 0;

    // ========================================
    // FLOATING PICTURES
    // ========================================

    /// <summary>
    /// The part of a column still free at a vertical position, after any
    /// floating pictures crossing it have taken their share.
    ///
    /// The span is queried with the line's *nominal* height, because a line's
    /// real height is only known once it has been formatted — and formatting is
    /// what needs the width. Erring towards the nominal height excludes a line
    /// that merely grazes a picture, which is the safe direction: text is never
    /// laid over the image.
    /// </summary>
    private (double X, double Width) ColumnAt(
        double columnX, double columnWidth, double y, double height, int page, double lineHeight = double.NaN)
    {
        var left = columnX;
        var right = columnX + columnWidth;

        foreach (var box in _floats)
        {
            if (box.Page != page || box.InCell) continue;         // a float belongs to its sheet, or its cell
            if (box.Reserved.Right <= columnX + 0.01 ||
                box.Reserved.X >= columnX + columnWidth - 0.01) continue;   // and to its own column

            Narrow(ref left, ref right, box.Image, box.Bounds, box.Reserved, y, height, lineHeight);
        }

        return (left, Math.Max(8, right - left));
    }

    /// <summary>
    /// Takes one floated picture's share of a line's span between two heights.
    /// Square wrapping keeps out of its whole reserved rectangle. Tight and
    /// through come in as far as its outline over the line's height — or not
    /// at all where the picture is transparent all the way across.
    ///
    /// The span is first asked for with the nominal height, before the line
    /// exists. An outline can widen within a line, so once the line is formed
    /// its real height (<paramref name="lineHeight"/>) is asked about again;
    /// a square picture's answer never changes, so square layouts do not.
    /// </summary>
    private void Narrow(ref double left, ref double right, ImageContent image, Rect bounds, Rect reserved,
                        double y, double height, double lineHeight = double.NaN)
    {
        var onLeft = image.Wrap == ImageWrap.Left;
        var outline = image.WrapsToOutline && bounds.Height > 0 ? ImageOutline.Of(image) : null;
        if (outline != null && !double.IsNaN(lineHeight)) height = Math.Max(height, lineHeight);

        if (reserved.Bottom <= y + 0.01) return;        // finished above this line
        if (reserved.Y >= y + height - 0.01) return;    // starts below it

        if (outline != null)
        {
            var top = (Math.Max(y, bounds.Y) - bounds.Y) / bounds.Height;
            var foot = (Math.Min(y + height, bounds.Bottom) - bounds.Y) / bounds.Height;
            if (foot <= top || outline.Extent(top, foot) is not { } extent) return;

            var gutter = ImageContent.FloatGutter * Scale;
            if (onLeft) left = Math.Max(left, bounds.X + extent.To * bounds.Width + gutter);
            else right = Math.Min(right, bounds.X + extent.From * bounds.Width - gutter);
            return;
        }

        if (onLeft) left = Math.Max(left, reserved.Right);
        else right = Math.Min(right, reserved.X);
    }

    /// <summary>
    /// Formats the next line to a free span, then asks for the span again over
    /// the line's real height — an outline-wrapped picture can be wider lower
    /// down a line than at its top — and formats it again, narrower, if it
    /// must. A few rounds at most: a narrower line is seldom taller.
    /// </summary>
    private static TextLine? FormatToFit(LineCursor cursor, ref double freeX, ref double freeWidth,
                                         Func<double, (double X, double Width)> spanOver)
    {
        var line = cursor.Format(freeWidth);
        for (var round = 0; line != null && round < 3; round++)
        {
            var (x, width) = spanOver(line.Height);
            if (Math.Abs(x - freeX) < 0.01 && Math.Abs(width - freeWidth) < 0.01) break;

            (freeX, freeWidth) = (x, width);
            line = cursor.Format(freeWidth);
        }
        return line;
    }

    /// <summary>
    /// Positions the floating pictures anchored in a paragraph, at the height
    /// the paragraph starts. Returns their lowest edge, so a caller can tell
    /// whether they fit where they have been put.
    /// </summary>
    private double PlaceFloats(
        int paragraph, double columnX, double columnWidth, double y, int page)
    {
        var scale = Scale;
        var gutter = ImageContent.FloatGutter * scale;
        var bottom = y;

        foreach (var (absOffset, image) in _paras[paragraph].Floats)
        {
            // Stack against whatever is already floating here, so two pictures
            // on the same side sit side by side rather than on top of one
            // another.
            var nominal = _paras[paragraph].LineHeight;
            var probe = double.IsNaN(nominal) ? 1 : nominal;
            var (freeX, freeWidth) = ColumnAt(columnX, columnWidth, y, probe, page);

            var width = Math.Min(image.Width * scale, freeWidth);
            var height = image.Height * scale;

            var x = image.Wrap == ImageWrap.Left ? freeX : freeX + freeWidth - width;

            var bounds = new Rect(x, y, width, height);
            var reserved = image.Wrap == ImageWrap.Left
                ? bounds.WithWidth(width + gutter)
                : new Rect(x - gutter, y, width + gutter, height);

            _floats.Add(new FloatBox
            {
                Para = paragraph,
                AbsOffset = absOffset,
                Image = image,
                Bounds = bounds,
                Reserved = reserved,
                Page = page,
            });

            bottom = Math.Max(bottom, bounds.Bottom);
        }

        return bottom;
    }

    /// <summary>The floated picture under a point, topmost first, or null.</summary>
    private FloatBox? FloatAt(Point point)
    {
        for (var i = _floats.Count - 1; i >= 0; i--)
        {
            if (_floats[i].Bounds.Contains(point)) return _floats[i];
        }
        return null;
    }

    /// <summary>Raised when the right-click menu asks for the picture dialog.</summary>
    public event EventHandler? ImageSizeRequested;

    /// <summary>Lowest edge of the floats crossing a vertical position.</summary>
    private double FloatBottomBelow(double y, int page)
    {
        var bottom = y;
        foreach (var box in _floats)
        {
            if (box.Page != page || box.InCell) continue;
            if (box.Reserved.Bottom <= y + 0.01) continue;
            bottom = Math.Max(bottom, box.Reserved.Bottom);
        }
        return bottom;
    }

    /// <summary>
    /// Tables set beside a floated picture, by their first paragraph, and the
    /// width in points their cells are laid out to: this layout's, and the
    /// next one's as this layout finds them (see <see cref="EnsureLayout"/>).
    /// </summary>
    private Dictionary<int, double> _tableBeside = new();
    private readonly Dictionary<int, double> _besideNext = new();

    /// <summary>Where a table beside a picture was put, so its later bands in the same column line up with its first.</summary>
    private readonly Dictionary<int, (int Page, int Column, double X)> _besideAt = new();

    /// <summary>The width a table is laid out to: the column's, or the narrower room beside a picture it was given.</summary>
    private double TableWidth(TableRegion region, double width) =>
        _tableBeside.TryGetValue(region.FirstParagraph, out var points) ? Math.Min(width, points * Scale) : width;

    /// <summary>
    /// Where a table's first band goes among the floated pictures at its top,
    /// as Word sets a table by a picture: at the column's left when none is
    /// there; beside it, as it is, when it fits; beside it narrowed to the room
    /// there, when that is an inch and a third of the column or more (the
    /// width in points then given); null when it must go below them instead.
    /// </summary>
    private (double X, double? Points)? BesideFloats(TableRegion region, double slotX, double width, double top, double height, int page)
    {
        var scale = Scale;
        double left = slotX, right = slotX + width;
        foreach (var box in _floats)
        {
            if (box.Page != page || box.InCell) continue;
            if (box.Reserved.Right <= slotX + 0.01 || box.Reserved.X >= slotX + width - 0.01) continue;
            if (box.Reserved.Bottom <= top + 0.01 || box.Reserved.Y >= top + height - 0.01) continue;
            if (box.Image.Wrap == ImageWrap.Left) left = Math.Max(left, box.Reserved.Right);
            else right = Math.Min(right, box.Reserved.X);
        }

        var room = right - left;
        if (room >= width - 0.5) return (slotX, null);
        var natural = WidthsOf(region, width / scale).Sum() * scale;
        if (natural <= room + 0.5) return (left, null);
        if (room >= Math.Max(72 * scale, width / 3)) return (left, room / scale);
        return null;
    }

    /// <summary>Wrapping width for a paragraph inside a table cell, or null.</summary>
    private double? CellContentWidth(int paragraphIndex, double textWidth, double scale)
    {
        // Table by table, from the outermost in: each cell's content width is
        // the width the table inside it shares out.
        var levels = Laid[paragraphIndex].Format.TableLevels();
        double? content = null;
        var available = textWidth;

        for (var depth = 0; depth < levels.Count; depth++)
        {
            var region = depth == 0
                ? TableRegions.At(_regions, paragraphIndex)
                : _nestedRegions.FirstOrDefault(r => r.Depth == depth && r.Contains(paragraphIndex));
            if (region == null) return content;

            // The region's view of the cell, so the span is the one layout uses.
            var tagged = levels[depth].Cell;
            var cell = region.CellAt(
                Math.Clamp(tagged.Row, 0, region.RowCount - 1),
                Math.Clamp(tagged.Column, 0, region.ColumnCount - 1));
            if (cell == null) return content;

            // Column widths are in points; the available width arrives in DIPs.
            // The body's table may have been given the room beside a picture.
            if (depth == 0) available = TableWidth(region, available);
            var columns = WidthsOf(region, available / scale);
            var insets = CellInsets(region.Format, scale);
            available = Math.Max(InTextMode ? TextCell.Width : 20, SpanWidth(columns, cell) * scale - insets.Left - insets.Right);
            content = available;
        }
        return content;
    }

    /// <summary>Width of the grid columns a cell spans, in the units of <paramref name="columns"/>.</summary>
    private static double SpanWidth(IReadOnlyList<double> columns, TableCellRef cell)
    {
        var width = 0.0;
        for (var c = cell.Column; c <= cell.LastColumn; c++)
            width += columns[Math.Min(c, columns.Count - 1)];
        return width;
    }

    // ========================================
    // FLOW
    // ========================================

    /// <summary>
    /// What gets placed, in order: a loose paragraph, or a band of table rows.
    ///
    /// Rows are placed as a unit because a row split down the middle of a page
    /// is worse than a page break before it, and because a row's height is the
    /// tallest cell in it — not knowable paragraph by paragraph. A band is
    /// usually one row; a cell merged downwards ties the rows it spans into one
    /// band, since its borders and text cannot be cut by a page break either.
    /// </summary>
    private readonly record struct FlowItem(int Paragraph, TableRegion? Region, int Row, int RowCount)
    {
        public bool IsTableRow => Region != null;
    }

    private readonly List<FlowItem> _flow = new();
    private IReadOnlyList<TableRegion> _regions = Array.Empty<TableRegion>();

    private void BuildFlow()
    {
        _flow.Clear();

        var index = 0;
        while (index < Laid.Count)
        {
            var region = TableRegions.At(_regions, index);

            if (region == null)
            {
                _flow.Add(new FlowItem(index, null, 0, 0));
                index++;
                continue;
            }

            for (var row = 0; row < region.RowCount;)
            {
                var band = region.BandFrom(row);
                _flow.Add(new FlowItem(region.FirstParagraph, region, row, band));
                row += band;
            }

            index = region.LastParagraph + 1;
        }
    }

    /// <summary>Height of a cell's paragraphs, without padding.</summary>
    private double CellContentHeight(TableRegion region, TableCellRef cell, double scale)
    {
        var paragraphs = region.Cell(cell.Row, cell.Column);
        if (paragraphs.Count > 0 && _cellContentHeights.TryGetValue((region.Depth, paragraphs[0]), out var laidOut)) return laidOut;

        // Its paragraphs, and each table nested in it at its full height.
        var height = 0.0;
        foreach (var (index, table) in CellItems(region, cell))
        {
            if (table != null) { height += BandHeight(table, 0, table.RowCount, scale); continue; }
            var format = Laid[index].Format;
            height += (format.SpaceBefore + format.SpaceAfter) * scale + CellHeight(index);
        }
        return height;
    }

    /// <summary>
    /// The height of each row in a band, padding included.
    ///
    /// Each row first takes its tallest single-row cell. A merged cell then
    /// gets whatever extra it still needs added to the last row it spans —
    /// Word's rule, and the one that leaves the rows above it undisturbed.
    /// Merged cells are settled shortest first, so one ending higher up has
    /// had its say before a taller one sharing those rows is measured.
    /// </summary>
    private double[] MeasureTableBand(TableRegion region, int firstRow, int rowCount, double scale)
    {
        var insets = CellInsets(region.Format, scale);
        var vertical = insets.Top + insets.Bottom;
        var heights = new double[rowCount];

        // An empty row still needs to be clickable. (12pt is also exactly one
        // line of text mode's grid.)
        Array.Fill(heights, 12 * scale + vertical);

        var tall = new List<TableCellRef>();

        foreach (var cell in region.Cells())
        {
            if (cell.Row < firstRow || cell.Row >= firstRow + rowCount) continue;

            if (cell.RowSpan > 1) { tall.Add(cell); continue; }

            var needed = CellContentHeight(region, cell, scale) + vertical;
            heights[cell.Row - firstRow] = Math.Max(heights[cell.Row - firstRow], needed);
        }

        // A row's own height: at least it, before merged cells have their say;
        // exactly it, whatever its text, after (the text screen keeps its lines).
        var rules = InTextMode ? null : region.Format.RowHeights;
        if (rules is { Count: > 0 })
            for (var r = 0; r < rowCount; r++)
                if (region.Format.RowHeightOf(firstRow + r) > 0)
                    heights[r] = Math.Max(heights[r], region.Format.RowHeightOf(firstRow + r) * scale);

        foreach (var cell in tall.OrderBy(c => c.LastRow))
        {
            var needed = CellContentHeight(region, cell, scale) + vertical;

            var first = cell.Row - firstRow;
            var last = Math.Min(cell.LastRow - firstRow, rowCount - 1);

            var have = 0.0;
            for (var r = first; r <= last; r++) have += heights[r];

            if (needed > have) heights[last] += needed - have;
        }

        if (rules is { Count: > 0 })
            for (var r = 0; r < rowCount; r++)
                if (region.Format.RowHeightOf(firstRow + r) < 0)
                    heights[r] = -region.Format.RowHeightOf(firstRow + r) * scale;

        return heights;
    }

    /// <summary>
    /// The height a band takes in the flow. On the grid, the band holding a
    /// table's last row also carries the closing line of rule beneath it.
    /// </summary>
    private double BandHeight(TableRegion region, int firstRow, int rowCount, double scale)
    {
        var height = MeasureTableBand(region, firstRow, rowCount, scale).Sum();
        if (InTextMode && firstRow + rowCount >= region.RowCount) height += TextCell.Height;
        return height;
    }

    /// <summary>
    /// The header row to repeat above a band that starts a page or column the
    /// table continues onto, and its height; (0, 0) for none.
    ///
    /// Only row 0 marked as a header, standing as a band of its own: one tied
    /// to the rows below it by a merged cell cannot be repeated without
    /// cutting that cell. A header taller than half the page is not repeated
    /// either, or it would leave little room for anything else on each page.
    /// </summary>
    private (int Rows, double Height) RepeatedHeader(TableRegion region, int bandRow, double pageRoom)
    {
        var rows = HeaderBlock(region);
        if (rows == 0 || bandRow < rows) return (0, 0);

        var height = MeasureTableBand(region, 0, rows, Scale).Sum();
        return height > pageRoom / 2 ? (0, 0) : (rows, height);
    }

    /// <summary>
    /// The header rows a table can repeat: all of them, when they end on a
    /// band boundary — no merged cell ties the last to the row below — else
    /// none. Shared with the PDF writer's rule in spirit: a header that cannot
    /// stand alone is not repeated anywhere.
    /// </summary>
    private static int HeaderBlock(TableRegion region)
    {
        var rows = Math.Min(region.Format.HeaderRows, region.RowCount);
        if (rows <= 0) return 0;

        var end = 0;
        while (end < rows) end += Math.Max(1, region.BandFrom(end));
        return end == rows ? rows : 0;
    }

    /// <summary>
    /// Places a band of rows: every cell anchored in it, with its paragraphs'
    /// pre-formatted lines and a box for its borders. Returns the band's height
    /// in the flow, which is <see cref="BandHeight"/>. A <paramref name="repeat"/>ed
    /// header's lines go to <see cref="_repeatedLines"/>, to be drawn only.
    /// </summary>
    private double PlaceTableBand(
        TableRegion region, int firstRow, int rowCount, double originX, double top,
        double textWidth, double scale, int page, bool repeat = false)
    {
        var into = repeat ? _repeatedLines : _lines;
        var format = region.Format;
        var insets = CellInsets(format, scale);
        var columns = WidthsOf(region, textWidth / scale);

        var heights = MeasureTableBand(region, firstRow, rowCount, scale);

        // Where each row and column starts, so a cell's box is its span's.
        var rowTops = new double[rowCount + 1];
        rowTops[0] = top;
        for (var r = 0; r < rowCount; r++) rowTops[r + 1] = rowTops[r] + heights[r];

        var columnLefts = new double[region.ColumnCount + 1];
        columnLefts[0] = originX;
        for (var c = 0; c < region.ColumnCount; c++)
            columnLefts[c + 1] = columnLefts[c] + columns[Math.Min(c, columns.Count - 1)] * scale;

        foreach (var cell in region.Cells())
        {
            if (cell.Row < firstRow || cell.Row >= firstRow + rowCount) continue;

            var x = columnLefts[cell.Column];
            var width = columnLefts[Math.Min(cell.LastColumn + 1, region.ColumnCount)] - x;
            var cellTop = rowTops[cell.Row - firstRow];
            var height = rowTops[Math.Min(cell.LastRow + 1 - firstRow, rowCount)] - cellTop;

            _tableCells.Add(new TableCellBox
            {
                Bounds = new Rect(x, cellTop, width, height),
                Header = format.IsHeaderRow(cell.Row),
                Repeat = repeat,
                Format = format,
                Look = StyleLookOf(region, cell),
            });

            var cellWidth = Math.Max(width - insets.Left - insets.Right, 1);
            var y = cellTop + insets.Top;
            var cellParagraphs = region.Cell(cell.Row, cell.Column);

            // In a row of exactly its height, text past the cell's foot is cut
            // off, as Word cuts it: still there, and still reached by the caret.
            var cut = format.RowHeightOf(cell.LastRow) < 0 && !InTextMode ? cellTop + height : double.PositiveInfinity;
            Rect ClipFor(double lineTop, double lineHeight)
            {
                var clip = new Rect(x + insets.Left, lineTop, cellWidth, Math.Max(lineHeight, 1));
                return clip.Bottom <= cut ? clip : new Rect(clip.X, lineTop, cellWidth, Math.Max(0, cut - lineTop));
            }

            // The cell's floated pictures, where its up-front layout put them.
            if (cellParagraphs.Count > 0 && _cellFloats.TryGetValue((region.Depth, cellParagraphs[0]), out var cellFloats))
                foreach (var f in cellFloats)
                    _floats.Add(CellFloatBox(f, x + insets.Left, y, page));

            foreach (var (index, nested) in CellItems(region, cell))
            {
                // A table nested in the cell, placed whole at the cell's width.
                if (nested != null)
                {
                    y += PlaceTableBand(nested, 0, nested.RowCount, x + insets.Left, y, cellWidth, scale, page, repeat);
                    continue;
                }

                var info = _paras[index];
                var paragraphFormat = Laid[index].Format;

                y += paragraphFormat.SpaceBefore * scale;

                var lines = _cellLines.TryGetValue(index, out var l) ? l : new List<FormattedLine>();
                var first = true;

                foreach (var line in lines)
                {
                    into.Add(new PlacedLine
                    {
                        Para = index,
                        Line = line.Line,
                        Incoming = line.Incoming,
                        InnerStart = line.InnerStart,
                        InnerLength = line.InnerLength,
                        X = x + insets.Left + paragraphFormat.EffectiveIndentLeft * scale + line.XOffset + GridNudge(line.Line),
                        Y = y,
                        Height = line.Height,
                        ColumnWidth = line.ColumnWidth,
                        Justified = line.Justified,
                        Clip = ClipFor(y, line.Height),
                        First = first,
                        Page = page,
                        AbsStart = info.Start + line.InnerStart,
                        AbsEnd = info.Start + line.InnerStart + line.InnerLength,
                    });

                    y += line.Height;
                    first = false;
                }

                y += paragraphFormat.SpaceAfter * scale;
            }
        }

        return BandHeight(region, firstRow, rowCount, scale);
    }

    /// <summary>A cell's floated picture, placed with the cell's content area at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    private static FloatBox CellFloatBox(CellFloat f, double x, double y, int page)
    {
        var bounds = new Rect(x + f.Bounds.X, y + f.Bounds.Y, f.Bounds.Width, f.Bounds.Height);
        return new FloatBox
        {
            Para = f.Para,
            AbsOffset = f.AbsOffset,
            Image = f.Image,
            Bounds = bounds,
            Reserved = bounds,
            Page = page,
            InCell = true,
        };
    }

    /// <summary>
    /// A band laid out to be cut across pages: each line and cell box with the
    /// piece it falls in and its position within that piece, and each piece's
    /// height. X is relative to the band's left edge.
    /// </summary>
    private sealed class SplitBand
    {
        public readonly List<(int Piece, PlacedLine Line)> Lines = new();
        public readonly List<(int Piece, Rect Box, bool Header, CellLook? Look)> Boxes = new();
        public readonly List<(int Piece, CellFloat Float, double X, double Y)> Floats = new();
        public double[] Heights = Array.Empty<double>();
    }

    /// <summary>
    /// A band of rows too tall for any one page, cut across as many as it
    /// needs — where a row runs on to the next page, as Word lets it.
    ///
    /// The band is laid out down one strip, with cuts where each page's room
    /// ends: the first after <paramref name="firstRoom"/>, then every
    /// <paramref name="fullRoom"/>. A line is never cut: one that would cross
    /// a cut starts the next piece instead, and its row grows to hold it, so
    /// the rows below move down with it. Rows are settled top to bottom, each
    /// from the final position of the rows above. A cell crossing a cut is
    /// drawn as a box on each page, borders and all, as Word draws it.
    /// </summary>
    private SplitBand SplitTableBand(TableRegion region, int firstRow, int rowCount,
                                     double textWidth, double scale, Func<int, double> roomOf)
    {
        var result = new SplitBand();
        var format = region.Format;
        var insets = CellInsets(format, scale);
        var columns = WidthsOf(region, textWidth / scale);
        var heights = MeasureTableBand(region, firstRow, rowCount, scale);

        // Each piece's room is its own: the rest of this slot, then each slot
        // after — a later column on the same page has only as much as the
        // section has below where it starts there, a new page all of its text.
        var cuts = new List<double>();
        double Cut(int piece)                                               // where piece k ends
        {
            while (cuts.Count <= piece)
                cuts.Add((cuts.Count == 0 ? 0 : cuts[^1]) + Math.Max(cuts.Count == 0 ? 0 : 1, roomOf(cuts.Count)));
            return cuts[piece];
        }
        double Start(int piece) => piece == 0 ? 0 : Cut(piece - 1);          // and begins
        int PieceAt(double y)
        {
            var k = 0;
            while (y >= Cut(k)) k++;
            return k;
        }

        var columnLefts = new double[region.ColumnCount + 1];
        for (var c = 0; c < region.ColumnCount; c++)
            columnLefts[c + 1] = columnLefts[c] + columns[Math.Min(c, columns.Count - 1)] * scale;

        var rowTops = new double[rowCount + 1];
        var pendingEnds = new Dictionary<int, double>();    // a row's band index -> lowest content ending in it

        for (var r = 0; r < rowCount; r++)
        {
            foreach (var cell in region.Cells())
            {
                if (cell.Row != firstRow + r) continue;

                var x = columnLefts[cell.Column];
                var width = columnLefts[Math.Min(cell.LastColumn + 1, region.ColumnCount)] - x;
                var cellWidth = Math.Max(width - insets.Left - insets.Right, 1);
                var y = rowTops[r] + insets.Top;
                var cellParagraphs = region.Cell(cell.Row, cell.Column);

                // A floated picture goes where its place in the cell's content
                // falls (local: down the content as first laid out, before any
                // cuts), on the piece its top is on. One that would cross a cut,
                // and fits a piece, starts the next piece instead, and the cell's
                // content from there goes down with it, as a line over a cut does.
                var local = 0.0;
                var pending = cellParagraphs.Count > 0 && _cellFloats.TryGetValue((region.Depth, cellParagraphs[0]), out var cellFloats)
                    ? cellFloats.OrderBy(f => f.Bounds.Y).ToList()
                    : new List<CellFloat>();
                void FloatsBefore(double localBottom)
                {
                    while (pending.Count > 0 && pending[0].Bounds.Y < localBottom - 0.01)
                    {
                        var f = pending[0];
                        pending.RemoveAt(0);
                        var top = y + (f.Bounds.Y - local);
                        var at = PieceAt(top);
                        if (top + f.Bounds.Height > Cut(at) + 0.01 && top > Start(at) + insets.Top + 0.01 &&
                            f.Bounds.Height <= roomOf(at + 1) - insets.Top)
                        {
                            var shift = Start(at + 1) + insets.Top - top;
                            y += shift;
                            top += shift;
                            at++;
                        }
                        result.Floats.Add((at, f, x + insets.Left, top - Start(at) - f.Bounds.Y));
                    }
                }

                foreach (var (index, nested) in CellItems(region, cell))
                {
                    if (nested != null)
                    {
                        // A nested table is kept whole, as a line is: over a cut,
                        // it starts the next piece.
                        var tableHeight = BandHeight(nested, 0, nested.RowCount, scale);
                        FloatsBefore(local + tableHeight);
                        local += tableHeight;
                        var at = PieceAt(y);
                        if (y + tableHeight > Cut(at) + 0.01 && y > Start(at) + insets.Top + 0.01)
                        {
                            at++;
                            y = Start(at) + insets.Top;
                        }

                        // Placed as usual, then taken back into this band's piece.
                        var (linesFrom, cellsFrom, floatsFrom) = (_lines.Count, _tableCells.Count, _floats.Count);
                        PlaceTableBand(nested, 0, nested.RowCount, x + insets.Left, y - Start(at), cellWidth, scale, -1);
                        foreach (var placed in _lines.Skip(linesFrom)) result.Lines.Add((at, placed));
                        foreach (var box in _tableCells.Skip(cellsFrom)) result.Boxes.Add((at, box.Bounds, box.Header, box.Look));
                        _lines.RemoveRange(linesFrom, _lines.Count - linesFrom);
                        _tableCells.RemoveRange(cellsFrom, _tableCells.Count - cellsFrom);
                        _floats.RemoveRange(floatsFrom, _floats.Count - floatsFrom);   // not carried into a split row
                        y += tableHeight;
                        continue;
                    }

                    var info = _paras[index];
                    var paragraphFormat = Laid[index].Format;
                    y += paragraphFormat.SpaceBefore * scale;
                    local += paragraphFormat.SpaceBefore * scale;

                    var first = true;
                    foreach (var line in _cellLines.TryGetValue(index, out var l) ? l : new List<FormattedLine>())
                    {
                        FloatsBefore(local + line.Height);
                        local += line.Height;

                        // Over a cut: this line starts the next piece, below the cell's top inset.
                        var piece = PieceAt(y);
                        if (y + line.Height > Cut(piece) + 0.01 && y > Start(piece) + insets.Top + 0.01)
                        {
                            piece++;
                            y = Start(piece) + insets.Top;
                        }

                        var localY = y - Start(piece);
                        result.Lines.Add((piece, new PlacedLine
                        {
                            Para = index,
                            Line = line.Line,
                            Incoming = line.Incoming,
                            InnerStart = line.InnerStart,
                            InnerLength = line.InnerLength,
                            X = x + insets.Left + paragraphFormat.EffectiveIndentLeft * scale + line.XOffset + GridNudge(line.Line),
                            Y = localY,
                            Height = line.Height,
                            ColumnWidth = line.ColumnWidth,
                            Justified = line.Justified,
                            Clip = new Rect(x + insets.Left, localY, cellWidth, Math.Max(line.Height, 1)),
                            First = first,
                            AbsStart = info.Start + line.InnerStart,
                            AbsEnd = info.Start + line.InnerStart + line.InnerLength,
                        }));

                        y += line.Height;
                        first = false;
                    }

                    y += paragraphFormat.SpaceAfter * scale;
                    local += paragraphFormat.SpaceAfter * scale;
                }
                FloatsBefore(double.MaxValue);   // any below the last line
                foreach (var f in result.Floats.Where(p => p.Float.Para >= 0 && cellParagraphs.Contains(p.Float.Para)))
                    y = Math.Max(y, Start(f.Piece) + f.Y + f.Float.Bounds.Y + f.Float.Bounds.Height);

                // The row this cell ends in must reach its content.
                var last = Math.Min(cell.LastRow - firstRow, rowCount - 1);
                var end = y + insets.Bottom;
                pendingEnds[last] = Math.Max(pendingEnds.TryGetValue(last, out var e) ? e : 0, end);
            }

            var height = heights[r];
            if (pendingEnds.TryGetValue(r, out var needed)) height = Math.Max(height, needed - rowTops[r]);
            rowTops[r + 1] = rowTops[r] + height;
        }

        // On the grid, the band holding a table's last row carries its closing rule.
        var bottom = rowTops[rowCount];
        if (InTextMode && firstRow + rowCount >= region.RowCount) bottom += TextCell.Height;

        // The cell boxes, a piece on each page they cross.
        foreach (var cell in region.Cells())
        {
            if (cell.Row < firstRow || cell.Row >= firstRow + rowCount) continue;

            var x = columnLefts[cell.Column];
            var width = columnLefts[Math.Min(cell.LastColumn + 1, region.ColumnCount)] - x;
            var top = rowTops[cell.Row - firstRow];
            var foot = rowTops[Math.Min(cell.LastRow + 1 - firstRow, rowCount)];

            for (var piece = PieceAt(top); piece <= PieceAt(Math.Max(top, foot - 0.01)); piece++)
            {
                var from = Math.Max(top, Start(piece));
                var to = Math.Min(foot, Cut(piece));
                if (to - from < 0.5) continue;
                result.Boxes.Add((piece, new Rect(x, from - Start(piece), width, to - from), format.IsHeaderRow(cell.Row), StyleLookOf(region, cell)));
            }
        }

        var pieces = PieceAt(Math.Max(0, bottom - 0.01)) + 1;
        result.Heights = new double[pieces];
        for (var piece = 0; piece < pieces; piece++)
            result.Heights[piece] = Math.Min(bottom, Cut(piece)) - Start(piece);

        return result;
    }

    /// <summary>Continuous flow: no page furniture, tables laid out inline.</summary>
    private void ArrangeDraft(double controlWidth)
    {
        _besideNext.Clear();
        _besideAt.Clear();
        _lines.Clear();
        _repeatedLines.Clear();
        _columnRules.Clear();
        _floats.Clear();
        _pages.Clear();
        _sectionMarks.Clear();
        _contentsRows.Clear(); _statRows.Clear(); _indexRows.Clear(); _indexLines.Clear(); _bibliographyRows.Clear();
        _outline = DocumentOutline.Of(_document);
        _figures.Clear();

        var scale = Scale;
        var textWidth = TextWidthFor(controlWidth);
        var y = PadTop;

        foreach (var item in _flow)
        {
            if (item.IsTableRow)
            {
                // A table meeting a floated picture goes beside it, narrowed if
                // need be, as on the page (BesideFloats); else it clears it.
                var draftRegion = item.Region!;
                var draftX = PadLeft;
                if (item.Row == 0 && BesideFloats(draftRegion, PadLeft, textWidth, y, BandHeight(draftRegion, 0, draftRegion.BandFrom(0), scale), -1) is { } nearFloat)
                {
                    draftX = nearFloat.X;
                    if (nearFloat.Points is { } points) _besideNext[draftRegion.FirstParagraph] = points;
                    if (nearFloat.Points != null || Math.Abs(draftX - PadLeft) > 0.01) _besideAt[draftRegion.FirstParagraph] = (-1, 0, draftX);
                }
                else if (_besideAt.TryGetValue(draftRegion.FirstParagraph, out var draftPlace)) draftX = draftPlace.X;
                else y = Math.Max(y, FloatBottomBelow(y, -1));
                y += PlaceTableBand(draftRegion, item.Row, item.RowCount,
                                    draftX, y, TableWidth(draftRegion, textWidth), scale, -1);
                continue;
            }

            var i = item.Paragraph;
            var pf = Laid[i].Format;

            // A page or column break, drawn as Word's draft view draws one.
            if (pf.BreakBefore != BreakKind.None)
            {
                var height = SectionMarkHeight;
                _sectionMarks.Add((new Rect(PadLeft, y, textWidth, height),
                    pf.BreakBefore == BreakKind.Page ? "Page Break" : "Column Break", false));
                y += height;
            }

            y += SpaceBeforeOf(i) * scale;
            y = PlaceParagraph(i, PadLeft, textWidth, y, -1, new Rect(0, 0, 0, 0), controlWidth);

            // A table of contents' rows run on down the column below its line.
            var rowY = y;
            y += PlaceContentsRows(i, h => { var at = (PadLeft, rowY, textWidth, -1); rowY += h; return at; }, _ => { });
            y += PlaceStatBlockRows(i, h => { var at = (PadLeft, rowY, textWidth, -1); rowY += h; return at; }, _ => { });
            // An index's, in its columns, balanced: draft view has no foot of the page.
            y += PlaceIndexRows(i, () => double.PositiveInfinity, () => { }, () => (PadLeft, rowY, textWidth, -1), h => rowY += h);
            y += PlaceBibliographyRows(i, h => { var at = (PadLeft, rowY, textWidth, -1); rowY += h; return at; }, _ => { });

            y += SpaceAfterOf(i) * scale;

            // Draft view has no pages to show a section break by, so it is
            // drawn, as Word draws it, as a labelled rule across the column.
            if (EndsSection(i))
            {
                var height = SectionMarkHeight;
                _sectionMarks.Add((new Rect(PadLeft, y, textWidth, height),
                    SectionFor(i).Format.Break switch
                    {
                        SectionStart.Continuous => "Section Break (Continuous)",
                        SectionStart.OddPage => "Section Break (Odd Page)",
                        SectionStart.EvenPage => "Section Break (Even Page)",
                        _ => "Section Break (Next Page)",
                    },
                    true));
                y += height;
            }

            // Deliberately no clearing here. A picture taller than its own
            // paragraph goes on excluding the paragraphs below it — that is
            // what makes the wrap document-wide rather than anchor-local, and
            // it is the whole reason layout and arrangement were merged.
        }

        ResolveHeadingPages();

        // Nothing may be clipped off the bottom, floats included.
        _totalHeight = Math.Max(y, FloatBottomBelow(0, -1)) + PadBottom;
        _totalWidth = controlWidth;
    }

    /// <summary>
    /// Formats and places one paragraph's lines, narrowing each to whatever a
    /// floating picture has left of the column at that height. Returns the y it
    /// finished at.
    ///
    /// This is where layout and arrangement had to meet. A line's width depends
    /// on where it lands, and where it lands depends on the heights of the
    /// lines above it, so the two cannot be separate passes any more.
    /// </summary>
    private double PlaceParagraph(
        int index, double columnX, double columnWidth, double y,
        int page, Rect clipTemplate, double clipWidth)
    {
        var info = _paras[index];
        var paragraph = Laid[index];
        var pf = paragraph.Format;
        var scale = Scale;

        var indentLeft = pf.EffectiveIndentLeft * scale;
        var indentRight = pf.IndentRight * scale;

        // Any picture anchored here floats from the paragraph's own top.
        PlaceFloats(index, columnX, columnWidth, y, page);

        var justifies = pf.Alignment == ParagraphAlignment.Justify;

        var plan = LayoutPlan(paragraph, info.LineHeight);
        var cursor = new LineCursor(plan);
        var nominalHeight = double.IsNaN(info.LineHeight) ? 1 : info.LineHeight;

        var first = true;
        var guard = 0;
        var dropLine = 0;

        while (!cursor.Done && guard++ < 4096)
        {
            // The first line starts at its own indent, further in or (hanging) further out.
            var lead = (cursor.Index == 0 ? pf.FirstLineLead * scale + ListLead(index) : 0) + DropLead(index, dropLine);
            var spanX = columnX + indentLeft + lead;
            var span = Math.Max(20, columnWidth - indentLeft - lead - indentRight);
            var (freeX, freeWidth) = ColumnAt(spanX, span, y, nominalHeight, page);

            var incoming = cursor.Incoming;
            var innerStart = cursor.Index;

            var line = FormatToFit(cursor, ref freeX, ref freeWidth,
                h => ColumnAt(spanX, span, y, nominalHeight, page, h));
            if (line == null) break;

            cursor.Advance(line);

            var justified = justifies && !cursor.Done && !cursor.AtLineBreak;
            if (justified) JustifyOnce(line, freeWidth);

            var length = Math.Min(line.Length, Math.Max(0, info.Length - innerStart));

            _lines.Add(new PlacedLine
            {
                Para = index,
                Line = line,
                Incoming = incoming,
                InnerStart = innerStart,
                InnerLength = length,
                X = freeX + GridNudge(line),
                Y = y,
                Height = line.Height,
                ColumnWidth = freeWidth,
                Justified = justified,
                Clip = clipTemplate.Width > 0
                    ? new Rect(clipTemplate.X, y, clipTemplate.Width, Math.Max(line.Height, 1))
                    : new Rect(0, y, Math.Max(clipWidth, 1), Math.Max(line.Height, 1)),
                First = first,
                Page = page,
                AbsStart = info.Start + innerStart,
                AbsEnd = info.Start + innerStart + length,
            });

            y += line.Height;
            first = false;
            dropLine++;   // a drop cap spans its first lines (Phase 48)
        }

        return y;
    }

    /// <summary>The lines drawn between columns, where a section asks for them.</summary>
    private readonly List<(Point From, Point To)> _columnRules = new();

    /// <summary>
    /// A rule down the middle of each gap between a section's columns, on
    /// each page, as tall as the section's text there — beside a column that
    /// has text, as Word draws them; an empty column after the last gets none.
    /// </summary>
    private void PlaceColumnRules()
    {
        _columnRules.Clear();

        foreach (var group in _lines.Where(l => l.Page >= 0 && l.Page < _pages.Count)
                                    .GroupBy(l => (l.Page, Section: SectionFor(l.Para).Index)))
        {
            var setup = _sections[group.Key.Section].Setup;
            var columns = Math.Max(1, setup.Columns);
            if (columns < 2 || !setup.LineBetween) continue;

            var content = _pages[group.Key.Page].Content;
            var (lefts, widths) = ColumnLayout(setup);
            int ColumnOf(double x)
            {
                var c = 0;
                while (c + 1 < columns && x - content.X + 0.5 >= lefts[c + 1]) c++;
                return c;
            }

            var top = group.Min(l => l.Y);
            var bottom = group.Max(l => l.Y + l.Height);
            var filled = group.Select(l => ColumnOf(l.X)).ToHashSet();

            for (var c = 1; c < columns; c++)
            {
                if (!filled.Contains(c)) continue;
                var x = content.X + (lefts[c - 1] + widths[c - 1] + lefts[c]) / 2;   // the middle of the gap
                _columnRules.Add((new Point(x, top), new Point(x, bottom)));
            }
        }
    }

    private void DrawColumnRules(DrawingContext context, Pen pen, Rect? within = null)
    {
        foreach (var (from, to) in _columnRules)
            if ((within is not { } area || (from.Y < area.Bottom && to.Y > area.Y)) && OnScreen(from.Y, to.Y))
                context.DrawLine(pen, from, to);
    }

    /// <summary>How pages are laid out in space.</summary>
    private enum PageGeometry
    {
        /// <summary>Sheets of paper on a desk, with margins: page view.</summary>
        Sheets,

        /// <summary>
        /// Text mode: a page is just its lines, back to back, with one row
        /// between pages for the break marker. No paper, no desk.
        /// </summary>
        Grid,
    }

    /// <summary>
    /// Flows the paragraphs onto pages, breaking between lines rather than
    /// between paragraphs — a paragraph longer than a page has to split.
    ///
    /// Text mode uses this too, with <see cref="PageGeometry.Grid"/>: a page of
    /// N lines is a page whatever it looks like, so splitting paragraphs and
    /// keeping table rows whole need no second implementation.
    /// </summary>
    private void ArrangePages(double controlWidth, PageGeometry geometry)
    {
        _besideNext.Clear();
        _besideAt.Clear();
        _lines.Clear();
        _repeatedLines.Clear();
        _floats.Clear();
        _pages.Clear();
        _sectionMarks.Clear();
        _noteBlocks.Clear();
        _noteRoom.Clear();
        _contentsRows.Clear(); _statRows.Clear(); _indexRows.Clear(); _indexLines.Clear(); _bibliographyRows.Clear();
        _outline = DocumentOutline.Of(_document);
        _figures.Clear();
        _frameBoxes.Clear();
        _frameFilling = null;

        var scale = Scale;
        var grid = geometry == PageGeometry.Grid;

        // Each section has its own sheet. Sheets of different sizes share one
        // desk, centred on the widest.
        var widestPaper = grid ? 0 : _sections.Max(s => s.Setup.PageWidth) * scale;
        var deskWidth = Math.Max(controlWidth, widestPaper + DeskMargin * 2);
        var gap = grid ? TextCell.Height : PageGap;

        Sheet SheetFor(PageSetup setup)
        {
            if (grid)
            {
                var cell = TextCell;

                // The left margin in whole columns, as a text screen showed it
                // — a 1-inch margin is ten columns — held so the line still
                // fits in 80.
                var columns = TextModeProjection.ColumnsFor(setup.ContentWidth);
                var marginColumns = Math.Clamp((int)Math.Round(setup.MarginLeft / TextModeProjection.CellWidth),
                                               1, Math.Max(1, 79 - columns));
                var height = TextModeProjection.LinesFor(setup.ContentHeight) * cell.Height;
                return new Sheet(columns * cell.Width, height, columns * cell.Width, height, 0, 0, marginColumns * cell.Width);
            }

            var paperW = setup.PageWidth * scale;
            return new Sheet(
                paperW, setup.PageHeight * scale,
                setup.ContentWidth * scale, setup.ContentHeight * scale,
                setup.MarginLeft * scale, setup.MarginTop * scale,
                Math.Max(DeskMargin, (deskWidth - paperW) / 2));
        }

        var section = _sections[0];
        var sheet = SheetFor(section.Setup);
        var nextTop = grid ? 0 : DeskMargin;
        var pageIndex = -1;

        PageBox StartPage(bool firstOfSection)
        {
            var top = nextTop;
            var box = new PageBox
            {
                Paper = new Rect(sheet.X, top, sheet.PaperWidth, sheet.PaperHeight),
                Content = new Rect(sheet.X + sheet.MarginLeft, top + sheet.MarginTop, sheet.ContentWidth, sheet.ContentHeight),
                Section = section.Index,
                FirstOfSection = firstOfSection,
            };
            _pages.Add(box);
            pageIndex = _pages.Count - 1;
            nextTop = top + sheet.PaperHeight + gap;
            return box;
        }

        var page = StartPage(firstOfSection: true);

        // Text fills a slot: one column of the current section, from where the
        // section starts on this page down to the foot of the text area. With
        // one column the slot is the whole text area, as it always was.
        var (columnLefts, columnWidths) = ColumnLayout(section.Setup);
        var columnWidth = columnWidths.Min();   // what tables are formatted to: they fit any column
        var columns = Math.Max(1, section.Setup.Columns);
        var column = 0;
        var regionTop = page.Content.Y;
        double SlotX() => page.Content.X + columnLefts[column];
        double SlotHeight() => page.Content.Bottom - regionTop;

        var used = 0.0;             // height consumed in the current slot
        var contentH = SlotHeight();
        var textWidth = columnWidths[0];

        // The next column, or the first of the next page.
        void NextSlot()
        {
            if (column < columns - 1)
            {
                column++;
            }
            else
            {
                page = StartPage(firstOfSection: false);
                column = 0;
                regionTop = page.Content.Y;
            }
            used = 0;
            contentH = SlotHeight();
            textWidth = columnWidths[column];
        }

        // The first column of the next page, whatever column this is.
        void NextPage()
        {
            page = StartPage(firstOfSection: false);
            column = 0;
            regionTop = page.Content.Y;
            used = 0;
            contentH = SlotHeight();
            textWidth = columnWidths[0];
        }

        // Footnotes stand at the foot of the page, or, in a section of more
        // than one column, of the column their reference is in, as Word sets
        // them: then the other columns' text runs on beside them. A text
        // screen has no foot of the page to put them at.
        int NoteColumn() => columns > 1 ? column : -1;
        double NoteRoomOf(int key) => _noteRoom.TryGetValue((pageIndex, key), out var room) ? room : 0;

        // The height footnotes take at this slot's foot, rule included: the
        // page-wide ones, and this column's, or for page-wide text the deepest column's.
        double Room()
        {
            if (columns > 1) return NoteRoomOf(-1) + NoteRoomOf(column);
            var deepest = 0.0;
            foreach (var (key, room) in _noteRoom)
                if (key.Page == pageIndex && key.Column >= 0) deepest = Math.Max(deepest, room);
            return NoteRoomOf(-1) + deepest;
        }

        // The footnotes a line or band brings, laid out, and the room they add
        // to the foot: theirs, and the rule's if they are its first.
        (List<NoteBlock>? Blocks, double Extra) NotesFor(IEnumerable<(int Offset, NoteContent Note)> found)
        {
            if (grid) return (null, 0);
            List<NoteBlock>? blocks = null;
            var width = columns > 1 ? textWidth : page.Content.Width;
            foreach (var (offset, note) in found)
                (blocks ??= new()).Add(LayOutNote(note, offset, width));
            if (blocks == null) return (null, 0);
            return (blocks, blocks.Sum(b => b.Height) + (NoteRoomOf(NoteColumn()) == 0 ? NoteRuleSpace * scale : 0));
        }

        void Reserve((List<NoteBlock>? Blocks, double Extra) notes)
        {
            if (notes.Blocks == null) return;
            var key = NoteColumn();
            var extra = NoteRoomOf(key) == 0 ? notes.Blocks.Sum(b => b.Height) + NoteRuleSpace * scale : notes.Blocks.Sum(b => b.Height);
            foreach (var block in notes.Blocks)
            {
                block.Page = pageIndex;
                block.Column = key;
                (block.SlotX, block.SlotWidth) = key < 0 ? (page.Content.X, page.Content.Width) : (SlotX(), textWidth);
                _noteBlocks.Add(block);
            }
            _noteRoom[(pageIndex, key)] = NoteRoomOf(key) + extra;
        }

        for (var flowIndex = 0; flowIndex < _flow.Count; flowIndex++)
        {
            var item = _flow[flowIndex];

            // Into the next section: a new sheet, of the new section's size —
            // or straight on down this one, for a continuous break between
            // sections whose pages agree.
            var next = SectionFor(item.IsTableRow ? item.Region!.FirstParagraph : item.Paragraph);
            if (next.Index != section.Index)
            {
                var nextSheet = SheetFor(next.Setup);
                var carryOn = next.Start == SectionStart.Continuous && nextSheet == sheet;
                var previous = section;
                var previousColumns = columns;
                section = next;
                sheet = nextSheet;
                (columnLefts, columnWidths) = ColumnLayout(section.Setup);
                columnWidth = columnWidths.Min();
                columns = Math.Max(1, section.Setup.Columns);

                if (carryOn)
                {
                    // Single column into single column simply carries on. Into
                    // or out of columns, the new section starts below the old
                    // one's text — its columns balanced first, as Word does.
                    if (previousColumns > 1 || columns > 1)
                    {
                        var bottom = previousColumns > 1
                            ? BalanceColumns(pageIndex, previous.Index, regionTop, previousColumns)
                            : regionTop + used;
                        regionTop = bottom;
                        column = 0;
                        used = 0;
                        contentH = SlotHeight();
                    }
                    textWidth = columnWidths[Math.Min(column, columnWidths.Length - 1)];
                }
                else
                {
                    // A page nothing has been put on yet is reused rather than
                    // left blank.
                    if (used == 0 && column == 0 && !_lines.Any(l => l.Page == pageIndex))
                    {
                        _pages.RemoveAt(pageIndex);
                        nextTop = page.Paper.Y;
                    }
                    page = StartPage(firstOfSection: true);

                    // A section that starts on an odd (or even) page: when this
                    // one's number is the other kind, it is left blank, as the
                    // last page of the section before, and the section starts
                    // on the next.
                    if (section.Start is SectionStart.OddPage or SectionStart.EvenPage && !grid)
                    {
                        var number = PageNumbers()[pageIndex];
                        if (number % 2 == 0 == (section.Start == SectionStart.OddPage))
                        {
                            page.Blank = true;
                            page.FirstOfSection = false;
                            page.Section = previous.Index;
                            page = StartPage(firstOfSection: true);
                        }
                    }

                    column = 0;
                    regionTop = page.Content.Y;
                    used = 0;
                    contentH = SlotHeight();
                    textWidth = columnWidths[Math.Min(column, columnWidths.Length - 1)];
                }
            }

            // A table row is placed whole: split down the middle of a page it
            // would lose its borders and its alignment with the row above. So
            // is a band of rows a merged cell ties together.
            if (item.IsTableRow)
            {
                var region = item.Region!;
                var rowHeight = BandHeight(region, item.Row, item.RowCount, scale);
                var tableWidth = TableWidth(region, columnWidth);

                // A table meeting a floated picture at its top goes beside it,
                // narrowed to the room there if need be (BesideFloats), and its
                // later bands in this column with it; one that cannot, and any
                // other band meeting one, clears the picture.
                var tableX = SlotX();
                (double X, double? Points)? beside = null;
                if (!grid && item.Row == 0 && BesideFloats(region, SlotX(), columnWidth, regionTop + used, rowHeight, pageIndex) is { } found)
                {
                    beside = found;
                    tableX = found.X;
                    if (found.Points is { } points) _besideNext[region.FirstParagraph] = points;
                    if (found.Points != null || Math.Abs(found.X - SlotX()) > 0.01) _besideAt[region.FirstParagraph] = (pageIndex, column, tableX);
                }
                else if (!grid && _besideAt.TryGetValue(region.FirstParagraph, out var besidePlace) && besidePlace.Page == pageIndex && besidePlace.Column == column)
                {
                    beside = (besidePlace.X, null);
                    tableX = besidePlace.X;
                }
                if (beside == null)
                {
                    var afterFloats = FloatBottomBelow(regionTop + used, pageIndex) - regionTop;
                    if (afterFloats > used && afterFloats < contentH) used = afterFloats;
                }

                // The header row, repeated at the top of each page or column
                // the table continues onto, as Word repeats it.
                var (headerRows, headerHeight) = RepeatedHeader(region, item.Row, sheet.ContentHeight);
                void RepeatHeader()
                {
                    if (headerRows == 0 || used > 0) return;
                    PlaceTableBand(region, 0, headerRows, SlotX(), regionTop, tableWidth, scale, pageIndex, repeat: true);
                    used += headerHeight;
                }

                // A band taller than a whole page cannot be kept whole: it
                // runs on across pages, starting here if a line of it fits.
                var fullRoom = sheet.ContentHeight - headerHeight;
                if (rowHeight > fullRoom + 0.5)
                {
                    // Room for about a line, or start on the next page.
                    if (used > 0 && contentH - used < 24 * scale)
                    {
                        NextSlot();
                        tableX = SlotX();
                    }
                    RepeatHeader();

                    // Each piece's room: the rest of this slot; then the section's
                    // later columns on this page, as tall as it is from where it
                    // starts here; then whole pages. Less a repeated header each.
                    var (firstRoom, slotRoom, startColumn) = (contentH - used, SlotHeight() - headerHeight, column);
                    double RoomOf(int piece) =>
                        piece == 0 ? firstRoom : startColumn + piece < columns ? slotRoom : fullRoom;
                    var split = SplitTableBand(region, item.Row, item.RowCount, tableWidth, scale, RoomOf);

                    // Where each piece lands: this slot, then the next ones.
                    var origins = new (double X, double Top, int Page)[split.Heights.Length];
                    for (var piece = 0; piece < split.Heights.Length; piece++)
                    {
                        if (piece > 0)
                        {
                            NextSlot();
                            RepeatHeader();
                        }
                        origins[piece] = (piece == 0 ? tableX : SlotX(), regionTop + used, pageIndex);

                        foreach (var (at, box, header, look) in split.Boxes)
                            if (at == piece)
                                _tableCells.Add(new TableCellBox
                                {
                                    Bounds = new Rect(origins[piece].X + box.X, origins[piece].Top + box.Y, box.Width, box.Height),
                                    Header = header,
                                    Format = region.Format,
                                    Look = look,
                                });

                        foreach (var (at, f, fx, fy) in split.Floats)
                            if (at == piece)
                                _floats.Add(CellFloatBox(f, origins[piece].X + fx, origins[piece].Top + fy, pageIndex));

                        used += split.Heights[piece];
                    }

                    // Lines in the band's own order, which is the text's: finding
                    // the line for an offset relies on _lines running in order.
                    foreach (var (at, line) in split.Lines)
                    {
                        var (x, top, onPage) = origins[at];
                        line.X += x;
                        line.Y += top;
                        line.Clip = new Rect(line.Clip.X + x, line.Clip.Y + top, line.Clip.Width, line.Clip.Height);
                        line.Page = onPage;
                        _lines.Add(line);
                    }
                    continue;
                }

                // The band's footnotes go on its page too.
                var bandNotes = NotesFor(BandFootnotes(region, item.Row, item.RowCount));
                if (used > 0 && used + rowHeight + bandNotes.Extra > contentH - Room())
                {
                    // On in the next column or page: at its left, not the last one's.
                    NextSlot();
                    tableX = SlotX();
                }
                RepeatHeader();

                PlaceTableBand(region, item.Row, item.RowCount, tableX,
                               regionTop + used, tableWidth, scale, pageIndex);
                Reserve(bandNotes);
                used += rowHeight;
                continue;
            }

            var i = item.Paragraph;
            var info = _paras[i];
            var paragraph = Laid[i];
            var pf = paragraph.Format;

            // A framed paragraph stands where its frame puts it, out of the
            // flow, which goes on as if it were not there (DocumentEditor.Frames.cs).
            if (!grid && pf.Frame is { } frame && !pf.InTable)
            {
                PlaceFramed(i, frame, page, pageIndex, regionTop + used, SlotX(), textWidth);
                continue;
            }

            // A page break starts the next page, and a column break the next
            // column (the next page, from the last) — unless nothing is there
            // yet to break away from. One before the document's very first
            // paragraph leaves a blank first page, as Word's break character does.
            if (pf.BreakBefore == BreakKind.Page && (used > 0 || column > 0 || regionTop > page.Content.Y + 0.5 || i == 0))
                NextPage();
            else if (pf.BreakBefore == BreakKind.Column && used > 0)
                NextSlot();

            // Keep with next, keep lines together: what must go on one page
            // (or column) and will not fit what is left of this one, but would
            // fit an empty one, starts the next (DocumentEditor.Keep.cs).
            if (used > 0 && KeepNeed(flowIndex, textWidth, section.Index) is { } keep &&
                keep > contentH - Room() - used - SpaceBeforeOf(i) * scale + 0.5 && keep <= sheet.ContentHeight)
                NextSlot();

            // Space-before is swallowed at the top of a page or column, as in Word.
            if (used > 0) used += SpaceBeforeOf(i) * scale;

            // A floating picture must not be cut in half by a page break, so
            // one that will not fit in what is left takes its anchor paragraph
            // to the next sheet (or column) with it.
            var tallestFloat = info.Floats.Count == 0
                ? 0
                : info.Floats.Max(f => f.Image.Height * scale);

            if (used > 0 && tallestFloat > 0 && used + tallestFloat > contentH) NextSlot();

            // Widow and orphan control: where a page will split the paragraph,
            // two lines at least on each side (DocumentEditor.Widows.cs). A
            // paragraph kept together needs none; one that would leave its
            // first line alone here starts the next page or column.
            var widowHeights = pf.WidowControl && !pf.KeepTogether ? LineHeightsOf(i, textWidth) : null;
            int? WidowBreak(int from)
            {
                if (widowHeights is not { Count: >= 2 } || from >= widowHeights.Count) return null;
                var fit = LinesForSlot(widowHeights, from, contentH - Room() - used);
                return fit > 0 && from + fit < widowHeights.Count ? from + fit : null;
            }
            if (used > 0 && widowHeights is { Count: >= 2 } && LinesForSlot(widowHeights, 0, contentH - Room() - used) == 0)
                NextSlot();
            var widowBreak = WidowBreak(0);
            var widowPlaced = 0;

            PlaceFloats(i, SlotX(), textWidth, regionTop + used, pageIndex);

            var indentLeft = pf.EffectiveIndentLeft * scale;
            var indentRight = pf.IndentRight * scale;

            var justifies = pf.Alignment == ParagraphAlignment.Justify;

            var plan = LayoutPlan(paragraph, info.LineHeight);
            var cursor = new LineCursor(plan);
            var nominalHeight = double.IsNaN(info.LineHeight) ? 1 : info.LineHeight;

            var first = true;
            var guard = 0;

            while (!cursor.Done && guard++ < 8192)
            {
                // The line widow and orphan control sends on to the next page or column.
                if (widowBreak == widowPlaced && used > 0)
                {
                    NextSlot();
                    widowBreak = WidowBreak(widowPlaced);
                    continue;
                }

                var top = regionTop + used;
                var slotX = SlotX();

                var lead = (cursor.Index == 0 ? pf.FirstLineLead * scale + ListLead(i) : 0) + DropLead(i, widowPlaced);
                var spanX = slotX + indentLeft + lead;
                var span = Math.Max(20, textWidth - indentLeft - lead - indentRight);
                var (freeX, freeWidth) = ColumnAt(spanX, span, top, nominalHeight, pageIndex);

                var incoming = cursor.Incoming;
                var innerStart = cursor.Index;

                var line = FormatToFit(cursor, ref freeX, ref freeWidth,
                    h => ColumnAt(spanX, span, top, nominalHeight, pageIndex, h));
                if (line == null) break;

                // The footnotes this line refers to must go on its page, at the foot.
                var lineNotes = NotesFor(FootnotesIn(paragraph, innerStart, innerStart + line.Length)?
                    .Select(n => (info.Start + n.Inner, n.Note)) ?? Enumerable.Empty<(int, NoteContent)>());

                // Break before a line that will not fit, with its footnotes —
                // unless the slot is empty, in which case it cannot fit
                // anywhere and must overflow. The line is discarded and
                // re-formatted at the top of the next column or sheet, where a
                // different float may apply.
                if (used > 0 && used + line.Height + lineNotes.Extra > contentH - Room())
                {
                    NextSlot();
                    widowBreak = WidowBreak(widowPlaced);

                    // The rest of a split paragraph's floats belong to the page
                    // its anchor was on, so they are not re-placed here.
                    continue;
                }

                Reserve(lineNotes);
                cursor.Advance(line);
                widowPlaced++;

                var justified = justifies && !cursor.Done && !cursor.AtLineBreak;
                if (justified) JustifyOnce(line, freeWidth);

                var length = Math.Min(line.Length, Math.Max(0, info.Length - innerStart));

                _lines.Add(new PlacedLine
                {
                    Para = i,
                    Line = line,
                    Incoming = incoming,
                    InnerStart = innerStart,
                    InnerLength = length,
                    X = freeX + GridNudge(line),
                    Y = top,
                    Height = line.Height,
                    ColumnWidth = freeWidth,
                    Justified = justified,
                    Clip = new Rect(slotX, top, textWidth, Math.Max(line.Height, 1)),
                    First = first,
                    Page = pageIndex,
                    AbsStart = info.Start + innerStart,
                    AbsEnd = info.Start + innerStart + length,
                });

                used += line.Height;
                first = false;
            }

            // A table of contents' rows, after its line: each on to the next
            // column or page when this one is full, as lines go.
            PlaceContentsRows(i, h =>
            {
                if (used > 0 && used + h > contentH - Room()) NextSlot();
                return (SlotX(), regionTop + used, textWidth, pageIndex);
            }, h => used += h);

            // A stat block's rows likewise.
            PlaceStatBlockRows(i, h =>
            {
                if (used > 0 && used + h > contentH - Room()) NextSlot();
                return (SlotX(), regionTop + used, textWidth, pageIndex);
            }, h => used += h);

            // An index's, in its own columns: each slot's filled down, the last balanced.
            PlaceIndexRows(i, () => contentH - Room() - used, NextSlot, () => (SlotX(), regionTop + used, textWidth, pageIndex), h => used += h);

            // A bibliography's entries, a row each, an entry kept whole on its page.
            PlaceBibliographyRows(i, h =>
            {
                if (used > 0 && used + h > contentH - Room()) NextSlot();
                return (SlotX(), regionTop + used, textWidth, pageIndex);
            }, h => used += h);

            used += SpaceAfterOf(i) * scale;

            // Deliberately no clearing here: see ArrangeDraft.
        }

        if (!grid)
        {
            // Endnotes, after the text: under a rule, the full width of the page,
            // on to new pages as they need; a note is not split.
            var endnotes = _document.Notes().Where(n => n.Note.Kind == NoteKind.Endnote).ToList();
            if (endnotes.Count > 0)
            {
                var y = Math.Max(regionTop + used,
                    _lines.Where(l => l.Page == pageIndex).Select(l => l.Y + l.Height).DefaultIfEmpty(page.Content.Y).Max())
                    + NoteRuleSpace * scale;
                var firstNote = true;
                foreach (var (offset, note) in endnotes)
                {
                    var block = LayOutNote(note, offset, page.Content.Width);
                    // A note that will not fit goes to a new page, unless it already starts one.
                    var top = page.Content.Y + (firstNote ? NoteRuleSpace * scale : 0);
                    if (y + block.Height > page.Content.Bottom - Room() && y > top + 0.5)
                    {
                        NextPage();
                        y = page.Content.Y + (firstNote ? NoteRuleSpace * scale : 0);
                    }
                    block.Page = pageIndex;
                    block.Bounds = new Rect(page.Content.X, y, page.Content.Width, block.Height);
                    block.RuleAbove = firstNote;
                    _noteBlocks.Add(block);
                    y += block.Height;
                    firstNote = false;
                }
                used = y - regionTop;
            }

            // Each page's footnotes, from the top of the room they took at its
            // foot: the page-wide ones lowest, a column's above them, in it.
            foreach (var group in _noteBlocks.Where(b => b.Note.Kind == NoteKind.Footnote).GroupBy(b => (b.Page, b.Column)))
            {
                var foot = _pages[group.Key.Page].Content;
                var wide = _noteRoom.TryGetValue((group.Key.Page, -1), out var w) ? w : 0;
                var y = foot.Bottom - (group.Key.Column < 0 ? wide : wide + _noteRoom[group.Key]) + NoteRuleSpace * scale;
                foreach (var block in group)
                {
                    block.Bounds = new Rect(block.SlotX, y, block.SlotWidth, block.Height);
                    y += block.Height;
                }
            }
        }

        // Where the text ends: below the deepest column of the last page.
        var textBottom = Math.Max(regionTop + used,
            _lines.Where(l => l.Page == pageIndex).Select(l => l.Y + l.Height).DefaultIfEmpty(0).Max());

        PlaceColumnRules();
        ResolveHeadingPages();

        if (grid)
        {
            // The screen ends with the text, plus one line so the cursor can
            // sit below a last full page. Headers and footers belong to
            // paper; a text screen never showed them.
            _totalWidth = controlWidth;
            _totalHeight = textBottom + TextCell.Height;
            return;
        }

        _totalWidth = deskWidth;
        _totalHeight = _pages[^1].Paper.Bottom + DeskMargin;

        // Page count is only known once the flow has been placed, and
        // "{pages}" needs it.
        BuildFurniture();
    }

    /// <summary>
    /// Lays out the header and footer for every page. Fields are expanded per
    /// page, so a page number differs from sheet to sheet.
    /// </summary>
    private void BuildFurniture()
    {
        var scale = Scale;
        var now = DateTime.Now;
        var numbers = PageNumbers();

        for (var i = 0; i < _pages.Count; i++)
        {
            var page = _pages[i];
            var section = _sections[Math.Clamp(page.Section, 0, _sections.Count - 1)];
            // The first page's, an even page's or the header (Phase 47), by the page and its number.
            var header = section.HeaderOn(page.FirstOfSection, numbers[i]);
            var footer = section.FooterOn(page.FirstOfSection, numbers[i]);
            var setup = section.Setup;
            var context = new PageFieldContext(numbers[i], _pages.Count, DocumentName, now)
            {
                PageText = PageNumbering.Format(numbers[i], section.Format.PageNumberFormat),
            };

            // A header left off the first page is left off each section's first page;
            // a page left blank for an odd- or even-page start has none.
            bool Shows(PageFurniture furniture) =>
                !page.Blank && !furniture.IsEmpty && (furniture.ShowOnFirstPage || !page.FirstOfSection);

            if (Shows(header))
            {
                page.Header = BuildFurnitureLine(
                    header, context, page,
                    // Centred in the space above the text.
                    page.Paper.Y + setup.MarginTop * scale / 2);
            }

            if (Shows(footer))
            {
                var line = BuildFurnitureLine(
                    footer, context, page,
                    page.Paper.Bottom - setup.MarginBottom * scale / 2);

                // Sit the footer's baseline box above its anchor rather than
                // straddling it.
                var height = line.Left?.Height ?? line.Center?.Height ?? line.Right?.Height ?? 0;
                line.Y -= height / 2;
                page.Footer = line;
            }
        }
    }

    /// <summary>The number each laid-out page shows, with sections' restarts applied.</summary>
    private int[] PageNumbers() =>
        PageNumbering.Number(_pages.Select(p => p.Section).ToList(), _sections);

    private FurnitureLine BuildFurnitureLine(
        PageFurniture furniture, PageFieldContext context, PageBox page, double y)
    {
        TextLayout? Slot(string template, Avalonia.Media.TextAlignment alignment)
        {
            var text = PageFields.Expand(template, context);
            if (text.Length == 0) return null;

            var format = furniture.Format;
            return new TextLayout(
                text,
                TypefaceFor(format),
                format.FontSize * Scale,
                BrushFor(format),
                alignment,
                TextWrapping.NoWrap,
                maxWidth: page.Content.Width);
        }

        return new FurnitureLine
        {
            Left = Slot(furniture.Left, Avalonia.Media.TextAlignment.Left),
            Center = Slot(furniture.Center, Avalonia.Media.TextAlignment.Center),
            Right = Slot(furniture.Right, Avalonia.Media.TextAlignment.Right),
            Y = y,
            Text = string.Join("|", PageFields.Expand(furniture.Left, context),
                               PageFields.Expand(furniture.Center, context), PageFields.Expand(furniture.Right, context)),
        };
    }

    /// <summary>Name used by the {name} field. Set by the window from the file path.</summary>
    private string _documentName = "Document1";

    public string DocumentName
    {
        get => _documentName;
        set
        {
            if (_documentName == value) return;
            _documentName = value;

            // Only matters if something actually shows it.
            static bool Names(PageFurniture f) =>
                (f.Left + f.Center + f.Right).Contains(PageFields.DocumentName, StringComparison.OrdinalIgnoreCase);
            if (_document.Sections().Any(s => new[] { s.Header, s.Footer, s.EvenHeader, s.EvenFooter, s.FirstHeader, s.FirstFooter }.Any(Names))) InvalidateLayoutCache();
        }
    }

    /// <summary>Replaces the caret's section's header and footer, and re-flows the pages.</summary>
    /// <summary>Each laid-out page's header and footer as drawn, fields filled in (left|centre|right), "" for none.</summary>
    public IReadOnlyList<(string Header, string Footer)> FurnitureLaid()
    {
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        return _pages.Select(p => (p.Header?.Text ?? "", p.Footer?.Text ?? "")).ToList();
    }

    public void SetPageFurniture(PageFurniture header, PageFurniture footer)
    {
        var section = CurrentSection;
        SetSectionFormat(section.Index, section.Format with { Header = header, Footer = footer });
    }

    /// <summary>Height of a section break as draft view draws it, in DIPs.</summary>
    private double SectionMarkHeight => Math.Max(12, 16 * Zoom);

    /// <summary>
    /// Draft view's breaks: a dotted rule across the column, broken by its
    /// label, the way Word marks one — doubled for a section break.
    /// </summary>
    private void DrawSectionMarks(DrawingContext context)
    {
        if (_sectionMarks.Count == 0) return;

        var brush = MarginGuide ?? Brushes.Gray;
        var pen = new Pen(brush, 1, new DashStyle(new double[] { 2, 2 }, 0));
        var typeface = new Typeface("Segoe UI, Inter, Arial");

        foreach (var (area, text, doubled) in _sectionMarks)
        {
            var label = new FormattedText(
                text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, Math.Max(8, 9 * Zoom), brush);

            var mid = area.Y + area.Height / 2;
            var labelX = area.X + (area.Width - label.Width) / 2;
            foreach (var dy in doubled ? new[] { -1.5, 1.5 } : new[] { 0.0 })
            {
                context.DrawLine(pen, new Point(area.X, mid + dy), new Point(labelX - 6, mid + dy));
                context.DrawLine(pen, new Point(labelX + label.Width + 6, mid + dy), new Point(area.Right, mid + dy));
            }
            context.DrawText(label, new Point(labelX, mid - label.Height / 2));
        }
    }

    /// <summary>
    /// Re-formats the lines the selection touches, with the selection colours.
    ///
    /// Only colours change, and colours do not affect metrics, so a line
    /// re-formatted at the same width from the same incoming break breaks in
    /// exactly the same place — which is what makes it safe to redo one line
    /// rather than re-flowing the paragraph.
    /// </summary>
    private void EnsureSelectionLayout()
    {
        if (!_selectionDirty) return;
        _selectionDirty = false;

        var (selStart, selLength) = Selection;

        // One plan per paragraph, not per line: building the run properties is
        // the expensive half.
        var plans = new Dictionary<int, ParagraphPlan>();

        foreach (var placed in _lines)
        {
            placed.Selected = null;
            if (selLength == 0) continue;

            var info = _paras[placed.Para];
            if (selStart >= placed.AbsEnd || selStart + selLength <= placed.AbsStart) continue;

            if (!plans.TryGetValue(placed.Para, out var plan))
            {
                var from = Math.Max(selStart, info.Start) - info.Start;
                var to = Math.Min(selStart + selLength, info.Start + info.Length) - info.Start;
                if (to <= from) continue;

                plan = PlanParagraph(Laid[placed.Para], from, to - from, info.LineHeight);
                plans[placed.Para] = plan;
            }

            plan.Source.LineStart = placed.InnerStart;
            // A hyphenated line (Phase 55) is cut where it was, and leaves room for its hyphen.
            var cutAt = Hyphenated.TryGetValue(placed.Line, out var hyphenMark) ? placed.InnerStart + placed.InnerLength : -1;
            var hyphenRoom = hyphenMark?.Width ?? 0;
            placed.Selected = TextFormatter.Current.FormatLine(
                cutAt >= 0 ? new Cut(plan.Source, cutAt) : plan.Source, placed.InnerStart, Math.Max(8, placed.ColumnWidth - hyphenRoom),
                plan.Properties, plan.Source.HasTabs ? null : placed.Incoming);

            // Stretched exactly as the line it stands in for, or the selection
            // colours would sit beside the glyphs instead of under them.
            if (placed.Selected != null && placed.Justified)
                TextJustification.Apply(placed.Selected, placed.ColumnWidth - hyphenRoom);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width;
        EnsureLayout(width);
        return new Size(Math.Max(width, _totalWidth), _totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        EnsureLayout(finalSize.Width);
        return new Size(Math.Max(finalSize.Width, _totalWidth), Math.Max(_totalHeight, finalSize.Height));
    }

    // ========================================
    // RENDERING
    // ========================================

    /// <summary>
    /// The band of the document worth drawing: the scroller's viewport, with a
    /// screen's margin above and below so a small scroll shows nothing missing
    /// before the repaint it triggers. Everything, when there is no scroller —
    /// print, preview and the harnesses draw the whole control.
    /// </summary>
    private double _drawTop = double.NegativeInfinity, _drawBottom = double.PositiveInfinity;

    private bool OnScreen(double top, double bottom) => bottom >= _drawTop && top <= _drawBottom;
    private bool OnScreen(Rect area) => OnScreen(area.Y, area.Bottom);

    private ScrollViewer? _scroller;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scroller = this.FindAncestorOfType<ScrollViewer>();
        if (_scroller != null) _scroller.ScrollChanged += OnScrolled;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_scroller != null) _scroller.ScrollChanged -= OnScrolled;
        _scroller = null;
        base.OnDetachedFromVisualTree(e);
    }

    // Only what is on screen is drawn, so a scroll must draw again.
    private void OnScrolled(object? sender, ScrollChangedEventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        var inPageView = ViewMode == EditorViewMode.Page;

        // A long document has tens of thousands of lines; drawing only those
        // near the viewport keeps a frame cheap however long it gets.
        if ((_scroller ?? this.FindAncestorOfType<ScrollViewer>()) is { } scroller && scroller.Viewport.Height > 0)
        {
            var screen = scroller.Viewport.Height;
            (_drawTop, _drawBottom) = (scroller.Offset.Y - screen, scroller.Offset.Y + 2 * screen);
        }
        else
        {
            (_drawTop, _drawBottom) = (double.NegativeInfinity, double.PositiveInfinity);
        }

        context.FillRectangle(
            InTextMode ? PaletteBrush(_textPalette.Background) :
            (inPageView ? DeskBackground : Background) ?? Brushes.White,
            new Rect(Bounds.Size));

        EnsureLayout(Bounds.Width);
        EnsureSelectionLayout();

        if (inPageView) DrawPages(context);
        DrawBoxes(context);
        if (InTextMode)
        {
            DrawPageBreakRows(context);
            DrawTextTables(context);
            DrawColumnRules(context, new Pen(PaletteBrush(_textPalette.Rule), Math.Max(1, TextCell.Height / 12)));
        }
        else
        {
            DrawTables(context);
            // On the paper, so in black as table borders keep their own colour,
            // turned light on a dark page as they are.
            DrawColumnRules(context, new Pen(InkBrush("#000000"), Math.Max(1, 0.75 * Scale)));
        }
        DrawSectionMarks(context);
        DrawFloats(context);
        DrawMarkedBlock(context);
        DrawLines(context);
        DrawChangeBars(context);
        DrawSpellErrors(context);
        DrawBookmarks(context);

        if (InTextMode)
        {
            if (_caretOn && IsFocused && !HasSelection) DrawTextCursor(context);
            return;
        }

        if (_caretOn && IsFocused && !HasSelection)
        {
            var caret = CaretRect();

            if (_overtype)
            {
                // A block caret over the character about to be replaced, which
                // is how every editor signals overtype.
                var width = Math.Max(4, NextCharacterWidth());
                context.FillRectangle(
                    new SolidColorBrush(
                        (CaretBrush as ISolidColorBrush)?.Color ?? Colors.Black, 0.35),
                    new Rect(caret.X, caret.Y, width, caret.Height));
            }
            else
            {
                context.FillRectangle(
                    CaretBrush ?? Brushes.Black,
                    new Rect(caret.X, caret.Y, 1.4, caret.Height));
            }
        }
    }

    private (int Start, int Length)? _markedBlock;

    /// <summary>
    /// A range shown highlighted independently of the selection: WordStar's
    /// marked block, which stays lit while the caret moves away to wherever
    /// the block is to be copied or moved. Null when nothing is marked.
    /// </summary>
    public (int Start, int Length)? MarkedBlock
    {
        get => _markedBlock;
        set
        {
            if (_markedBlock == value) return;
            _markedBlock = value;
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Fills the marked block's span on each line it crosses, under the text.
    /// Drawn from line geometry rather than by re-formatting lines the way the
    /// selection is, because it only needs a background, not new text colours.
    /// </summary>
    private void DrawMarkedBlock(DrawingContext context)
    {
        if (_markedBlock is not { Length: > 0 } block) return;

        var color = (SelectionBrush as ISolidColorBrush)?.Color ?? Colors.CornflowerBlue;
        var brush = new SolidColorBrush(color, 0.35);
        var end = block.Start + block.Length;

        foreach (var placed in _lines)
        {
            if (placed.AbsEnd < block.Start || placed.AbsStart >= end) continue;
            if (!OnScreen(placed.Y, placed.Y + placed.Height)) continue;

            var x0 = XOnLine(placed, InnerOn(placed, block.Start));
            var x1 = XOnLine(placed, InnerOn(placed, end));

            // A line the block runs off the end of shows the swallowed break.
            if (end > placed.AbsEnd) x1 += 4 * Zoom;

            if (x1 > x0) context.FillRectangle(brush, new Rect(x0, placed.Y, x1 - x0, placed.Height));
        }
    }

    private void DrawPages(DrawingContext context)
    {
        var paper = PageBackground ?? Background ?? Brushes.White;
        var border = PageBorder;
        var pen = border == null ? null : new Pen(border, 1);

        for (var index = 0; index < _pages.Count; index++)
        {
            var page = _pages[index];
            if (!OnScreen(page.Paper.Y, page.Paper.Bottom + 8)) continue;

            // A soft drop shadow so the sheet reads as a sheet.
            context.FillRectangle(
                new SolidColorBrush(Colors.Black, 0.18),
                new Rect(page.Paper.X + 3, page.Paper.Y + 3, page.Paper.Width, page.Paper.Height));

            context.FillRectangle(paper, page.Paper);
            if (pen != null) context.DrawRectangle(null, pen, page.Paper);
            DrawPageBackground(context, page, print: false);   // watermark and page border (Phase 53)

            if (ShowMarginGuides && MarginGuide != null)
            {
                var guide = new Pen(MarginGuide, 1, new DashStyle(new double[] { 3, 3 }, 0));
                context.DrawRectangle(null, guide, page.Content);
            }

            DrawFurniture(context, page);
            DrawNotes(context, index);
        }
        DrawLineNumbers(context, onlyPage: null, print: false);   // Phase 54
    }

    /// <summary>Draws a page's header and footer in the margins.</summary>
    private static void DrawFurniture(DrawingContext context, PageBox page)
    {
        Draw(page.Header);
        Draw(page.Footer);

        void Draw(FurnitureLine? line)
        {
            if (line == null || line.IsEmpty) return;

            // All three slots are laid out to the full text width and aligned
            // within it, so they share one origin and cannot collide.
            var origin = new Point(page.Content.X, line.Y);

            line.Left?.Draw(context, origin);
            line.Center?.Draw(context, origin);
            line.Right?.Draw(context, origin);
        }
    }

    /// <summary>
    /// Shading and borders, drawn under the text. Each cell strokes its own
    /// rectangle, so shared edges are drawn twice — harmless for hairlines, and
    /// much simpler than tracking which edges a merged grid still needs.
    /// </summary>
    private void DrawTables(DrawingContext context)
    {
        if (_tableCells.Count == 0) return;

        var scale = Scale;

        foreach (var cell in _tableCells)
        {
            if (!OnScreen(cell.Bounds)) continue;
            if (cell.Look is { } look) { DrawStyledCell(context, cell.Bounds, look, colour => InkBrush(colour, isLine: false), colour => InkBrush(colour)); continue; }
            if (cell.Header && !string.IsNullOrEmpty(cell.Format.HeaderShading))
                context.FillRectangle(InkBrush(cell.Format.HeaderShading, isLine: false), cell.Bounds);

            if (cell.Format.BorderWidth <= 0) continue;

            var pen = new Pen(InkBrush(cell.Format.BorderColor), Math.Max(1, cell.Format.BorderWidth * scale));

            context.DrawRectangle(null, pen, cell.Bounds);
        }
    }

    private void DrawLines(DrawingContext context)
    {
        var (selStart, selLength) = Selection;

        foreach (var placed in _lines)
        {
            if (!OnScreen(placed.Y, placed.Y + placed.Height)) continue;
            var info = _paras[placed.Para];

            // An empty paragraph inside a selection has no glyphs to colour, so
            // mark the swallowed break with a thin bar.
            if (selLength > 0 && info.Length == 0 &&
                selStart <= info.Start && selStart + selLength > info.Start)
            {
                context.FillRectangle(
                    SelectionBrush ?? Brushes.CornflowerBlue,
                    new Rect(placed.X, placed.Y, 6, Math.Max(placed.Height, 4)));
            }

            DrawPlacedLine(context, placed, info);
        }

        // Repeated header rows show the text, never the selection: the
        // selection is of row 0 itself.
        foreach (var placed in _repeatedLines)
            if (OnScreen(placed.Y, placed.Y + placed.Height)) DrawPlacedLine(context, placed, _paras[placed.Para]);

        DrawContents(context);
        DrawStatBlocks(context);
        DrawIndex(context);
        DrawBibliography(context);
    }

    /// <summary>
    /// Draws one line and, where it starts an item, its list marker.
    ///
    /// Shared by the screen and the printer: two copies of this is how a
    /// printout starts quietly disagreeing with the preview.
    /// </summary>
    private void DrawPlacedLine(DrawingContext context, PlacedLine placed, ParaInfo info)
    {
        using (context.PushClip(placed.Clip))
        {
            // TextLine.Draw applies the line's own alignment offset, so the
            // origin is the left edge of the column it was wrapped to.
            DrawLine(context, placed.Selected ?? placed.Line, new Point(placed.X, placed.Y));
            DrawHyphen(context, placed, placed.Selected ?? placed.Line);   // Phase 55
            if (_showMarks) DrawMarks(context, placed);

            // The marker belongs to the item's first line only, so an item
            // continuing onto the next page is not bulleted twice.
            if (info.Marker != null && placed.First)
                info.Marker.Draw(context, new Point(MarkerX(info, placed), placed.Y));
        }

        // A drop cap, from its paragraph's first line, unclipped: it is taller than the line.
        if (info.DropCap != null && placed.First) DrawDropCap(context, info, placed);
    }

    /// <summary>A list item's first-line lead in DIPs, for a number too wide for its room (<see cref="ParaInfo.ListLead"/>).</summary>
    private double ListLead(int paragraph) => paragraph >= 0 && paragraph < _paras.Count ? _paras[paragraph].ListLead : 0;

    /// <summary>Where a list item's marker is drawn, left edge, on its first line.</summary>
    private double MarkerX(ParaInfo info, PlacedLine placed)
    {
        var marker = info.Marker!;
        // On the grid the marker starts on a cell edge and ends at
        // least one whole cell before the text.
        var x = InTextMode
            ? placed.X - (Math.Ceiling(marker.Width / TextCell.Width) + 1) * TextCell.Width
            : placed.X - marker.Width - ParagraphFormat.ListMarkerGap * Scale;

        // A definition's level says where: its number position, back from the text's.
        if (info.MarkerPlace is { NumberAt: { } numberAt } place)
        {
            var pf = Laid[placed.Para].Format;
            var textAt = pf.ListTextAt ?? (pf.ListLevel + 1) * ParagraphFormat.ListIndentPerLevel;
            var anchor = placed.X - ListLead(placed.Para) - (textAt - numberAt) * Scale;   // the number stays put when the text goes on past it
            x = place.Align switch
            {
                ListNumberAlign.Right => anchor - marker.Width,
                ListNumberAlign.Center => anchor - marker.Width / 2,
                _ => anchor,
            };
            // On the grid, on a cell edge, and a whole cell clear of the text.
            if (InTextMode)
            {
                var cell = TextCell.Width;
                var cells = Math.Max(Math.Ceiling((placed.X - x) / cell), Math.Ceiling(marker.Width / cell) + 1);
                x = placed.X - cells * cell;
            }
        }
        return x;
    }

    /// <summary>
    /// Each list item's marker as laid out (Phase 46): its paragraph, what it
    /// shows, its left edge and where the item's text starts, in DIPs.
    /// </summary>
    public IReadOnlyList<(int Paragraph, string Marker, double X, double TextX)> ListMarkersLaid()
    {
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        var markers = _document.ListMarkers();
        return _lines.Where(l => l.First && l.Para < _paras.Count && _paras[l.Para].Marker != null)
                     .Select(l => (l.Para, markers[l.Para], MarkerX(_paras[l.Para], l), l.X)).ToList();
    }

    /// <summary>
    /// Draws the floating pictures, under the text rather than over it: the
    /// exclusions should mean they never meet, and if the arithmetic is ever
    /// wrong, unreadable text is the worse failure.
    /// </summary>
    private void DrawFloats(DrawingContext context)
    {
        if (_floats.Count == 0) return;

        var (selStart, selLength) = Selection;

        foreach (var box in _floats)
        {
            if (!OnScreen(box.Bounds)) continue;
            var bitmap = ImageCache.Get(box.Image);

            if (bitmap != null)
            {
                context.DrawImage(bitmap, box.Bounds);
            }
            else if (Foreground != null)
            {
                // A picture that will not decode still holds its space, framed
                // and crossed, rather than vanishing and reflowing the text.
                var pen = new Pen(Foreground, 1);
                context.DrawRectangle(null, pen, box.Bounds);
                context.DrawLine(pen, box.Bounds.TopLeft, box.Bounds.BottomRight);
                context.DrawLine(pen, box.Bounds.TopRight, box.Bounds.BottomLeft);
            }

            // A floated picture is out of the line, so it cannot show selection
            // the way an inline one does — its anchor being selected is shown
            // by outlining it instead.
            if (selLength > 0 && box.AbsOffset >= selStart && box.AbsOffset < selStart + selLength)
            {
                context.DrawRectangle(
                    null,
                    new Pen(SelectionBrush ?? Brushes.CornflowerBlue, Math.Max(2, 2 * Zoom)),
                    box.Bounds.Inflate(1));
            }
        }
    }

    // ========================================
    // GEOMETRY
    // ========================================

    /// <summary>
    /// Index into <see cref="_lines"/> of the line an offset sits on.
    ///
    /// Where a wrap puts the boundary offset at the end of one line and the
    /// start of the next, the *later* line wins — the caret belongs at the
    /// start of the new line, not trailing off the end of the old one, and
    /// Home/End and the arrow keys all have to agree about which line that is.
    /// </summary>
    private int LineIndexForOffset(int offset)
    {
        var last = -1;
        for (var i = 0; i < _lines.Count; i++)
        {
            var placed = _lines[i];
            if (placed.AbsStart > offset) break;

            last = i;
            if (offset < placed.AbsEnd) return i;   // strictly inside: settled
        }
        return last;
    }

    private PlacedLine? LineForOffset(int offset)
    {
        var index = LineIndexForOffset(offset);
        return index < 0 ? null : _lines[index];
    }

    /// <summary>Where a paragraph-relative offset sits along a placed line, in control coordinates.</summary>
    private double XOnLine(PlacedLine placed, int inner)
    {
        var x = placed.Line.GetDistanceFromCharacterHit(new CharacterHit(inner));
        // At the end of a line that ends in an object drawn in it (a date field, a
        // cross-reference, a caption's number), Avalonia 11.1 answers the object's
        // start, leading or trailing; the line's own width is where it ends (Phase 52).
        if (inner > placed.InnerStart && inner >= placed.InnerStart + placed.InnerLength &&
            placed.Line.TextRuns.Count > 0 && placed.Line.TextRuns[^1] is DrawableTextRun)
            x = Math.Max(x, placed.Line.Start + placed.Line.WidthIncludingTrailingWhitespace);
        return placed.X + x;
    }

    /// <summary>Clamps an absolute offset into the span a line actually covers.</summary>
    private int InnerOn(PlacedLine placed, int offset) =>
        Math.Clamp(offset - _paras[placed.Para].Start,
                   placed.InnerStart, placed.InnerStart + placed.InnerLength);

    /// <summary>Caret rectangle in control coordinates.</summary>
    /// <summary>
    /// For the ruler: where the caret's column starts and ends, in this
    /// control's coordinates, and how many DIPs a point is. The column is the
    /// page's, the section column's or the table cell's the caret is in. Null
    /// before there are lines, and on the text screen, which has no ruler.
    /// </summary>
    public (double Left, double Right, double Scale)? RulerFrame()
    {
        if (_lines.Count == 0 || InTextMode) return null;
        var placed = LineForOffset(_caretIndex) ?? _lines[0];
        var pf = Laid[placed.Para].Format;
        var scale = Scale;
        var lead = placed.InnerStart == 0 ? pf.FirstLineLead + ListLead(placed.Para) / scale : 0;
        var left = placed.X - GridNudge(placed.Line) - (pf.EffectiveIndentLeft + lead) * scale;
        return (left, placed.X + placed.ColumnWidth + pf.IndentRight * scale, scale);
    }

    private Rect CaretRect()
    {
        if (_lines.Count == 0) return new Rect(PadLeft, PadTop, 1, 16);

        var placed = LineForOffset(_caretIndex) ?? _lines[0];
        var inner = InnerOn(placed, _caretIndex);

        var x = XOnLine(placed, inner);
        var width = inner < placed.InnerStart + placed.InnerLength
            ? Math.Max(1, XOnLine(placed, inner + 1) - x)
            : 1;

        return new Rect(x, placed.Y, width, placed.Height);
    }

    /// <summary>
    /// Width of the character the caret sits before, for the overtype block
    /// caret. Zero-width at a line end, where there is nothing to replace.
    /// </summary>
    private double NextCharacterWidth()
    {
        var placed = LineForOffset(_caretIndex);
        if (placed == null) return 0;

        var inner = InnerOn(placed, _caretIndex);
        if (inner >= placed.InnerStart + placed.InnerLength) return 0;

        var width = XOnLine(placed, inner + 1) - XOnLine(placed, inner);
        return width > 0 ? width : 0;
    }

    /// <summary>Absolute offset nearest a point in control coordinates.</summary>
    private int OffsetFromPoint(Point point)
    {
        if (_lines.Count == 0) return 0;

        PlacedLine? target = null;

        // Prefer a line the point lands inside vertically. Where several share
        // a band of height — text beside a floating picture, two cells of a
        // table row — take the one nearest horizontally.
        var bestDx = double.MaxValue;
        foreach (var placed in _lines)
        {
            if (point.Y < placed.Y || point.Y >= placed.Y + placed.Height) continue;

            var dx = point.X < placed.X
                ? placed.X - point.X
                : Math.Max(0, point.X - (placed.X + placed.ColumnWidth));

            if (dx < bestDx) { bestDx = dx; target = placed; }
        }

        // Otherwise the nearest one, so clicks in a margin or gap still land.
        if (target == null)
        {
            var best = double.MaxValue;
            foreach (var placed in _lines)
            {
                var dy = point.Y < placed.Y
                    ? placed.Y - point.Y
                    : point.Y - (placed.Y + placed.Height);
                if (dy < best) { best = dy; target = placed; }
            }
        }

        target ??= _lines[^1];
        return OffsetAlong(target, point.X);
    }

    /// <summary>Offset nearest an x position on one placed line.</summary>
    private int OffsetAlong(PlacedLine placed, double x)
    {
        var hit = placed.Line.GetCharacterHitFromDistance(x - placed.X);
        var inner = hit.FirstCharacterIndex + hit.TrailingLength;

        return _paras[placed.Para].Start + Math.Clamp(
            inner, placed.InnerStart, placed.InnerStart + placed.InnerLength - (EndsInLineBreak(placed) ? 1 : 0));
    }

    /// <summary>
    /// Whether a line ends with a line break. The caret never goes after one:
    /// that offset is the start of the next line, so End and a click past the
    /// end of the line stop just before it.
    /// </summary>
    private bool EndsInLineBreak(PlacedLine placed) =>
        placed.InnerLength > 0 &&
        Laid[placed.Para].CharAt(placed.InnerStart + placed.InnerLength - 1) == TextDocument.LineBreak;

    /// <summary>
    /// Offset directly above or below the caret, keeping its x position.
    ///
    /// Walks the visual lines rather than probing a point just above or below
    /// the caret: with paragraph spacing, page margins or a page break in the
    /// way, that probe lands in a gap belonging to no band and the caret never
    /// moves.
    /// </summary>
    private int OffsetOnAdjacentLine(int direction)
    {
        if (_lines.Count == 0) return _caretIndex;

        var index = LocateCaretLine();
        if (index < 0) return _caretIndex;

        var desiredX = CaretRect().X;
        var target = index + direction;

        if (target < 0) return 0;
        if (target >= _lines.Count) return _document.Length;

        return OffsetAlong(_lines[target], desiredX);
    }

    /// <summary>Index into <see cref="_lines"/> of the line the caret sits on.</summary>
    private int LocateCaretLine() => LineIndexForOffset(_caretIndex);

    /// <summary>Whether a placed line is the first or last of its paragraph.</summary>
    private bool IsFirstLineOfParagraph(int index) =>
        index >= 0 && index < _lines.Count && _lines[index].First;

    private bool IsLastLineOfParagraph(int index) =>
        index >= 0 && index < _lines.Count &&
        (index == _lines.Count - 1 || _lines[index + 1].Para != _lines[index].Para);

    /// <summary>Start and end of the wrapped visual line containing an offset.</summary>
    private (int Start, int End) VisualLineBounds(int offset)
    {
        var placed = LineForOffset(offset);
        return placed == null ? (offset, offset)
            : (placed.AbsStart, placed.AbsEnd - (EndsInLineBreak(placed) ? 1 : 0));
    }

    private void BringCaretIntoView()
    {
        if (_lines.Count == 0) return;

        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);

        var scroller = this.FindAncestorOfType<ScrollViewer>();
        if (scroller == null) return;

        var caret = CaretRect();
        var offset = scroller.Offset;

        double newY = offset.Y;
        if (caret.Y < offset.Y) newY = Math.Max(0, caret.Y - 8);
        else if (caret.Bottom > offset.Y + scroller.Viewport.Height)
            newY = caret.Bottom - scroller.Viewport.Height + 8;

        if (Math.Abs(newY - offset.Y) > 0.5)
            scroller.Offset = new Vector(offset.X, newY);
    }

    // ========================================
    // PAGE INFORMATION
    // ========================================

    /// <summary>
    /// Number of pages the document currently flows onto.
    ///
    /// Draft view has no pages of its own, so the count is estimated by
    /// paginating against the page setup — which is expensive, and therefore
    /// cached until the layout is invalidated. Without the cache this would run
    /// on every caret move.
    /// </summary>
    public int PageCount
    {
        get
        {
            if (Paginated)
            {
                EnsureLayout(Bounds.Width > 0 ? Bounds.Width : 800);
                return Math.Max(1, _pages.Count);
            }

            if (_estimatedPages < 0) _estimatedPages = Math.Max(1, EstimatePageCount());
            return _estimatedPages;
        }
    }

    private int _estimatedPages = -1;

    /// <summary>1-based page the caret sits on.</summary>
    public int CaretPage
    {
        get
        {
            if (!Paginated || _pages.Count == 0) return 1;

            var placed = LineForOffset(_caretIndex);
            if (placed == null) return 1;

            // The line already knows its sheet.
            if (placed.Page >= 0 && placed.Page < _pages.Count) return placed.Page + 1;

            for (var i = 0; i < _pages.Count; i++)
                if (placed.Y >= _pages[i].Paper.Y && placed.Y < _pages[i].Paper.Bottom)
                    return i + 1;

            return _pages.Count;
        }
    }

    /// <summary>
    /// Page count without switching view: paginates against the current page
    /// setup so the status bar can show pages while in draft view.
    /// </summary>
    private int EstimatePageCount()
    {
        var scale = Scale;
        var contentH = PageSetup.ContentHeight * scale;
        if (contentH <= 0) return 1;

        // Lay out against the page's text width rather than the window's.
        var pageTextWidth = PageSetup.ContentWidth * scale;

        var pages = 1;
        var used = 0.0;

        for (var i = 0; i < _document.Paragraphs.Count; i++)
        {
            var paragraph = _document.Paragraphs[i];
            var pf = paragraph.Format;

            if (used > 0) used += pf.SpaceBefore * scale;

            // A floated picture narrows the text beside it, so the same words
            // take more lines. The estimate charges its footprint against the
            // whole paragraph rather than only the lines it really crosses,
            // which can over-count by a line — acceptable for a status-bar
            // number that the page view computes exactly.
            var footprint = 0.0;
            var floatHeight = 0.0;

            foreach (var run in paragraph.Runs)
            {
                if (run.Image is not { IsFloating: true } image) continue;

                footprint += image.FloatFootprint * scale;
                floatHeight = Math.Max(floatHeight, image.Height * scale);
            }

            var width = Math.Max(20, pageTextWidth
                - (pf.EffectiveIndentLeft + pf.IndentRight) * scale - footprint);

            var lineHeight = SpacedLineHeight(paragraph, width);

            // Through the line cache, as layout is: estimating a long draft's
            // pages on every keystroke was most of a keystroke's time.
            var cursor = new LineCursor(LayoutPlan(paragraph, lineHeight));
            var textHeight = 0.0;
            var guard = 0;

            while (!cursor.Done && guard++ < 4096)
            {
                var line = cursor.Format(width);
                if (line == null) break;

                cursor.Advance(line);

                if (used > 0 && used + line.Height > contentH) { pages++; used = 0; }
                used += line.Height;
                textHeight += line.Height;
            }

            used += pf.SpaceAfter * scale;

            // A picture taller than the text beside it still fills the page.
            if (floatHeight > textHeight) used += floatHeight - textHeight;
            if (used > contentH) { pages++; used = 0; }
        }

        return pages;
    }

    /// <summary>Scrolls so a 1-based page is at the top of the viewport.</summary>
    public void ScrollToPage(int page)
    {
        if (!Paginated) return;

        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : 800);
        if (_pages.Count == 0) return;

        var index = Math.Clamp(page - 1, 0, _pages.Count - 1);
        var scroller = this.FindAncestorOfType<ScrollViewer>();
        if (scroller == null) return;

        scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, _pages[index].Paper.Y - DeskMargin));
    }

    /// <summary>
    /// The caret to the start of a paragraph, scrolled to near the top of the
    /// view: where the navigation pane takes you when a heading is chosen.
    /// </summary>
    public void GoToParagraph(int index)
    {
        index = Math.Clamp(index, 0, _document.Paragraphs.Count - 1);
        var offset = _document.StartOfParagraph(index);
        SetSelection(offset, offset);

        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        var scroller = this.FindAncestorOfType<ScrollViewer>();
        if (scroller == null || _lines.Count == 0) return;
        var caret = CaretRect();
        scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, caret.Y - 24));
    }

    /// <summary>
    /// Every paragraph replaced with a rearranged set — a section moved, a
    /// heading promoted — as one undo step, the caret at the start of a paragraph.
    /// </summary>
    public void RearrangeParagraphs(IReadOnlyList<Paragraph> paragraphs, int caretParagraph)
    {
        if (paragraphs.Count == 0) return;
        var after = new DocumentFragment(paragraphs.ToList()).AsAuthoritative();
        Undo.Apply(_document, 0, _document.Length, after, _caretIndex);

        var caret = _document.StartOfParagraph(Math.Clamp(caretParagraph, 0, _document.Paragraphs.Count - 1));
        SetSelectionSilently(caret, caret);
        InvalidateLayoutCache();
        RaiseSelectionChanged();
        BringCaretIntoView();
    }

    /// <summary>
    /// Replaces every paragraph and the document's state (its styles, whether
    /// it is an adventure) as one undo step: restyling a document as an
    /// adventure. The caret stays in the paragraph it was in.
    /// </summary>
    public void RestyleDocument(IReadOnlyList<Paragraph> paragraphs, DocumentState state)
    {
        if (paragraphs.Count == 0) return;
        var caretParagraph = CaretParagraph;
        var after = new DocumentFragment(paragraphs.ToList()).AsAuthoritative();
        Undo.ApplyWithState(_document, 0, _document.Length, after, state, _caretIndex);

        var caret = _document.StartOfParagraph(Math.Clamp(caretParagraph, 0, _document.Paragraphs.Count - 1));
        SetSelectionSilently(caret, caret);
        InvalidateLayoutCache();
        RaiseSelectionChanged();
        BringCaretIntoView();
    }

    /// <summary>The index of the paragraph the caret is in.</summary>
    public int CaretParagraph => _document.Locate(_caretIndex).Index;

    // ========================================
    // PRINTING SUPPORT
    // ========================================

    /// <summary>
    /// Lays the document out at printer resolution and returns the page count.
    ///
    /// The printer reuses this control's layout rather than a second engine, so
    /// what prints is what the editor and preview showed. Zoom is chosen so one
    /// point maps to <paramref name="dpi"/>/72 pixels.
    /// </summary>
    public int PrepareForPrint(double dpi)
    {
        ViewMode = EditorViewMode.Page;
        Zoom = dpi / PageSetup.DipsPerInch;

        _layoutDirty = true;
        EnsureLayout(_document.Sections().Max(s => s.Setup.PageWidth) * Scale + DeskMargin * 2);

        return Math.Max(1, _pages.Count);
    }

    /// <summary>Size of the first sheet in the current print layout, in pixels.</summary>
    public Size PrintPageSize => PrintPageSizeOf(0);

    /// <summary>Size of one sheet in the current print layout, in pixels: sections can differ.</summary>
    public Size PrintPageSizeOf(int pageIndex) =>
        pageIndex >= 0 && pageIndex < _pages.Count
            ? _pages[pageIndex].Paper.Size
            : new Size(PageSetup.PageWidth * Scale, PageSetup.PageHeight * Scale);

    /// <summary>The page setup a laid-out page was made with: its section's.</summary>
    public PageSetup PageSetupOf(int pageIndex) =>
        pageIndex >= 0 && pageIndex < _pages.Count && _pages[pageIndex].Section < _sections.Count
            ? _sections[_pages[pageIndex].Section].Setup
            : PageSetup;

    /// <summary>
    /// Draws one page with its top-left corner at the origin, on white, with no
    /// desk, shadow, border or margin guides — just what belongs on paper.
    /// </summary>
    public void RenderPageForPrint(DrawingContext context, int pageIndex)
    {
        if (pageIndex < 0 || pageIndex >= _pages.Count) return;

        var page = _pages[pageIndex];
        context.FillRectangle(Brushes.White, new Rect(0, 0, page.Paper.Width, page.Paper.Height));

        using var _ = context.PushTransform(
            Matrix.CreateTranslation(-page.Paper.X, -page.Paper.Y));

        // The watermark and page border (Phase 53), behind the rest.
        DrawPageBackground(context, page, print: true);

        // Headers and footers print too — they are the page, not screen furniture —
        // and so do the page's footnotes and endnotes.
        DrawFurniture(context, page);
        DrawNotes(context, pageIndex);
        DrawLineNumbers(context, pageIndex, print: true);   // Phase 54
        DrawBoxes(context, page.Paper);

        foreach (var cell in _tableCells)
        {
            if (cell.Bounds.Bottom <= page.Paper.Y || cell.Bounds.Y >= page.Paper.Bottom) continue;
            if (cell.Look is { } look)
            {
                DrawStyledCell(context, cell.Bounds, look, colour => new SolidColorBrush(Color.Parse(colour)), colour => new SolidColorBrush(Color.Parse(colour)));
                continue;
            }

            if (cell.Header && !string.IsNullOrEmpty(cell.Format.HeaderShading))
            {
                context.FillRectangle(
                    new SolidColorBrush(Color.Parse(cell.Format.HeaderShading)), cell.Bounds);
            }

            if (cell.Format.BorderWidth <= 0) continue;

            context.DrawRectangle(null, new Pen(
                new SolidColorBrush(Color.Parse(cell.Format.BorderColor)),
                Math.Max(1, cell.Format.BorderWidth * Scale)), cell.Bounds);
        }

        DrawColumnRules(context, new Pen(Brushes.Black, Math.Max(1, 0.75 * Scale)), page.Paper);

        foreach (var box in _floats)
        {
            if (box.Bounds.Bottom <= page.Paper.Y || box.Bounds.Y >= page.Paper.Bottom) continue;

            var bitmap = ImageCache.Get(box.Image);
            if (bitmap != null) context.DrawImage(bitmap, box.Bounds);
        }

        foreach (var placed in _lines)
        {
            // Only the lines belonging to this sheet.
            if (placed.Y + placed.Height <= page.Paper.Y || placed.Y >= page.Paper.Bottom) continue;

            // Never the selection colours: a printout has no selection.
            var selected = placed.Selected;
            placed.Selected = null;
            DrawPlacedLine(context, placed, _paras[placed.Para]);
            placed.Selected = selected;
        }

        foreach (var placed in _repeatedLines)
        {
            if (placed.Y + placed.Height <= page.Paper.Y || placed.Y >= page.Paper.Bottom) continue;
            DrawPlacedLine(context, placed, _paras[placed.Para]);
        }

        DrawContents(context, page.Paper);
        DrawStatBlocks(context, page.Paper);
        DrawIndex(context, page.Paper);
        DrawBibliography(context, page.Paper);
    }

    /// <summary>Zoom that fits the page width to the viewport, for View &gt; Fit Width.</summary>
    public double ZoomToFitWidth(double viewportWidth)
    {
        var pageWidthPoints = ViewMode == EditorViewMode.Page
            ? PageSetup.PageWidth
            : PageSetup.ContentWidth;

        var available = Math.Max(100, viewportWidth - DeskMargin * 2 - 20);
        return Math.Clamp(available / (pageWidthPoints * PageSetup.PointsToDips), 0.25, 5.0);
    }

    /// <summary>Zoom that fits a whole page in the viewport.</summary>
    public double ZoomToFitPage(double viewportWidth, double viewportHeight)
    {
        var byWidth = ZoomToFitWidth(viewportWidth);
        var available = Math.Max(100, viewportHeight - DeskMargin * 2 - 20);
        var byHeight = available / (PageSetup.PageHeight * PageSetup.PointsToDips);
        return Math.Clamp(Math.Min(byWidth, byHeight), 0.25, 5.0);
    }

    // ========================================
    // WORD BOUNDARIES
    // ========================================

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private int NextWordBoundary(int from)
    {
        var text = Text;
        var i = from;
        if (i >= text.Length) return text.Length;

        if (IsWordChar(text[i])) while (i < text.Length && IsWordChar(text[i])) i++;
        else while (i < text.Length && !IsWordChar(text[i]) && !char.IsWhiteSpace(text[i])) i++;

        while (i < text.Length && char.IsWhiteSpace(text[i]) && text[i] != '\n') i++;
        return i;
    }

    private int PreviousWordBoundary(int from)
    {
        var text = Text;
        var i = from;
        if (i <= 0) return 0;

        while (i > 0 && char.IsWhiteSpace(text[i - 1]) && text[i - 1] != '\n') i--;
        if (i > 0 && text[i - 1] == '\n') return i - 1;

        if (i > 0 && IsWordChar(text[i - 1])) while (i > 0 && IsWordChar(text[i - 1])) i--;
        else while (i > 0 && !IsWordChar(text[i - 1]) && !char.IsWhiteSpace(text[i - 1])) i--;

        return i;
    }

    private (int Start, int End) WordAt(int offset)
    {
        var text = Text;
        if (text.Length == 0) return (0, 0);

        var i = Math.Clamp(offset, 0, text.Length - 1);
        if (!IsWordChar(text[i]))
        {
            // Clicking punctuation or a space selects just that character.
            return (i, i + 1);
        }

        var start = i;
        while (start > 0 && IsWordChar(text[start - 1])) start--;
        var end = i;
        while (end < text.Length && IsWordChar(text[end])) end++;
        return (start, end);
    }

    // ========================================
    // INPUT — KEYBOARD
    // ========================================

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || string.IsNullOrEmpty(e.Text)) return;

        // Control characters arrive through OnKeyDown instead.
        if (e.Text.Length == 1 && char.IsControl(e.Text[0])) return;

        InsertText(e.Text, coalescable: true);
        if (e.Text.Length == 1) AutoCorrectTyped();
        StrikeTyped(e.Text);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        if (alt) return;

        // --- navigation ---
        CaretMove? move = e.Key switch
        {
            Key.Left => ctrl ? CaretMove.WordLeft : CaretMove.CharLeft,
            Key.Right => ctrl ? CaretMove.WordRight : CaretMove.CharRight,
            Key.Up => ctrl ? CaretMove.None : CaretMove.LineUp,
            Key.Down => ctrl ? CaretMove.None : CaretMove.LineDown,
            Key.Home => ctrl ? CaretMove.DocumentStart : CaretMove.LineStart,
            Key.End => ctrl ? CaretMove.DocumentEnd : CaretMove.LineEnd,
            Key.PageUp => CaretMove.PageUp,
            Key.PageDown => CaretMove.PageDown,
            _ => null,
        };

        if (move.HasValue)
        {
            Move(move.Value, extend: shift);
            e.Handled = true;
            return;
        }

        // --- editing ---
        switch (e.Key)
        {
            case Key.Back:
                if (!HasSelection && ctrl)
                {
                    var from = PreviousWordBoundary(_caretIndex);
                    SetSelection(from, _caretIndex);
                }
                DeleteSelectionOr(-1);
                Strike(Sound.TypewriterSound.Backspace);
                e.Handled = true;
                return;

            case Key.Delete:
                if (!HasSelection && ctrl)
                {
                    var to = NextWordBoundary(_caretIndex);
                    SetSelection(_caretIndex, to);
                }
                DeleteSelectionOr(1);
                Strike(Sound.TypewriterSound.Backspace);
                e.Handled = true;
                return;

            // Ctrl+Enter breaks to the next page and Ctrl+Shift+Enter to the
            // next column, as in Word.
            case Key.Enter when ctrl:
                if (CanInsertBreak) InsertBreak(shift ? BreakKind.Column : BreakKind.Page);
                Strike(Sound.TypewriterSound.Return);
                e.Handled = true;
                return;

            // Shift+Enter breaks the line but not the paragraph, as in Word.
            case Key.Enter when shift:
                InsertText(TextDocument.LineBreak.ToString());
                Strike(Sound.TypewriterSound.Return);
                e.Handled = true;
                return;

            case Key.Enter:
                AutoCorrectAtEnter();
                InsertParagraphBreak();
                Strike(Sound.TypewriterSound.Return);
                e.Handled = true;
                return;

            case Key.Insert when !ctrl && !shift:
                OvertypeMode = !OvertypeMode;
                e.Handled = true;
                return;

            case Key.Escape when FormatPainterArmed:
                DisarmFormatPainter();
                e.Handled = true;
                return;

            case Key.Tab when !ctrl:   // Ctrl+Tab is the window's: the next document
                // In a table Tab moves between cells; in a list it nests;
                // elsewhere it is still an ordinary tab character.
                if (CurrentTable != null) MoveToAdjacentCell(shift ? -1 : 1);
                else if (TabShouldNest()) ChangeListLevel(shift ? -1 : 1);
                else if (!shift) InsertText("\t");
                Strike(Sound.TypewriterSound.Space);
                e.Handled = true;
                return;
        }

        if (!ctrl) return;

        switch (e.Key)
        {
            // With Shift it is all caps: the window's.
            case Key.A when !shift: SelectAll(); break;
            // With Shift they copy and paste formatting: the window's.
            case Key.C when !shift: _ = CopyAsync(); break;
            case Key.X: _ = CutAsync(); break;
            case Key.V when !shift: _ = PasteAsync(); break;
            case Key.Z:
                if (shift) PerformRedo(); else PerformUndo();
                break;
            case Key.Y: PerformRedo(); break;
            default: return;
        }

        e.Handled = true;
    }

    /// <summary>
    /// Where a caret motion lands, from the caret as it stands. The arrow keys,
    /// Home, End and the page keys all resolve through here, and so do the
    /// alternative keymaps — so WordStar's ^E moves exactly as Up does, tables,
    /// wrapped lines and page breaks included.
    /// </summary>
    public int TargetOf(CaretMove move) => move switch
    {
        CaretMove.CharLeft => Math.Max(0, _caretIndex - 1),
        CaretMove.CharRight => Math.Min(_document.Length, _caretIndex + 1),
        CaretMove.WordLeft => PreviousWordBoundary(_caretIndex),
        CaretMove.WordRight => NextWordBoundary(_caretIndex),
        CaretMove.LineUp => OffsetInAdjacentRow(-1) ?? OffsetOnAdjacentLine(-1),
        CaretMove.LineDown => OffsetInAdjacentRow(1) ?? OffsetOnAdjacentLine(1),
        CaretMove.LineStart => VisualLineBounds(_caretIndex).Start,
        CaretMove.LineEnd => VisualLineBounds(_caretIndex).End,
        CaretMove.PageUp => OffsetFromPoint(new Point(CaretRect().X, Math.Max(0, CaretRect().Y - ViewportHeight()))),
        CaretMove.PageDown => OffsetFromPoint(new Point(CaretRect().X, CaretRect().Y + ViewportHeight())),
        CaretMove.ScreenTop => OffsetFromPoint(new Point(CaretRect().X, ViewportTop() + 1)),
        CaretMove.ScreenBottom => OffsetFromPoint(new Point(CaretRect().X, ViewportTop() + ViewportHeight() - 2)),
        CaretMove.DocumentStart => 0,
        CaretMove.DocumentEnd => _document.Length,
        _ => _caretIndex,
    };

    /// <summary>Moves the caret, or extends the selection when <paramref name="extend"/>.</summary>
    public void Move(CaretMove move, bool extend = false)
    {
        var target = TargetOf(move);

        // A collapsed left/right step against a selection collapses to its edge.
        if (!extend && HasSelection && move is CaretMove.CharLeft or CaretMove.CharRight)
        {
            var (s, len) = Selection;
            target = move == CaretMove.CharLeft ? s : s + len;
        }

        SetSelection(extend ? _anchorIndex : target, target);
    }

    /// <summary>
    /// Scrolls the view by whole lines without moving the caret, unless the
    /// caret would leave the screen — WordStar's ^W and ^Z.
    /// </summary>
    public void ScrollByLines(int lines)
    {
        var scroller = this.FindAncestorOfType<ScrollViewer>();
        if (scroller == null) return;

        var step = CaretRect().Height;
        if (step <= 0) step = 16 * Scale;

        var maxY = Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height);
        var y = Math.Clamp(scroller.Offset.Y + lines * step, 0, maxY);
        scroller.Offset = new Vector(scroller.Offset.X, y);

        // Drag the caret along if it scrolled out of sight.
        var caret = CaretRect();
        int? dragged =
            caret.Y < y ? OffsetFromPoint(new Point(caret.X, y + 1)) :
            caret.Bottom > y + scroller.Viewport.Height
                ? OffsetFromPoint(new Point(caret.X, y + scroller.Viewport.Height - caret.Height))
                : null;

        if (dragged is { } at) SetSelection(at, at);
    }

    private double ViewportTop() =>
        this.FindAncestorOfType<ScrollViewer>()?.Offset.Y ?? 0;

    private double ViewportHeight()
    {
        var scroller = this.FindAncestorOfType<ScrollViewer>();
        return scroller?.Viewport.Height ?? Bounds.Height;
    }

    // ========================================
    // INPUT — MOUSE
    // ========================================

    private bool _dragging;
    private int _clickCount;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        var point = e.GetCurrentPoint(this);

        if (point.Properties.IsRightButtonPressed)
        {
            ShowContextMenu(point.Position);
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed) return;

        Focus();
        EnsureLayout(Bounds.Width);

        // A floated picture is out of the text flow, so hit-testing the text
        // would never find it. Clicking one selects its anchor, which is what
        // makes it resizable and re-wrappable at all.
        if (FloatAt(point.Position) is { } box)
        {
            SetSelection(box.AbsOffset, box.AbsOffset + 1);
            e.Handled = true;
            return;
        }

        // Ctrl+click on a link follows it, as in Word (one in a note too); a plain click edits it.
        if (ClickLink(point.Position, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }

        // Ctrl+click on a roll written in the text rolls it.
        if (ClickDice(point.Position, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }

        // A note's text at the foot of a page, or among the endnotes, is not
        // the text flow either: a click selects its reference, and a
        // double-click opens the note to edit.
        if (_noteBlocks.FirstOrDefault(b => b.Bounds.Contains(point.Position)) is { } noteBlock)
        {
            SetSelection(noteBlock.Offset, noteBlock.Offset + 1);
            if (e.ClickCount >= 2) NoteActivated?.Invoke();
            e.Handled = true;
            return;
        }

        // A stat block's rows are drawn, not text: a click selects it, a
        // double-click opens it to edit.
        if (ClickStatBlock(point.Position, e.ClickCount))
        {
            e.Handled = true;
            return;
        }

        // A table of contents' rows are drawn, not text: a click selects it,
        // and Ctrl+click on an entry goes to that heading.
        if (ClickContents(point.Position, e.KeyModifiers.HasFlag(KeyModifiers.Control)) ||
            ClickIndex(point.Position, e.KeyModifiers.HasFlag(KeyModifiers.Control)) || ClickBibliography(point.Position))
        {
            e.Handled = true;
            return;
        }

        var offset = OffsetFromPoint(point.Position);
        _clickCount = e.ClickCount;

        // With the format painter armed every click is a single one, so a quick
        // second click on the next word paints it rather than selecting it.
        switch (FormatPainterArmed ? 1 : e.ClickCount)
        {
            case 2:
            {
                // On an equation: select it and ask for it to be edited.
                var equationAt = _document.EquationAt(offset) != null ? offset
                               : offset > 0 && _document.EquationAt(offset - 1) != null ? offset - 1
                               : -1;
                if (equationAt >= 0)
                {
                    SetSelection(equationAt, equationAt + 1);
                    EquationActivated?.Invoke();
                    break;
                }

                // On a note's reference: select it and open the note.
                var noteAt = _document.NoteAt(offset) != null ? offset
                           : offset > 0 && _document.NoteAt(offset - 1) != null ? offset - 1
                           : -1;
                if (noteAt >= 0)
                {
                    SetSelection(noteAt, noteAt + 1);
                    NoteActivated?.Invoke();
                    break;
                }

                var (start, end) = WordAt(offset);
                SetSelection(start, end);
                break;
            }
            case >= 3:
            {
                // Triple-click selects the whole paragraph, not just the
                // wrapped line the pointer happened to land on.
                var (index, _) = _document.Locate(offset);
                var start = _document.StartOfParagraph(index);
                SetSelection(start, start + _document.Paragraphs[index].Length);
                break;
            }
            default:
                SetSelection(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? _anchorIndex : offset, offset);
                _dragging = true;
                e.Pointer.Capture(this);
                break;
        }

        e.Handled = true;
    }

    /// <summary>
    /// The right-click menu: spelling suggestions where the pointer is over a
    /// misspelling, then the usual editing commands.
    /// </summary>
    private void ShowContextMenu(Point position)
    {
        Focus();
        EnsureLayout(Bounds.Width);

        // Selecting the picture first means the commands below act on it,
        // and that the user can see what they are about to change.
        if (FloatAt(position) is { } floated)
            SetSelection(floated.AbsOffset, floated.AbsOffset + 1);

        var offset = OffsetFromPoint(position);
        var items = new List<Control>();

        if (CurrentImage is { } picture)
        {
            var size = new MenuItem { Header = "Picture _Size..." };
            size.Click += (_, _) => ImageSizeRequested?.Invoke(this, EventArgs.Empty);
            items.Add(size);

            foreach (var (label, wrap) in new[]
                     {
                         ("_In Line with Text", ImageWrap.None),
                         ("_Left, Text Wraps Right", ImageWrap.Left),
                         ("_Right, Text Wraps Left", ImageWrap.Right),
                     })
            {
                var item = new MenuItem
                {
                    // A tick rather than a radio button: a ContextMenu built in
                    // code has no group to put radios in.
                    Header = (picture.Wrap == wrap ? "✓ " : "   ") + label,
                };

                var captured = wrap;
                item.Click += (_, _) => SetCurrentImageWrap(captured);
                items.Add(item);
            }

            items.Add(new Separator());
        }

        if (LinkAtPoint(position) is { } address)
        {
            // The caret goes into the link, so the commands act on it.
            if (!HasSelection || Hyperlinks.At(_document, Selection.Start)?.Address != address) SetSelection(offset, offset);
            AddLinkItems(items, address);
            items.Add(new Separator());
        }
        else if (DiceAtPoint(position) is { } roll)
        {
            AddDiceItems(items, roll);
            items.Add(new Separator());
        }

        var error = SpellErrorAt(offset);
        if (error.HasValue && SpellChecker != null)
        {
            var misspelling = error.Value;

            // Right-clicking a misspelling should not lose a selection
            // elsewhere, so the word is selected first.
            SetSelection(misspelling.Start, misspelling.Start + misspelling.Length);

            var suggestions = SpellChecker.Suggest(misspelling.Word);

            if (suggestions.Count == 0)
            {
                items.Add(new MenuItem { Header = "(no suggestions)", IsEnabled = false });
            }
            else
            {
                foreach (var suggestion in suggestions)
                {
                    var item = new MenuItem { Header = suggestion, FontWeight = FontWeight.SemiBold };
                    var captured = suggestion;
                    item.Click += (_, _) => ApplySuggestion(misspelling, captured);
                    items.Add(item);
                }
            }

            items.Add(new Separator());

            var ignore = new MenuItem { Header = "_Ignore" };
            ignore.Click += (_, _) =>
            {
                SpellChecker.Ignore(misspelling.Word);
                SpellingChanged?.Invoke(this, EventArgs.Empty);
            };
            items.Add(ignore);

            var add = new MenuItem { Header = "_Add to Dictionary" };
            add.Click += (_, _) =>
            {
                SpellChecker.AddToDictionary(misspelling.Word);
                SpellingChanged?.Invoke(this, EventArgs.Empty);
            };
            items.Add(add);

            items.Add(new Separator());
        }

        // Synonyms (Phase 59), as Word offers them for a word spelled right.
        if (!error.HasValue && CurrentImage == null) AddSynonymItems(items, offset);

        var cut = new MenuItem { Header = "Cu_t", IsEnabled = HasSelection };
        cut.Click += (_, _) => _ = CutAsync();
        items.Add(cut);

        var copy = new MenuItem { Header = "_Copy", IsEnabled = HasSelection };
        copy.Click += (_, _) => _ = CopyAsync();
        items.Add(copy);

        var paste = new MenuItem { Header = "_Paste" };
        paste.Click += (_, _) => _ = PasteAsync();
        items.Add(paste);

        // The text screen draws its own menus; given the chance, the window
        // shows these items there instead of as a graphical popup.
        if (ContextMenuHandler?.Invoke(items, position) == true) return;

        var menu = new ContextMenu { ItemsSource = items };
        menu.Open(this);
    }

    /// <summary>
    /// Offered the right-click menu's items, and where the click was; returns
    /// true when it has shown them itself.
    /// </summary>
    public Func<IReadOnlyList<object>, Point, bool>? ContextMenuHandler { get; set; }

    /// <summary>Raised when the user accepts or ignores a word, so the window re-checks.</summary>
    public event EventHandler? SpellingChanged;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging)
        {
            HoverLink(e.GetPosition(this));
            return;
        }

        var offset = OffsetFromPoint(e.GetPosition(this));
        SetSelection(_anchorIndex, offset);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;

        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
        PaintAfterMouse();
    }

    // ========================================
    // FOCUS / CARET BLINK
    // ========================================

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        RestartCaretBlink();
        InvalidateVisual();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        _caretBlink.Stop();
        _caretOn = false;
        Undo.BreakCoalescing();
        InvalidateVisual();
    }

    private void RestartCaretBlink()
    {
        _caretBlink.Stop();
        _caretOn = true;
        if (IsFocused) _caretBlink.Start();
    }

    // ========================================
    // EVENTS
    // ========================================

    private void RaiseTextChanged()
    {
        TextChanged?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseSelectionChanged() => SelectionChanged?.Invoke(this, EventArgs.Empty);
}

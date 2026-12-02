using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

// Tracked changes in the editor (16.2).
//
// While the document tracks changes, every edit that goes through
// ReplaceSelection is made in its tracked form: what it would remove is marked
// deleted and stays, what it brings is marked inserted. Typing at the caret is
// the common case and takes a short way, its text simply marked, so it still
// coalesces into one undo step. Accepting and rejecting are ordinary undoable
// edits. The markup is drawn from the formats: each author's colour, inserted
// text underlined, deleted text struck through, and a bar in the margin beside
// every changed line. The Final and Original views hide what they leave out
// without moving any offset, as the float anchor does: one zero-width
// character for each hidden one.
public partial class DocumentEditor
{
    /// <summary>Whether edits are tracked. Kept on the document, so each tab and file has its own.</summary>
    public bool TrackChanges
    {
        get => _document.TrackChanges;
        set
        {
            if (_document.TrackChanges == value) return;
            _document.TrackChanges = value;
            Undo.BreakCoalescing();
            TrackChangesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? TrackChangesChanged;

    /// <summary>Whose changes and comments are made here: the User Name preference.</summary>
    public string Author { get; set; } = Environment.UserName;

    /// <summary>How changes are shown: with markup, as if accepted, or as if rejected.</summary>
    public MarkupView MarkupView
    {
        get => _markupView;
        set
        {
            if (_markupView == value) return;
            _markupView = value;
            InvalidateLayoutCache();
        }
    }

    private MarkupView _markupView = MarkupView.All;

    /// <summary>
    /// View ▸ Formatting Marks: ¶ at each paragraph's end, · for each space, →
    /// for each tab, ↵ for each line break and ° for each space that does not
    /// break, drawn over the text; and hidden text shown, underlined with dots,
    /// where otherwise it takes no room. On screen only: a print or a PDF is
    /// made by an editor of its own, which has them off.
    /// </summary>
    public bool ShowMarks
    {
        get => _showMarks;
        set
        {
            if (_showMarks == value) return;
            _showMarks = value;
            InvalidateLayoutCache();
        }
    }

    private bool _showMarks;

    /// <summary>Whether the view leaves a run out: a tracked change the markup view hides, or hidden text while the marks are off.</summary>
    private bool LeftOut(Run run) =>
        (_markupView != MarkupView.All && HiddenByView(run)) || ((run.Format.Hidden || run.IsIndexMark) && !_showMarks);

    /// <summary>Set while a Backspace is being made, so a tracked one leaves the caret before the character it marked.</summary>
    private bool _backspacing;

    /// <summary>
    /// The edit <see cref="ReplaceSelection"/> makes, in its tracked form when
    /// the document tracks changes. Returns the span to replace, what replaces
    /// it, and where the caret goes.
    /// </summary>
    private (int Start, int Length, DocumentFragment Fragment, int Caret) EditFor(int start, int length, DocumentFragment fragment)
    {
        if (!TrackChanges)
        {
            // Untracked text is plain, whatever it was typed beside: the caret's
            // format after a deletion would otherwise mark new text deleted.
            if (!fragment.FormatIsAuthoritative) fragment = Unrevised(fragment);
            return (start, length, fragment, start + fragment.Length);
        }

        // Typing at the caret: the text marked, so it runs on and coalesces.
        if (length == 0 && fragment.Paragraphs.Count == 1)
        {
            var marked = Revisions.Marked(fragment, new Revision(RevisionKind.Insert, Author, Revision.Now()));
            return (start, 0, marked, start + marked.Length);
        }

        var (spanStart, spanLength, replacement, caret) =
            Revisions.TrackedReplace(_document, start, length, Unrevised(fragment), Author, Revision.Now());
        if (_backspacing && fragment.IsEmpty) caret = Math.Min(start, spanStart + replacement.Length);
        return (spanStart, spanLength, replacement, caret);
    }

    /// <summary>A fragment with no tracked changes in it.</summary>
    private static DocumentFragment Unrevised(DocumentFragment fragment)
    {
        if (!fragment.Paragraphs.Any(p => p.Format.MarkRevision != null || p.Runs.Any(r => r.Format.Revision != null))) return fragment;
        return new DocumentFragment(fragment.Paragraphs.Select(p => new Paragraph(
            p.Runs.Select(r => r.Format.Revision == null ? r : r.WithFormat(r.Format with { Revision = null })).ToList(),
            p.Format with { MarkRevision = null })).ToList())
        { FormatIsAuthoritative = fragment.FormatIsAuthoritative };
    }

    // ========================================
    // REVIEWING
    // ========================================

    /// <summary>The document's tracked changes, in order.</summary>
    public IReadOnlyList<RevisionSpan> Changes => Revisions.Changes(_document);

    /// <summary>The change the caret is in or just after, or that the selection is.</summary>
    public RevisionSpan? CurrentChange
    {
        get
        {
            var (start, length) = Selection;
            var changes = Changes;
            return changes.FirstOrDefault(c => c.Start == start && c.Length == length)
                ?? changes.FirstOrDefault(c => start >= c.Start && start < c.Start + c.Length)
                ?? changes.FirstOrDefault(c => length == 0 && c.Start + c.Length == start);
        }
    }

    /// <summary>Selects the next change after the selection (or the one before it). False when there is none.</summary>
    public bool GoToChange(int direction)
    {
        var (start, length) = Selection;
        var changes = Changes;
        var target = direction > 0
            ? changes.FirstOrDefault(c => c.Start >= start + length && !(c.Start == start && c.Length == length) || (length == 0 && c.Start == start))
            : changes.LastOrDefault(c => c.Start < start);
        if (target == null) return false;
        SetSelection(target.Start, target.Start + target.Length);
        return true;
    }

    /// <summary>
    /// Accepts (or rejects) the changes in the selection, the change at the
    /// caret, or with <paramref name="all"/> every change, as one undo step.
    /// The next change is then selected. False when there was nothing to do.
    /// </summary>
    public bool ResolveChanges(bool accept, bool all = false)
    {
        int start, length;
        if (all) (start, length) = (0, _document.Length);
        else if (HasSelection) (start, length) = Selection;
        else if (CurrentChange is { } change) (start, length) = (change.Start, change.Length);
        else return false;

        if (!Changes.Any(c => c.Start < start + length && c.Start + c.Length > start)) return false;

        var (spanStart, spanLength, replacement) = accept
            ? Revisions.Accept(_document, start, length)
            : Revisions.Reject(_document, start, length);
        Undo.Apply(_document, spanStart, spanLength, replacement, _caretIndex);

        var at = Math.Min(start, _document.Length);
        _anchorIndex = _caretIndex = at;
        _pendingFormat = null;
        if (all || !GoToChange(+1))
        {
            RaiseSelectionChanged();
            BringCaretIntoView();
        }
        return true;
    }

    // ========================================
    // DRAWING
    // ========================================

    /// <summary>The colours authors are told apart by, chosen to read on paper and to differ from each other.</summary>
    private static readonly string[] AuthorPalette =
    {
        "#C0392B", "#1F5FBF", "#2E7D32", "#B35900", "#7B1FA2", "#00838F", "#AD1457", "#5D4037",
    };

    /// <summary>Each author's place in the palette, given the first time they are seen. Never reassigned, so no drawn line goes stale.</summary>
    private readonly Dictionary<string, int> _authorColours = new();

    /// <summary>An author's colour, as #RRGGBB on paper. The comments pane uses the same.</summary>
    public string AuthorColour(string author)
    {
        if (!_authorColours.TryGetValue(author, out var index))
            _authorColours[author] = index = _authorColours.Count;
        return AuthorPalette[index % AuthorPalette.Length];
    }

    /// <summary>The authors in a newly shown document get their colours in its order.</summary>
    private void SeedAuthorColours()
    {
        foreach (var author in Revisions.Authors(_document)) AuthorColour(author);
    }

    /// <summary>Whether a run is left out of the view: deleted text from Final, inserted text from Original.</summary>
    private bool HiddenByView(Run run) => (_markupView, run.Format.Revision?.Kind) switch
    {
        (MarkupView.Final, RevisionKind.Delete) => true,
        (MarkupView.Original, RevisionKind.Insert) => true,
        _ => false,
    };

    /// <summary>A changed run's text colour, on this screen: its author's, as near as the screen has.</summary>
    private IBrush RevisionBrush(CharacterFormat f)
    {
        var hex = AuthorColour(f.Revision!.Author);
        if (InTextMode)
            return _textPalette.Monochrome ? BrushFor(f) : PaletteBrush(TextModePalette.Cga[TextModePalette.Nearest(hex) | 8]);
        if (LimitedScreen)
            return new SolidColorBrush(Color.Parse(DisplayColourMap.NearestOf(hex, _screenColours!, avoid: HexOf(PageBackground, "#FFFFFF"))));
        return new SolidColorBrush(Color.Parse(DisplayColourMap.Foreground(hex, _displayColours, Phosphor)));
    }

    /// <summary>The markup a changed run is drawn with, on top of its own underline or strikethrough.</summary>
    private TextDecorationCollection? RevisionDecorations(CharacterFormat f) =>
        DecorationsFor(f.Revision!.Kind == RevisionKind.Insert
            ? f with { Underline = true, UnderlineStyle = UnderlineStyle.Single, UnderlineColour = "" }
            : f with { Strikethrough = true });

    /// <summary>
    /// A bar in the left margin beside each changed line: one with changed
    /// text on it, or the last line of a paragraph whose mark was changed.
    /// </summary>
    private void DrawChangeBars(DrawingContext context)
    {
        if (_markupView != MarkupView.All) return;

        IBrush? brush = null;
        var width = InTextMode ? Math.Max(2, TextCell.Width / 4) : Math.Max(1, 1.25 * Scale);
        var gap = InTextMode ? TextCell.Width : 6 * Scale;

        foreach (var placed in _lines)
        {
            if (!OnScreen(placed.Y, placed.Y + placed.Height)) continue;
            if (placed.Para >= Laid.Count || !LineChanged(Laid[placed.Para], placed)) continue;

            brush ??= InTextMode ? PaletteBrush(_textPalette.Bright) : new SolidColorBrush(Color.Parse(DisplayColourMap.Foreground("#000000", _displayColours, Phosphor)));
            var left = placed.Page >= 0 && placed.Page < _pages.Count ? _pages[placed.Page].Content.X : placed.Clip.X;
            context.FillRectangle(brush, new Rect(left - gap, placed.Y, width, placed.Height));
        }
    }

    private static bool LineChanged(Paragraph paragraph, PlacedLine placed)
    {
        var (from, to) = (placed.InnerStart, placed.InnerStart + placed.InnerLength);
        var at = 0;
        foreach (var run in paragraph.Runs)
        {
            if (run.Format.Revision != null && at < Math.Max(to, from + 1) && at + run.Length > from) return true;
            at += run.Length;
        }
        return paragraph.Format.MarkRevision != null && to >= paragraph.Length;
    }
}

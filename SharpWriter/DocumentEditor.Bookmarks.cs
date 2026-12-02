using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using SharpWriter.Model;

namespace SharpWriter;

// Bookmarks in the editor (Phase 63).
//
// A bookmark is kept on its text (CharacterFormat.Bookmarks, Model/Bookmarks),
// so adding or deleting one is a change to the text's formats: one undo step,
// made by replacing the paragraphs with those of a copy that has the change.
// View > Bookmarks shows them as Word does: grey brackets around a stretch,
// a grey I-beam at a point. On screen only, never on paper.
public partial class DocumentEditor
{
    /// <summary>Every bookmark, in the order they come.</summary>
    public IReadOnlyList<BookmarkPlace> BookmarkList => Bookmarks.All(_document);

    /// <summary>
    /// Puts a bookmark on the selection (or at the caret), moving one of that
    /// name if there is one, as one undo step. Returns why the name will not
    /// do, or null when it was added.
    /// </summary>
    public string? AddBookmark(string name)
    {
        name = name.Trim();
        if (Bookmarks.Problem(name) is { } problem) return problem;
        var (start, length) = Selection;
        var anchor = _anchorIndex;
        var caret = _caretIndex;
        ChangeBookmarks(d => Bookmarks.Add(d, name, start, length));
        SetSelectionSilently(anchor, caret);
        RaiseSelectionChanged();
        return null;
    }

    /// <summary>Deletes a bookmark, leaving its text, as one undo step.</summary>
    public void DeleteBookmark(string name)
    {
        if (Bookmarks.Find(_document, name) == null) return;
        var anchor = _anchorIndex;
        var caret = _caretIndex;
        ChangeBookmarks(d => Bookmarks.Remove(d, name));
        SetSelectionSilently(anchor, caret);
        RaiseSelectionChanged();
    }

    /// <summary>Selects a bookmark's text (or puts the caret at its point) and shows it. False when there is none of that name.</summary>
    public bool GoToBookmark(string name)
    {
        if (Bookmarks.Find(_document, name) is not { } place) return false;
        SetSelection(place.Start, place.Start + place.Length);
        BringCaretIntoView();
        return true;
    }

    /// <summary>Whether the bookmarks are shown (View > Bookmarks; Word's Options > Advanced > Show bookmarks).</summary>
    public bool ShowBookmarks
    {
        get => _showBookmarks;
        set
        {
            if (_showBookmarks == value) return;
            _showBookmarks = value;
            InvalidateVisual();
        }
    }

    private bool _showBookmarks;
    private List<BookmarkPlace>? _shownBookmarks;

    /// <summary>A change to the bookmarks, made on a copy and put back whole as one undo step.</summary>
    private void ChangeBookmarks(Action<TextDocument> change)
    {
        var copy = new TextDocument(_document.Paragraphs.ToList());
        change(copy);
        var after = new DocumentFragment(copy.Paragraphs.ToList()).AsAuthoritative();
        Undo.ApplyWithState(_document, 0, _document.Length, after, DocumentState.Of(_document), _caretIndex);
        InvalidateLayoutCache();
    }

    /// <summary>Word's grey brackets: "[" where a bookmark starts, "]" where it ends, an I-beam for one at a point.</summary>
    private void DrawBookmarks(DrawingContext context)
    {
        if (!_showBookmarks || InTextMode || _lines.Count == 0) return;
        _shownBookmarks ??= Bookmarks.All(_document);
        if (_shownBookmarks.Count == 0) return;

        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)), Math.Max(1, 0.9 * Zoom));
        foreach (var place in _shownBookmarks.Where(b => !b.Hidden))
        {
            if (place.Length == 0)
            {
                Bracket(context, pen, place.Start, 0);
                continue;
            }
            Bracket(context, pen, place.Start, 1);
            Bracket(context, pen, place.Start + place.Length, -1);
        }
    }

    /// <summary>One mark at an offset: an opening bracket (1), a closing one (-1), or an I-beam (0).</summary>
    private void Bracket(DrawingContext context, Pen pen, int offset, int facing)
    {
        var placed = LineForOffset(offset);
        if (placed == null || !OnScreen(placed.Y, placed.Y + placed.Height)) return;
        var x = XOnLine(placed, InnerOn(placed, offset));
        var top = placed.Y + 1;
        var bottom = placed.Y + placed.Height - 1;
        var arm = Math.Max(2, 2.5 * Zoom);
        using (context.PushClip(placed.Clip))
        {
            context.DrawLine(pen, new Point(x, top), new Point(x, bottom));
            if (facing == 0)
            {
                context.DrawLine(pen, new Point(x - arm, top), new Point(x + arm, top));
                context.DrawLine(pen, new Point(x - arm, bottom), new Point(x + arm, bottom));
                return;
            }
            context.DrawLine(pen, new Point(x, top), new Point(x + facing * arm, top));
            context.DrawLine(pen, new Point(x, bottom), new Point(x + facing * arm, bottom));
        }
    }
}

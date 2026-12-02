using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

// Comments in the editor (16.3).
//
// A comment marks the text it is on with its id (CharacterFormat.Comments),
// and the document holds its words (TextDocument.Comments). Every change to
// a comment — adding, replying, editing, resolving, deleting — is one undo
// step that restores both together (DocumentState). The commented text is
// shaded while the comment is open; a resolved one leaves its text plain.
public partial class DocumentEditor
{
    /// <summary>
    /// Comments on the selection, or on the word at the caret when nothing is
    /// selected. Returns the new comment's id, or null when there is no text
    /// there to comment on.
    /// </summary>
    public int? AddComment(string text)
    {
        var (start, length) = CommentRange();
        if (length == 0) return null;

        var id = Revisions.NextCommentId(_document);
        var comment = new Comment { Id = id, Author = Author, Date = Revision.Now(), Text = text };
        var (spanStart, spanLength, replacement, comments) = Revisions.AddComment(_document, start, length, comment);
        Undo.ApplyWithState(_document, spanStart, spanLength, replacement, DocumentState.Of(_document) with { Comments = comments }, _caretIndex);
        AuthorColour(Author);
        SetSelectionSilently(start, start + length);
        InvalidateLayoutCache();
        RaiseSelectionChanged();
        return id;
    }

    /// <summary>What a new comment would be on: the selection, or the word at the caret.</summary>
    public (int Start, int Length) CommentRange()
    {
        if (HasSelection) return Selection;
        var text = _document.GetText();
        if (text.Length == 0) return (0, 0);
        var (start, end) = WordAt(Math.Min(_caretIndex, text.Length - 1));
        return end > start && !char.IsWhiteSpace(text[start]) ? (start, end - start) : (0, 0);
    }

    public void ReplyToComment(int parentId, string text)
    {
        var reply = new Comment
        {
            Id = Revisions.NextCommentId(_document), Author = Author, Date = Revision.Now(), Text = text,
            ParentId = _document.Comments.FirstOrDefault(c => c.Id == parentId)?.ParentId ?? parentId,
        };
        ChangeComments(_document.Comments.Append(reply).ToList());
        AuthorColour(Author);
    }

    public void EditComment(int id, string text) =>
        ChangeComments(_document.Comments.Select(c => c.Id == id ? c with { Text = text } : c).ToList());

    /// <summary>Marks a comment and its replies resolved, or open again.</summary>
    public void SetCommentDone(int id, bool done) =>
        ChangeComments(_document.Comments.Select(c => c.Id == id || c.ParentId == id ? c with { Done = done } : c).ToList());

    /// <summary>Deletes a comment, its replies, and its mark in the text.</summary>
    public void DeleteComment(int id)
    {
        var comment = _document.Comments.FirstOrDefault(c => c.Id == id);
        if (comment == null) return;
        if (comment.ParentId != null)
        {
            ChangeComments(_document.Comments.Where(c => c.Id != id).ToList());
            return;
        }
        var (spanStart, spanLength, replacement, comments) = Revisions.DeleteComment(_document, id);
        Undo.ApplyWithState(_document, spanStart, spanLength, replacement, DocumentState.Of(_document) with { Comments = comments }, _caretIndex);
        _caretIndex = _anchorIndex = Math.Min(_caretIndex, _document.Length);
        InvalidateLayoutCache();
        RaiseSelectionChanged();
    }

    /// <summary>A change to the comments' words alone, as one undo step.</summary>
    private void ChangeComments(IReadOnlyList<Comment> comments)
    {
        var caret = _caretIndex;
        var anchor = _anchorIndex;
        Undo.ApplyWithState(_document, caret, 0, DocumentFragment.Empty, DocumentState.Of(_document) with { Comments = comments }, caret);
        SetSelectionSilently(anchor, caret);
        InvalidateLayoutCache();
        RaiseSelectionChanged();
    }

    /// <summary>Selects the text a comment is on. False when it is on none (its text was deleted).</summary>
    public bool SelectComment(int id)
    {
        var root = _document.Comments.FirstOrDefault(c => c.Id == id) is { ParentId: { } parent } ? parent : id;
        if (Revisions.RangeOf(_document, root) is not { } range) return false;
        SetSelection(range.Start, range.Start + range.Length);
        return true;
    }

    /// <summary>The comment the caret (or the selection's start) is in: the last begun, when they overlap.</summary>
    public int? CommentAtCaret
    {
        get
        {
            var at = Selection.Start;
            var format = HasSelection || at == 0 ? _document.CharacterFormatAt(at + 1) : _document.CharacterFormatAt(at);
            var ids = Revisions.CommentIds(format);
            return ids.Count == 0 ? null : ids[^1];
        }
    }

    // ========================================
    // DRAWING
    // ========================================

    /// <summary>Which comments are resolved, for the layout's stamp: resolving one changes no paragraph, but its shading goes.</summary>
    private string ResolvedComments() =>
        _document.Comments.Count == 0 ? "" : string.Join(",", _document.Comments.Where(c => c.Done).Select(c => c.Id));

    /// <summary>The shading behind commented text: a pale yellow, as on paper; null for text with no open comment.</summary>
    private IBrush? CommentShading(CharacterFormat f)
    {
        if (f.Comments == null) return null;
        var ids = Revisions.CommentIds(f);
        if (!ids.Any(id => _document.Comments.FirstOrDefault(c => c.Id == id) is { Done: false })) return null;

        const string pale = "#FFE68C";
        if (InTextMode)
            return _textPalette.Monochrome ? null : PaletteBrush(TextModePalette.Cga[TextModePalette.Nearest(pale) & 7]);
        if (LimitedScreen)
            return new SolidColorBrush(Color.Parse(LimitedHighlight(pale)));
        return new SolidColorBrush(Color.Parse(DisplayColourMap.Highlight(pale, _displayColours, Phosphor)));
    }
}

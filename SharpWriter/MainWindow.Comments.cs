using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

// Comments (16.3): the pane down the right of the window, Review ▸ New
// Comment (Ctrl+Alt+M), and on the text screen a Comments box that does the
// same. The pane and the box only ask; the editor makes each change, one
// undo step each.
public partial class MainWindow
{
    /// <summary>The pane is wanted; it shows unless the text screen is up.</summary>
    private bool _commentsWanted;

    /// <summary>Where a comment being written in the pane will go, chosen when it was begun.</summary>
    private (int Start, int Length)? _pendingComment;

    private void SetUpComments()
    {
        CommentPane.CommentChosen += id =>
        {
            if (!Editor.SelectComment(id)) SetStatus("That comment's text has been deleted; the comment is kept");
            Editor.Focus();
        };
        CommentPane.NewPosted += text =>
        {
            if (_pendingComment is { } range) Editor.SelectRange(range.Start, range.Length);
            _pendingComment = null;
            if (Editor.AddComment(text) is { } id) SetStatus("Comment added");
            RefreshComments();
        };
        CommentPane.ReplyPosted += (id, text) => { Editor.ReplyToComment(id, text); RefreshComments(); SetStatus("Reply added"); };
        CommentPane.Edited += (id, text) => { Editor.EditComment(id, text); RefreshComments(); SetStatus("Comment changed"); };
        CommentPane.DoneToggled += (id, done) => { Editor.SetCommentDone(id, done); RefreshComments(); SetStatus(done ? "Comment resolved" : "Comment reopened"); };
        CommentPane.DeleteRequested += id => { Editor.DeleteComment(id); RefreshComments(); SetStatus("Comment deleted"); };
        CommentPane.DraftEnded += () => { _pendingComment = null; Editor.Focus(); };
        CommentPane.CloseRequested += () => SetCommentsPane(false);

        CommentPane.Width = Math.Clamp(_prefs.CommentsPaneWidth, 180, 600);
    }

    private void OnToggleComments(object? sender, RoutedEventArgs e)
    {
        if (InTextScreen) _ = ShowTextCommentsAsync();
        else SetCommentsPane(!_commentsWanted);
    }

    private void SetCommentsPane(bool wanted, bool announce = true)
    {
        _commentsWanted = wanted;
        MenuCommentsPane.Header = (wanted ? "✓ " : "  ") + "C_omments Pane";
        UpdateCommentsVisibility();
        RefreshComments();
        if (announce) SetStatus(wanted ? "Comments pane: click a comment to go to its text" : "Comments pane closed");
        if (!wanted) Editor.Focus();
    }

    private void UpdateCommentsVisibility()
    {
        var shown = _commentsWanted && !InTextScreen;
        CommentPane.IsVisible = shown;
        CommentSplitter.IsVisible = shown;
    }

    /// <summary>The front document's comments, afresh.</summary>
    private void RefreshComments()
    {
        if (!CommentPane.IsVisible) return;
        var document = Editor.Document;
        CommentPane.Show(Revisions.Thread(document), Editor.AuthorColour, id => Quote(document, id), Editor.CommentAtCaret);
    }

    /// <summary>The text a comment is on, cut short.</summary>
    private static string Quote(TextDocument document, int id)
    {
        if (Revisions.RangeOf(document, id) is not { } range) return "";
        var text = document.GetText().Substring(range.Start, range.Length).Replace(Run.ObjectReplacement, ' ').Replace('\n', ' ').Trim();
        return text.Length > 80 ? text[..80] + "…" : text;
    }

    private void FollowInComments()
    {
        if (CommentPane.IsVisible) CommentPane.Follow(Editor.CommentAtCaret);
    }

    /// <summary>Opens the documents' first comments when a file that has some is opened.</summary>
    private void ShowCommentsIfAny()
    {
        if (Editor.Document.Comments.Count > 0 && !_commentsWanted && !InTextScreen) SetCommentsPane(true, announce: false);
        else RefreshComments();
    }

    // ========================================
    // THE REVIEW MENU'S COMMENT ITEMS
    // ========================================

    private void OnNewComment(object? sender, RoutedEventArgs e)
    {
        var range = Editor.CommentRange();
        if (range.Length == 0)
        {
            SetStatus("Select the text to comment on, or put the caret in a word");
            return;
        }
        if (InTextScreen)
        {
            _ = NewTextCommentAsync(range);
            return;
        }
        Editor.SelectRange(range.Start, range.Length);
        _pendingComment = range;
        if (!_commentsWanted) SetCommentsPane(true, announce: false);
        CommentPane.BeginNew(Quote(range));
        SetStatus("Write the comment, then Ctrl+Enter");
    }

    private string Quote((int Start, int Length) range)
    {
        var text = Editor.Document.GetText().Substring(range.Start, range.Length).Replace('\n', ' ').Trim();
        return text.Length > 80 ? text[..80] + "…" : text;
    }

    private void OnDeleteComment(object? sender, RoutedEventArgs e)
    {
        if (Editor.CommentAtCaret is not { } id)
        {
            SetStatus("Put the caret in commented text to delete its comment");
            return;
        }
        Editor.DeleteComment(id);
        RefreshComments();
        SetStatus("Comment deleted");
    }

    private void OnResolveComment(object? sender, RoutedEventArgs e)
    {
        if (Editor.CommentAtCaret is not { } id || Editor.Document.Comments.FirstOrDefault(c => c.Id == id) is not { } comment)
        {
            SetStatus("Put the caret in commented text to resolve its comment");
            return;
        }
        Editor.SetCommentDone(id, !comment.Done);
        RefreshComments();
        SetStatus(comment.Done ? "Comment reopened" : "Comment resolved");
    }

    // ========================================
    // THE WIDTH HANDLE
    // ========================================

    private bool _resizingComments;

    private void OnCommentSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        _resizingComments = true;
        e.Pointer.Capture(CommentSplitter);
        e.Handled = true;
    }

    private void OnCommentSplitterMoved(object? sender, PointerEventArgs e)
    {
        if (!_resizingComments) return;
        var x = e.GetPosition(CommentPane).X;
        CommentPane.Width = Math.Clamp(CommentPane.Bounds.Width - x, 180, Math.Max(200, Bounds.Width / 2));
    }

    private void OnCommentSplitterReleased(object? sender, PointerReleasedEventArgs e)
    {
        _resizingComments = false;
        e.Pointer.Capture(null);
    }

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    /// <summary>Asks for a comment's words in a text box. Null when cancelled or left empty.</summary>
    private async Task<string?> AskCommentTextAsync(string title, string start = "")
    {
        var box = new TextDialog(title, 66, 7);
        box.Add(new TextLabel("_Text:") { Column = 2, Row = 1 });
        var field = box.Add(new TextField(start) { Column = 9, Row = 1, Width = 54 });
        box.Focus(field);
        box.Buttons(("_OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await ShowTextDialogAsync(box) != "ok") return null;
        var text = field.Text.Trim();
        return text.Length == 0 ? null : text;
    }

    private async Task NewTextCommentAsync((int Start, int Length) range)
    {
        var text = await AskCommentTextAsync($"New Comment on “{Shorten(Quote(range), 40)}”");
        if (text == null) return;
        Editor.SelectRange(range.Start, range.Length);
        Editor.AddComment(text);
        SetStatus("Comment added: Review ▸ Comments Pane lists them");
    }

    private static string Shorten(string text, int length) => text.Length > length ? text[..(length - 1)] + "…" : text;

    /// <summary>
    /// The comments pane on the text screen: each comment and its replies as
    /// a list, and buttons to go to one, add, reply, edit, resolve and delete.
    /// The box closes to ask for words, and opens again after.
    /// </summary>
    private async Task ShowTextCommentsAsync()
    {
        var keep = Editor.CommentAtCaret;
        while (true)
        {
            var thread = Revisions.Thread(Editor.Document);
            string Line((Comment Comment, (int, int)? Range) t)
            {
                var c = t.Comment;
                var indent = c.ParentId == null ? "" : "  ↳ ";
                var done = c.Done ? " [resolved]" : "";
                var on = c.ParentId == null ? $" on “{Shorten(Quote(Editor.Document, c.Id), 24)}”" : "";
                return Shorten($"{indent}{c.Author}{on}: {c.Text}{done}", 71);
            }

            var box = new TextDialog("Comments", 78, 20);
            if (thread.Count == 0) box.Add(TextLabel.Literal("No comments yet: select some text and choose New.", 2, 1));
            var list = box.Add(new TextList(thread.Select(Line).ToList(), Math.Max(0, thread.ToList().FindIndex(t => t.Comment.Id == keep)))
                { Column = 2, Row = thread.Count == 0 ? 3 : 1, Width = 72, Height = 13 });
            box.Buttons(("_Go", "go", true, false), ("_New", "new", false, false), ("_Reply", "reply", false, false),
                        ("_Edit", "edit", false, false), ("Re_solve", "resolve", false, false), ("_Delete", "delete", false, false),
                        ("Close", "close", false, true));
            box.Focus(list);

            Comment? Chosen() => list.Selected >= 0 && list.Selected < thread.Count ? thread[list.Selected].Comment : null;
            list.Chosen += _ => box.Close("go");
            box.OnButton = id => id is "close" or "new" || Chosen() != null;

            var result = await ShowTextDialogAsync(box);
            var chosen = Chosen();
            keep = chosen?.Id;
            switch (result)
            {
                case "go" when chosen != null:
                    if (!Editor.SelectComment(chosen.Id)) SetStatus("That comment's text has been deleted; the comment is kept");
                    return;
                case "new":
                {
                    var range = Editor.CommentRange();
                    if (range.Length == 0) { SetStatus("Select the text to comment on first"); return; }
                    await NewTextCommentAsync(range);
                    keep = Editor.CommentAtCaret;
                    continue;
                }
                case "reply" when chosen != null:
                    if (await AskCommentTextAsync($"Reply to {chosen.Author}") is { } reply) Editor.ReplyToComment(chosen.Id, reply);
                    continue;
                case "edit" when chosen != null:
                    if (await AskCommentTextAsync("Edit Comment", chosen.Text) is { } edited) Editor.EditComment(chosen.Id, edited);
                    continue;
                case "resolve" when chosen != null:
                    Editor.SetCommentDone(chosen.ParentId ?? chosen.Id, !chosen.Done);
                    continue;
                case "delete" when chosen != null:
                    Editor.DeleteComment(chosen.Id);
                    keep = null;
                    continue;
                default:
                    return;
            }
        }
    }
}

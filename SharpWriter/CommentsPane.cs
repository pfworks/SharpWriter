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
/// The comments pane: the document's comments down the right of the window,
/// in the order their text comes, each with its replies under it and a stripe
/// in its author's colour. Click one to select the text it is on; the one the
/// caret is in is highlighted as it moves. Each has Reply, Edit, Resolve and
/// Delete; a new comment, a reply or an edit is written in a box in the pane,
/// and Ctrl+Enter posts it.
///
/// As with the navigation pane, the pane only says what was asked for; the
/// window does the editing, so each change is one undo step.
/// </summary>
public sealed class CommentsPane : Border
{
    public event Action<int>? CommentChosen;
    public event Action<string>? NewPosted;
    public event Action<int, string>? ReplyPosted;
    public event Action<int, string>? Edited;
    public event Action<int, bool>? DoneToggled;
    public event Action<int>? DeleteRequested;
    public event Action? DraftEnded;
    public event Action? CloseRequested;

    private enum DraftKind { New, Reply, Edit }

    private readonly StackPanel _cards = new() { Spacing = 8, Margin = new Thickness(8, 2, 8, 10) };
    private readonly TextBlock _empty;
    private readonly ScrollViewer _scroller;

    private IReadOnlyList<(Comment Comment, (int Start, int Length)? Range)> _thread = Array.Empty<(Comment, (int, int)?)>();
    private Func<string, string> _colourOf = _ => "#808080";
    private Func<int, string> _quoteOf = _ => "";
    private int? _current;
    private readonly Dictionary<int, Border> _shown = new();

    // The box being written in, if any: what it is for, and its text across rebuilds.
    private (DraftKind Kind, int Id, string Quote)? _draft;
    private string _draftText = "";

    public CommentsPane()
    {
        this[!BackgroundProperty] = this.GetResourceObservable("SwChromeBackground").ToBinding();
        this[!BorderBrushProperty] = this.GetResourceObservable("SwChromeBorder").ToBinding();
        BorderThickness = new Thickness(1, 0, 0, 0);

        var title = new TextBlock { Text = "Comments", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        title[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();
        var close = new Button
        {
            Content = "✕", FontSize = 10, Padding = new Thickness(5, 1), MinWidth = 0, MinHeight = 0,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
        };
        close[!TemplatedControl.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();
        ToolTip.SetTip(close, "Close the comments pane");
        close.Click += (_, _) => CloseRequested?.Invoke();
        var header = new DockPanel { Margin = new Thickness(10, 6, 4, 6) };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(title);
        DockPanel.SetDock(header, Dock.Top);

        _empty = new TextBlock
        {
            Text = "No comments. Select some text and choose Review ▸ New Comment (Ctrl+Alt+M).",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 6), FontSize = 11.5, Opacity = 0.75,
        };
        _empty[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();

        _scroller = new ScrollViewer
        {
            Content = new StackPanel { Children = { _empty, _cards } },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var dock = new DockPanel();
        dock.Children.Add(header);
        dock.Children.Add(_scroller);
        Child = dock;
    }

    /// <summary>The box being written in, for the harness: null when there is none.</summary>
    public TextBox? DraftBox { get; private set; }

    /// <summary>The ids shown, top to bottom, replies after their comment.</summary>
    public IReadOnlyList<int> ShownIds => _thread.Select(t => t.Comment.Id).ToList();

    public int? Current => _current;

    /// <summary>Shows a document's comments, and the one the caret is in.</summary>
    public void Show(IReadOnlyList<(Comment Comment, (int Start, int Length)? Range)> thread,
                     Func<string, string> colourOf, Func<int, string> quoteOf, int? current)
    {
        _thread = thread;
        _colourOf = colourOf;
        _quoteOf = quoteOf;
        _current = current;
        // A draft for a comment that has gone goes with it.
        if (_draft is { Kind: not DraftKind.New } d && !thread.Any(t => t.Comment.Id == d.Id)) _draft = null;
        Rebuild();
    }

    /// <summary>Only the caret moved: the highlight follows it.</summary>
    public void Follow(int? current)
    {
        if (current == _current) return;
        _current = current;
        Restyle();
        if (current is { } id && _shown.TryGetValue(id, out var card)) card.BringIntoView();
    }

    /// <summary>Opens a box at the top to write a new comment on the quoted text.</summary>
    public void BeginNew(string quote) => Begin(DraftKind.New, 0, quote, "");

    public void BeginReply(int id) => Begin(DraftKind.Reply, RootOf(id), "", "");

    public void BeginEdit(int id) => Begin(DraftKind.Edit, id, "", _thread.FirstOrDefault(t => t.Comment.Id == id).Comment?.Text ?? "");

    private void Begin(DraftKind kind, int id, string quote, string text)
    {
        _draft = (kind, id, quote);
        _draftText = text;
        Rebuild();
        if (DraftBox is { } box)
        {
            // Once it is laid out: a box not yet in the tree takes no focus, and
            // the pane may have only just been shown.
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (DraftBox != box) return;
                box.Focus();
                box.CaretIndex = box.Text?.Length ?? 0;
                box.BringIntoView();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>Posts what is written in the box, if anything is.</summary>
    public void PostDraft()
    {
        if (_draft is not { } draft) return;
        var text = (DraftBox?.Text ?? _draftText).Trim();
        _draft = null;
        _draftText = "";
        if (text.Length > 0)
        {
            switch (draft.Kind)
            {
                case DraftKind.New: NewPosted?.Invoke(text); break;
                case DraftKind.Reply: ReplyPosted?.Invoke(draft.Id, text); break;
                case DraftKind.Edit: Edited?.Invoke(draft.Id, text); break;
            }
        }
        Rebuild();
        DraftEnded?.Invoke();
    }

    public void CancelDraft()
    {
        if (_draft == null) return;
        _draft = null;
        _draftText = "";
        Rebuild();
        DraftEnded?.Invoke();
    }

    private int RootOf(int id) => _thread.FirstOrDefault(t => t.Comment.Id == id).Comment?.ParentId ?? id;

    // ========================================
    // BUILDING THE CARDS
    // ========================================

    private void Rebuild()
    {
        if (DraftBox != null) _draftText = DraftBox.Text ?? "";
        DraftBox = null;
        _cards.Children.Clear();
        _shown.Clear();
        _empty.IsVisible = _thread.Count == 0 && _draft == null;

        if (_draft is { Kind: DraftKind.New } fresh)
            _cards.Children.Add(Card(null, fresh.Quote, draftInside: true));

        Border? root = null;
        StackPanel? replies = null;
        foreach (var (comment, range) in _thread)
        {
            if (comment.ParentId == null)
            {
                replies = new StackPanel { Spacing = 6 };
                root = Card(comment, range == null ? "(its text was deleted)" : _quoteOf(comment.Id), draftInside: false, replies);
                _cards.Children.Add(root);
                _shown[comment.Id] = root;
            }
            else if (replies != null && root != null)
            {
                var reply = Card(comment, null, draftInside: false);
                replies.Children.Add(reply);
                _shown[comment.Id] = root;
            }
            if (_draft is { } d && d.Kind != DraftKind.New && replies != null && IsLastOfThread(comment) && RootOf(comment.Id) == RootOf(d.Id) && d.Kind == DraftKind.Reply)
                replies.Children.Add(DraftEditor("Post", "Reply…"));
        }
        Restyle();
    }

    private bool IsLastOfThread(Comment comment)
    {
        var index = _thread.ToList().FindIndex(t => t.Comment.Id == comment.Id);
        return index == _thread.Count - 1 || _thread[index + 1].Comment.ParentId == null;
    }

    /// <summary>One comment's card: its author and time, what it is on, its words, and what can be done with it.</summary>
    private Border Card(Comment? comment, string? quote, bool draftInside, StackPanel? replies = null)
    {
        var stack = new StackPanel { Spacing = 3 };
        var author = comment?.Author ?? "";
        var colour = comment == null ? "#808080" : _colourOf(author);

        if (comment != null)
        {
            var name = new TextBlock { Text = author, FontWeight = FontWeight.SemiBold, FontSize = 12 };
            name[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();
            var when = new TextBlock { Text = comment.Date == default ? "" : comment.Date.ToString("d MMM, HH:mm"), FontSize = 10.5, Opacity = 0.7, Margin = new Thickness(6, 1, 0, 0) };
            when[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();
            var line = new StackPanel { Orientation = Orientation.Horizontal, Children = { name, when } };
            if (comment.Done)
            {
                var done = new TextBlock { Text = "Resolved", FontSize = 10.5, Margin = new Thickness(6, 1, 0, 0), FontStyle = FontStyle.Italic };
                done[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwAccent").ToBinding();
                line.Children.Add(done);
            }
            stack.Children.Add(line);
        }

        if (!string.IsNullOrEmpty(quote))
        {
            var quoted = new TextBlock
            {
                Text = "“" + quote + "”", FontStyle = FontStyle.Italic, FontSize = 11, Opacity = 0.75,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, TextWrapping = TextWrapping.Wrap,
            };
            quoted[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();
            stack.Children.Add(quoted);
        }

        var editing = comment != null && _draft is { Kind: DraftKind.Edit } d && d.Id == comment.Id;
        if (draftInside) stack.Children.Add(DraftEditor("Post", "Write a comment…"));
        else if (editing) stack.Children.Add(DraftEditor("Save", ""));
        else if (comment != null)
        {
            var words = new TextBlock { Text = comment.Text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            words[!TextBlock.ForegroundProperty] = this.GetResourceObservable("SwStatusForeground").ToBinding();
            stack.Children.Add(words);

            var actions = new WrapPanel { Margin = new Thickness(-4, 1, 0, 0) };
            var id = comment.Id;
            if (comment.ParentId == null) actions.Children.Add(ActionButton("Reply", () => BeginReply(id)));
            actions.Children.Add(ActionButton("Edit", () => BeginEdit(id)));
            if (comment.ParentId == null) actions.Children.Add(ActionButton(comment.Done ? "Reopen" : "Resolve", () => DoneToggled?.Invoke(id, !comment.Done)));
            actions.Children.Add(ActionButton("Delete", () => DeleteRequested?.Invoke(id)));
            stack.Children.Add(actions);
        }

        if (replies != null) stack.Children.Add(replies);

        var card = new Border
        {
            Child = stack,
            Padding = new Thickness(8, 6, 6, 6),
            BorderThickness = new Thickness(3, 0, 0, 0),
            BorderBrush = new SolidColorBrush(Color.Parse(colour)),
            CornerRadius = new CornerRadius(2),
            Opacity = comment is { Done: true } ? 0.6 : 1,
            Tag = comment?.Id,
        };
        if (comment?.ParentId != null) card.Padding = new Thickness(8, 4, 2, 2);
        if (comment != null && comment.ParentId == null)
        {
            var id = comment.Id;
            card.Cursor = new Cursor(StandardCursorType.Hand);
            card.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(card).Properties.IsLeftButtonPressed || e.Source is TextBox) return;
                _current = id;
                Restyle();
                CommentChosen?.Invoke(id);
            };
        }
        return card;
    }

    private Button ActionButton(string label, Action act)
    {
        var button = new Button
        {
            Content = label, FontSize = 11, Padding = new Thickness(4, 1), MinHeight = 0, MinWidth = 0,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
        };
        button[!TemplatedControl.ForegroundProperty] = this.GetResourceObservable("SwAccent").ToBinding();
        button.Click += (_, e) => { act(); e.Handled = true; };
        return button;
    }

    /// <summary>The box to write a comment, reply or edit in: Ctrl+Enter or the button posts it, Esc cancels.</summary>
    private Control DraftEditor(string post, string prompt)
    {
        var box = new TextBox
        {
            Name = "DraftBox", Text = _draftText, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MinHeight = 48, FontSize = 12, Watermark = prompt,
        };
        // On the way down: the box takes Enter for itself before a handler on the way up would see it.
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { PostDraft(); e.Handled = true; }
            else if (e.Key == Key.Escape) { CancelDraft(); e.Handled = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DraftBox = box;
        var ok = new Button { Content = post, Name = "PostButton", FontSize = 11.5, Padding = new Thickness(10, 2), MinHeight = 0 };
        ok.Click += (_, e) => { PostDraft(); e.Handled = true; };
        var cancel = new Button { Content = "Cancel", FontSize = 11.5, Padding = new Thickness(10, 2), MinHeight = 0 };
        cancel.Click += (_, e) => { CancelDraft(); e.Handled = true; };
        ToolTip.SetTip(ok, "Ctrl+Enter");
        return new StackPanel
        {
            Spacing = 4,
            Children = { box, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } } },
        };
    }

    private void Restyle()
    {
        foreach (var child in _cards.Children.OfType<Border>())
        {
            var isCurrent = child.Tag is int id && id == _current;
            if (isCurrent) child[!Border.BackgroundProperty] = this.GetResourceObservable("SwChromeHover").ToBinding();
            else child.Background = new SolidColorBrush(Color.FromArgb(18, 128, 128, 128));
        }
    }
}

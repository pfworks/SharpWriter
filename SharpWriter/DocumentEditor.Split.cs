using System;
using SharpWriter.Model;

namespace SharpWriter;

// A split window (Phase 51), as Word's View ▸ Split: two panes on one
// document. Each pane is an editor of its own, with its own caret, scroll
// position, view and zoom; they share the document and its undo history, so an
// edit in either is in both, and undo takes back the last edit whichever pane
// made it. The pane being worked in is the active one; the other follows.
public partial class DocumentEditor
{
    private DocumentEditor? _twin;
    private TextDocument? _followed;

    /// <summary>The other pane of a split window, or null.</summary>
    public DocumentEditor? Twin => _twin;

    /// <summary>
    /// Whether this is the pane being worked in. The other pane keeps its
    /// caret on the same text as edits go in before it, and lays out again.
    /// </summary>
    public bool IsActivePane { get; set; } = true;

    /// <summary>
    /// Makes this editor a second pane on <paramref name="source"/>'s document:
    /// its undo history, its look, view and zoom, its caret. Not active until
    /// it is worked in.
    /// </summary>
    public void ViewSameDocumentAs(DocumentEditor source)
    {
        StopViewingTwin();
        source.StopViewingTwin();
        _twin = source;
        source._twin = this;
        Undo = source.Undo;
        _document = source._document;
        CopyViewFrom(source);
        _caretIndex = source._caretIndex;
        _anchorIndex = source._anchorIndex;
        IsActivePane = false;
        Undo.Changed += OnSharedUndoChanged;
        source.Undo.Changed -= source.OnSharedUndoChanged;
        source.Undo.Changed += source.OnSharedUndoChanged;
        source.PageSetupChanged += OnTwinPageSetup;
        PageSetupChanged += source.OnTwinPageSetup;
        Follow(_document);
        source.Follow(source._document);
        InvalidateLayoutCache();
    }

    /// <summary>Ends the pairing, on both sides: the window goes back to one pane.</summary>
    public void StopViewingTwin()
    {
        if (_twin is not { } twin) return;
        Undo.Changed -= OnSharedUndoChanged;
        twin.Undo.Changed -= twin.OnSharedUndoChanged;
        twin.PageSetupChanged -= OnTwinPageSetup;
        PageSetupChanged -= twin.OnTwinPageSetup;
        Follow(null);
        twin.Follow(null);
        twin._twin = null;
        _twin = null;
        twin.IsActivePane = IsActivePane = true;
    }

    /// <summary>Takes the other pane's look (colours, screen, spelling), keeping this pane's own view and zoom.</summary>
    public void CopyLookFrom(DocumentEditor other)
    {
        var (mode, zoom) = (ViewMode, Zoom);
        CopyViewFrom(other);
        ViewMode = mode;
        Zoom = zoom;
    }

    /// <summary>The caret and scroll offset a pane had: for the pane left when the split is removed.</summary>
    public void TakeSelectionFrom(DocumentEditor other) => SetSelection(other._anchorIndex, other._caretIndex);

    private void Follow(TextDocument? document)
    {
        if (_followed != null) _followed.Changed -= OnSharedTextChange;
        _followed = document;
        if (document != null) document.Changed += OnSharedTextChange;
    }

    /// <summary>The other pane changed the text: this pane's caret stays on the same words.</summary>
    private void OnSharedTextChange(TextChange change)
    {
        if (IsActivePane || _twin == null) return;
        _anchorIndex = change.Track(_anchorIndex);
        _caretIndex = change.Track(_caretIndex);
        InvalidateLayoutCache();
    }

    private void OnSharedUndoChanged()
    {
        if (!IsActivePane) FollowTwin();
    }

    private void OnTwinPageSetup(object? sender, EventArgs e)
    {
        if (!IsActivePane) InvalidateLayoutCache();
    }

    /// <summary>
    /// Catches up with the other pane: its document if it has a new one (a
    /// file opened into the window), the caret kept inside the text, laid out again.
    /// </summary>
    internal void FollowTwin()
    {
        if (_twin is not { } twin) return;
        if (twin._document != _document)
        {
            _document = twin._document;
            Undo = twin.Undo;
            Follow(_document);
            _caretIndex = _anchorIndex = 0;
            _pendingFormat = null;
        }
        _caretIndex = Math.Clamp(_caretIndex, 0, _document.Length);
        _anchorIndex = Math.Clamp(_anchorIndex, 0, _document.Length);
        InvalidateLayoutCache();
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// One reversible change: the range that was replaced, what was there before,
/// and what replaced it. Because both sides are fragments, undo and redo are
/// the same operation with the two swapped.
/// </summary>
public sealed class DocumentEdit
{
    public int Start { get; }
    public DocumentFragment Before { get; }
    public DocumentFragment After { get; private set; }

    public int CaretBefore { get; }
    public int CaretAfter { get; private set; }

    /// <summary>Whether consecutive typing may be merged into this entry.</summary>
    public bool Coalescable { get; }

    /// <summary>
    /// For a change to the sections' own properties — page setup, headers and
    /// footers, numbering — rather than to the text: every section's
    /// properties before and after. Null for a text edit.
    /// </summary>
    public IReadOnlyList<SectionFormat>? SectionsBefore { get; init; }
    public IReadOnlyList<SectionFormat>? SectionsAfter { get; init; }

    public bool IsSectionEdit => SectionsBefore != null;

    /// <summary>
    /// For an edit that also changed the document's own state — its styles,
    /// whether it is an adventure — that state before and after, restored with
    /// the text. Null when only the text changed.
    /// </summary>
    public DocumentState? StateBefore { get; init; }
    public DocumentState? StateAfter { get; init; }

    public DocumentEdit(int start, DocumentFragment before, DocumentFragment after,
                        int caretBefore, int caretAfter, bool coalescable = false)
    {
        Start = start;
        Before = before;
        After = after;
        CaretBefore = caretBefore;
        CaretAfter = caretAfter;
        Coalescable = coalescable;
    }

    internal void Extend(DocumentFragment after, int caretAfter)
    {
        After = after;
        CaretAfter = caretAfter;
    }
}

/// <summary>What a document is beyond its text and sections: its style sheet, its adventure settings and its comments.</summary>
public sealed record DocumentState(StyleSheet Styles, AdventureSettings? Adventure, IReadOnlyList<Comment>? Comments = null,
                                   SectionFormat? FinalSection = null)
{
    /// <summary>The document's state now, its last section's page included, so restoring a version can be undone whole.</summary>
    public static DocumentState Of(TextDocument document) => new(document.Styles, document.Adventure, document.Comments, document.FinalSection);

    public void ApplyTo(TextDocument document)
    {
        document.Styles = Styles;
        document.Adventure = Adventure;
        if (Comments != null) document.Comments = Comments;
        if (FinalSection != null) document.FinalSection = FinalSection;
    }
}

/// <summary>
/// Undo/redo history for a <see cref="TextDocument"/>.
///
/// The TextBox's own undo stack disappeared with the control, so this replaces
/// it — and unlike that one it also restores formatting, because the fragments
/// it stores carry runs rather than plain text.
/// </summary>
public sealed class UndoStack
{
    private readonly List<DocumentEdit> _edits = new();

    /// <summary>Number of entries currently applied; everything past it is redoable.</summary>
    private int _applied;

    private DateTime _lastEditAt = DateTime.MinValue;
    private bool _coalescingBroken = true;

    /// <summary>Consecutive typing merges into one entry while it stays within this gap.</summary>
    public TimeSpan CoalesceWindow { get; init; } = TimeSpan.FromSeconds(2);

    public int Capacity { get; init; } = 500;

    public bool CanUndo => _applied > 0;
    public bool CanRedo => _applied < _edits.Count;

    /// <summary>Raised whenever the document is mutated through this stack.</summary>
    public event Action? Changed;

    /// <summary>
    /// Raised when an edit is refused because the document is read-only (a
    /// saved version, being looked at): every edit comes this way, so this is
    /// where it is stopped. The document says why (<see cref="TextDocument.ReadOnlyReason"/>).
    /// </summary>
    public static event Action<TextDocument>? Refused;

    private static bool Refuse(TextDocument document)
    {
        if (document.ReadOnlyReason == null) return false;
        Refused?.Invoke(document);
        return true;
    }

    /// <summary>
    /// Performs an edit against the document and records it.
    /// Returns the caret position the edit leaves behind.
    /// </summary>
    public int Apply(TextDocument document, int start, int length,
                     DocumentFragment fragment, int caretBefore, bool coalescable = false)
    {
        if (Refuse(document)) return caretBefore;
        var before = document.Replace(start, length, fragment);
        var caretAfter = start + fragment.Length;

        // An edit that set paragraph formats can only be undone by one that
        // sets them back: replacing a whole paragraph otherwise keeps the
        // format it has, which is the one being undone.
        if (fragment.FormatIsAuthoritative) before = before.AsAuthoritative();

        if (TryCoalesce(document, start, length, fragment, caretAfter, coalescable))
        {
            _lastEditAt = DateTime.UtcNow;
            Changed?.Invoke();
            return caretAfter;
        }

        // Anything still redoable is now unreachable.
        if (_applied < _edits.Count) _edits.RemoveRange(_applied, _edits.Count - _applied);

        _edits.Add(new DocumentEdit(start, before, fragment, caretBefore, caretAfter, coalescable));
        _applied = _edits.Count;

        if (_edits.Count > Capacity)
        {
            var excess = _edits.Count - Capacity;
            _edits.RemoveRange(0, excess);
            _applied -= excess;
        }

        _lastEditAt = DateTime.UtcNow;
        _coalescingBroken = false;
        Changed?.Invoke();
        return caretAfter;
    }

    /// <summary>
    /// Changes the sections' own properties — page setup, headers and footers,
    /// numbering — as one undoable step. They live partly on paragraph marks
    /// and partly on the document, outside the text a fragment can carry, so
    /// the entry keeps every section's properties from before and after.
    /// </summary>
    public void ApplySections(TextDocument document, IReadOnlyList<SectionFormat> after, int caret)
    {
        if (Refuse(document)) return;
        var before = document.SectionFormats();
        document.SetSectionFormats(after);

        if (_applied < _edits.Count) _edits.RemoveRange(_applied, _edits.Count - _applied);
        _edits.Add(new DocumentEdit(0, DocumentFragment.Empty, DocumentFragment.Empty, caret, caret)
        {
            SectionsBefore = before,
            SectionsAfter = after.ToList(),
        });
        _applied = _edits.Count;

        if (_edits.Count > Capacity)
        {
            var excess = _edits.Count - Capacity;
            _edits.RemoveRange(0, excess);
            _applied -= excess;
        }

        _coalescingBroken = true;
        Changed?.Invoke();
    }

    /// <summary>
    /// Replaces text and changes the document's state (<see cref="DocumentState"/>)
    /// together, as one undoable step: restyling a whole document as it becomes
    /// an adventure, say. Never coalesced.
    /// </summary>
    public int ApplyWithState(TextDocument document, int start, int length, DocumentFragment fragment,
                              DocumentState after, int caretBefore)
    {
        if (Refuse(document)) return caretBefore;
        var stateBefore = DocumentState.Of(document);
        after.ApplyTo(document);
        var before = document.Replace(start, length, fragment);
        if (fragment.FormatIsAuthoritative) before = before.AsAuthoritative();
        var caretAfter = start + fragment.Length;

        if (_applied < _edits.Count) _edits.RemoveRange(_applied, _edits.Count - _applied);
        _edits.Add(new DocumentEdit(start, before, fragment, caretBefore, caretAfter)
        {
            StateBefore = stateBefore,
            StateAfter = after,
        });
        _applied = _edits.Count;

        if (_edits.Count > Capacity)
        {
            var excess = _edits.Count - Capacity;
            _edits.RemoveRange(0, excess);
            _applied -= excess;
        }

        _coalescingBroken = true;
        Changed?.Invoke();
        return caretAfter;
    }

    /// <summary>Whether the edit last undone or redone changed the sections rather than the text.</summary>
    public bool LastWasSectionEdit { get; private set; }

    /// <summary>
    /// Folds a single typed character into the previous entry when it directly
    /// continues it, so undo steps back by a word-ish chunk rather than one
    /// keystroke at a time.
    /// </summary>
    private bool TryCoalesce(TextDocument document, int start, int length,
                             DocumentFragment fragment, int caretAfter, bool coalescable)
    {
        if (!coalescable || _coalescingBroken) return false;
        if (length != 0) return false;                       // only pure insertions
        if (_applied == 0 || _applied != _edits.Count) return false;
        if (DateTime.UtcNow - _lastEditAt > CoalesceWindow) return false;

        var last = _edits[^1];
        if (!last.Coalescable || last.IsSectionEdit) return false;
        if (!last.Before.IsEmpty) return false;              // previous was also an insertion
        if (last.Start + last.After.Length != start) return false;

        // A paragraph break is a natural undo boundary.
        if (fragment.Paragraphs.Count > 1 || last.After.Paragraphs.Count > 1) return false;

        var merged = document.Extract(last.Start, last.After.Length + fragment.Length);
        last.Extend(merged, caretAfter);
        return true;
    }

    /// <summary>Reverts the most recent edit. Returns the caret position to restore.</summary>
    public int Undo(TextDocument document)
    {
        if (!CanUndo) return -1;

        var edit = _edits[--_applied];
        LastWasSectionEdit = edit.IsSectionEdit;
        if (edit.IsSectionEdit) document.SetSectionFormats(edit.SectionsBefore!);
        else document.Replace(edit.Start, edit.After.Length, edit.Before);
        edit.StateBefore?.ApplyTo(document);

        _coalescingBroken = true;
        Changed?.Invoke();
        return edit.CaretBefore;
    }

    /// <summary>Re-applies the next undone edit. Returns the caret position to restore.</summary>
    public int Redo(TextDocument document)
    {
        if (!CanRedo) return -1;

        var edit = _edits[_applied++];
        LastWasSectionEdit = edit.IsSectionEdit;
        if (edit.IsSectionEdit) document.SetSectionFormats(edit.SectionsAfter!);
        else document.Replace(edit.Start, edit.Before.Length, edit.After);
        edit.StateAfter?.ApplyTo(document);

        _coalescingBroken = true;
        Changed?.Invoke();
        return edit.CaretAfter;
    }

    /// <summary>
    /// Ends the current run of coalesced typing, so the next keystroke starts a
    /// fresh undo entry. Called when the caret moves, focus changes, or the
    /// document is saved.
    /// </summary>
    public void BreakCoalescing() => _coalescingBroken = true;

    public void Clear()
    {
        _edits.Clear();
        _applied = 0;
        _coalescingBroken = true;
    }
}

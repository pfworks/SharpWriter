using System;
using SharpWriter.Model;

namespace SharpWriter;

// AutoCorrect as you type (rules in Model/AutoCorrect.cs). After a character
// is typed, or at Enter, the paragraph up to the caret is looked at; a
// correction is made as an undo step of its own, so Ctrl+Z straight after
// gives back exactly what was typed, as in Word. Through ReplaceSelection, so
// a correction is tracked when changes are.
public partial class DocumentEditor
{
    /// <summary>
    /// What AutoCorrect does here. Off unless the window turns it on: an editor
    /// made by a harness or a tool types exactly what it is given.
    /// </summary>
    public AutoCorrectOptions AutoCorrectOptions { get; set; } = AutoCorrectOptions.Default with { Enabled = false };

    /// <summary>Raised when AutoCorrect has changed something, with what it did, for the status bar.</summary>
    public event System.Action<string>? AutoCorrected;

    /// <summary>A character has just been typed: correct what it finishes, or begin a list.</summary>
    private void AutoCorrectTyped()
    {
        if (!AutoCorrectOptions.Enabled || HasSelection) return;
        var caret = _caretIndex;
        var (index, offset) = _document.Locate(caret);
        var paragraphStart = caret - offset;
        var before = _document.GetText(paragraphStart, offset);

        if (!_document.Paragraphs[index].Format.IsList && Model.AutoCorrect.ListStart(before, AutoCorrectOptions) is { } list)
        {
            StartListByTyping(index, list.Length, list.Kind);
            return;
        }
        if (Model.AutoCorrect.AfterTyping(before, AutoCorrectOptions) is { } fix)
            ApplyCorrection(paragraphStart + fix.Start, fix.Length, fix.Replacement, caret);
        LinkTypedAddress("");
    }

    /// <summary>Enter is about to be pressed: the word it ends may want correcting first.</summary>
    private void AutoCorrectAtEnter()
    {
        if (!AutoCorrectOptions.Enabled || HasSelection) return;
        var caret = _caretIndex;
        var (_, offset) = _document.Locate(caret);
        var paragraphStart = caret - offset;
        var before = _document.GetText(paragraphStart, offset);
        if (Model.AutoCorrect.AfterTyping(before + "\n", AutoCorrectOptions) is { } fix)
            ApplyCorrection(paragraphStart + fix.Start, fix.Length, fix.Replacement, caret);
        LinkTypedAddress("\n");
    }

    /// <summary>
    /// A web or e-mail address the space, tab or Enter just typed finished
    /// (<paramref name="typed"/> is "\n" for an Enter not yet made) becomes a
    /// link, as an undo step of its own. Not an address already linked.
    /// </summary>
    private void LinkTypedAddress(string typed)
    {
        var caret = _caretIndex;
        var (_, offset) = _document.Locate(caret);
        var paragraphStart = caret - offset;
        if (Model.AutoCorrect.LinkAfterTyping(_document.GetText(paragraphStart, offset) + typed, AutoCorrectOptions) is not { } link) return;
        var start = paragraphStart + link.Start;
        if (Hyperlinks.LinkOfCharacter(_document, start) != null) return;

        Undo.BreakCoalescing();
        MapRangeFormat(start, link.Length, f => f with { Link = link.Address });
        Undo.BreakCoalescing();
        AutoCorrected?.Invoke($"AutoCorrect: a link to {link.Address}   (Ctrl+Z to undo it)");
    }

    /// <summary>Replaces a stretch as an undo step of its own, in the lettering of its first character, and puts the caret back after what was typed.</summary>
    private void ApplyCorrection(int start, int length, string replacement, int caret)
    {
        var was = _document.GetText(start, length);
        Undo.BreakCoalescing();
        var format = _document.CharacterFormatAt(start + 1);   // the character at start
        var fragment = DocumentFragment.FromText(replacement, format, _document.ParagraphFormatAt(start));

        // As ReplaceSelection does, but recording the caret where it really was
        // (after what was typed), so Ctrl+Z puts it back there.
        var edit = EditFor(start, length, fragment);
        Undo.Apply(_document, edit.Start, edit.Length, edit.Fragment, caret);
        // After the correction (tracked, the deleted text stays: the edit says where its end is), then what followed it.
        var after = Math.Clamp(edit.Caret + caret - (start + length), 0, _document.Length);
        _anchorIndex = _caretIndex = after;
        _pendingFormat = null;
        Undo.BreakCoalescing();

        InvalidateLayoutCache();
        InvalidateSelectionCache();
        RaiseSelectionChanged();
        BringCaretIntoView();
        AutoCorrected?.Invoke($"AutoCorrect: {was.Trim()} → {replacement.Trim()}   (Ctrl+Z to undo it)");
    }

    /// <summary>"1. " or "* " typed at a paragraph's start: the marker goes, and the paragraph is a list item. One undo step.</summary>
    private void StartListByTyping(int index, int markerLength, ListKind kind)
    {
        var start = _document.StartOfParagraph(index);
        var length = _document.Paragraphs[index].Length;

        Undo.BreakCoalescing();
        // Authoritative both ways, as ApplyStyle's, so undo brings back the marker and the plain paragraph.
        var before = _document.Extract(start, length).AsAuthoritative();
        _document.Replace(start, markerLength, DocumentFragment.Empty);
        _document.MapParagraphFormat(start, 0, f => f with { List = kind, ListLevel = 0 });
        var after = _document.Extract(start, length - markerLength).AsAuthoritative();
        _document.Replace(start, length - markerLength, before);
        Undo.Apply(_document, start, length, after, _caretIndex);
        Undo.BreakCoalescing();

        SetSelectionSilently(start, start);
        InvalidateLayoutCache();
        RaiseSelectionChanged();
        AutoCorrected?.Invoke(kind == ListKind.Number
            ? "AutoCorrect: a numbered list   (Ctrl+Z to undo it)"
            : "AutoCorrect: a bulleted list   (Ctrl+Z to undo it)");
    }
}

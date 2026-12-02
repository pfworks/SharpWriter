using System;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.Sound;

namespace SharpWriter.Keyboard;

/// <summary>
/// WordStar keybindings, layered over <see cref="DocumentEditor"/> the same
/// way emacs mode is: tunnelling in ahead of the editor's own keys.
///
/// <see cref="WordStarKeys"/> decides what a keystroke means; this carries it
/// out. Motions go through the editor's own <see cref="DocumentEditor.Move"/>,
/// so ^E moves exactly as Up does — through wrapped lines, tables and page
/// breaks. Anything the window owns (saving, finding, formatting) is handed up
/// as an <see cref="AppCommand"/>.
/// </summary>
public sealed class WordStarKeyHandler
{
    private readonly DocumentEditor _editor;
    private readonly WordStarKeys _keys = new();

    // The marked block and the ten place markers. Offsets, kept in step with
    // the text by the document's Changed event, so typing above a block does
    // not leave its markers pointing at the wrong words.
    private int? _blockBegin;
    private int? _blockEnd;
    private bool _blockHidden;
    private readonly int?[] _markers = new int?[10];

    private TextDocument? _tracked;

    /// <summary>Set when a key was consumed whose text input must not reach the editor.</summary>
    private bool _swallowText;

    private bool _enabled;

    public WordStarKeyHandler(DocumentEditor editor)
    {
        _editor = editor;
        _editor.AddHandler(InputElement.KeyDownEvent, HandleKeyDown, RoutingStrategies.Tunnel);
        _editor.AddHandler(InputElement.TextInputEvent, HandleTextInput, RoutingStrategies.Tunnel);
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            _keys.Reset();
            ClearBlock();
            if (value) Track();
        }
    }

    /// <summary>Messages for the status bar: the pending prefix, what a command did.</summary>
    public event Action<string>? Status;

    /// <summary>Raised for commands the window carries out.</summary>
    public event Action<AppCommand>? AppCommandRequested;

    /// <summary>The marked block, for tests and the status bar; null when unmarked.</summary>
    public (int Begin, int End)? Block =>
        _blockBegin is { } b && _blockEnd is { } e ? (b, e) : null;

    /// <summary>The prefix waiting for its second key, if any.</summary>
    public char? PendingPrefix => _keys.Prefix;

    private void Report(string message) => Status?.Invoke(message);

    private void HandleTextInput(object? sender, TextInputEventArgs e)
    {
        if (!_swallowText) return;
        _swallowText = false;
        e.Handled = true;
    }

    private void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        // A key's text input arrives before the next key goes down, so a
        // swallow left over from a key that produced no text must not live on
        // to eat the next character typed.
        _swallowText = false;

        if (!_enabled) return;
        Track();

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;   // Alt still reaches the menus

        // A modifier going down is not a keystroke in WordStar's sense: Ctrl
        // pressed again between ^K and B must leave the prefix waiting.
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or
                     Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return;

        var hadPrefix = _keys.Prefix != null;
        var step = _keys.Feed(CharOf(e.Key), ctrl);

        switch (step.Kind)
        {
            case WordStarStepKind.NotMine:
                return;

            case WordStarStepKind.Pending:
                Report(step.Echo);
                break;

            case WordStarStepKind.Cancelled:
            case WordStarStepKind.Unknown:
                Report(step.Kind == WordStarStepKind.Unknown ? $"{step.Echo}: not a WordStar command" : step.Echo);
                break;

            case WordStarStepKind.Command:
                Run(step);
                break;
        }

        // A prefix's second key typed without Ctrl would otherwise arrive
        // again as text. Only a key that makes text arms this: after Esc there
        // is nothing to swallow, and the next character typed must survive.
        if (hadPrefix && !ctrl && char.IsLetterOrDigit(CharOf(e.Key))) _swallowText = true;
        e.Handled = true;
    }

    /// <summary>A key as the keymap knows it: the letter or digit it bears, or a named constant.</summary>
    private static char CharOf(Key key) => key switch
    {
        >= Key.A and <= Key.Z => (char)('A' + (key - Key.A)),
        >= Key.D0 and <= Key.D9 => (char)('0' + (key - Key.D0)),
        >= Key.NumPad0 and <= Key.NumPad9 => (char)('0' + (key - Key.NumPad0)),
        Key.Escape => WordStarKeys.Escape,
        Key.Back => WordStarKeys.Backspace,
        Key.Delete => WordStarKeys.Delete,
        _ => WordStarKeys.Other,
    };

    private void Run(WordStarStep step)
    {
        switch (step.Command)
        {
            case WordStarCommand.LineUp: _editor.Move(CaretMove.LineUp); break;
            case WordStarCommand.LineDown: _editor.Move(CaretMove.LineDown); break;
            case WordStarCommand.CharLeft: _editor.Move(CaretMove.CharLeft); break;
            case WordStarCommand.CharRight: _editor.Move(CaretMove.CharRight); break;
            case WordStarCommand.WordLeft: _editor.Move(CaretMove.WordLeft); break;
            case WordStarCommand.WordRight: _editor.Move(CaretMove.WordRight); break;
            case WordStarCommand.PageUp: _editor.Move(CaretMove.PageUp); break;
            case WordStarCommand.PageDown: _editor.Move(CaretMove.PageDown); break;
            case WordStarCommand.ScrollUp: _editor.ScrollByLines(-1); break;
            case WordStarCommand.ScrollDown: _editor.ScrollByLines(1); break;

            case WordStarCommand.LineStart: _editor.Move(CaretMove.LineStart); break;
            case WordStarCommand.LineEnd: _editor.Move(CaretMove.LineEnd); break;
            case WordStarCommand.ScreenTop: _editor.Move(CaretMove.ScreenTop); break;
            case WordStarCommand.ScreenBottom: _editor.Move(CaretMove.ScreenBottom); break;
            case WordStarCommand.DocumentStart: _editor.Move(CaretMove.DocumentStart); break;
            case WordStarCommand.DocumentEnd: _editor.Move(CaretMove.DocumentEnd); break;

            case WordStarCommand.GoToBlockBegin: GoTo(_blockBegin, "Block begin is not marked"); break;
            case WordStarCommand.GoToBlockEnd: GoTo(_blockEnd, "Block end is not marked"); break;
            case WordStarCommand.GoToMarker: GoTo(_markers[step.Marker], $"Marker {step.Marker} is not set"); break;

            case WordStarCommand.SetMarker:
                _markers[step.Marker] = _editor.CaretIndex;
                Report($"Marker {step.Marker} set");
                break;

            case WordStarCommand.DeleteChar: _editor.DeleteSelectionOr(1); _editor.Strike(TypewriterSound.Backspace); break;
            case WordStarCommand.Backspace: _editor.DeleteSelectionOr(-1); _editor.Strike(TypewriterSound.Backspace); break;
            case WordStarCommand.DeleteWord: DeleteTo(_editor.TargetOf(CaretMove.WordRight)); break;
            case WordStarCommand.DeleteToLineEnd: DeleteTo(_editor.TargetOf(CaretMove.LineEnd)); break;
            case WordStarCommand.DeleteToLineStart: DeleteTo(_editor.TargetOf(CaretMove.LineStart)); break;
            case WordStarCommand.DeleteLine: DeleteLine(); break;

            case WordStarCommand.ToggleInsert:
                _editor.OvertypeMode = !_editor.OvertypeMode;
                Report(_editor.OvertypeMode ? "Insert off" : "Insert on");
                break;

            case WordStarCommand.SplitLine:
            {
                var at = _editor.CaretIndex;
                _editor.SetSelection(at, at);
                _editor.InsertParagraphBreak();
                _editor.SetSelection(at, at);
                break;
            }

            case WordStarCommand.Undo: _editor.PerformUndo(); break;

            case WordStarCommand.Tab:
                if (_editor.CurrentTable != null) _editor.MoveToAdjacentCell(1);
                else _editor.InsertText("\t");
                _editor.Strike(TypewriterSound.Space);
                break;

            case WordStarCommand.Enter: _editor.InsertParagraphBreak(); _editor.Strike(TypewriterSound.Return); break;

            case WordStarCommand.Reform:
                Report("Paragraphs reflow as you type: nothing to reform");
                break;

            case WordStarCommand.BlockBegin: MarkBlock(begin: true); break;
            case WordStarCommand.BlockEnd: MarkBlock(begin: false); break;
            case WordStarCommand.BlockHide:
                _blockHidden = !_blockHidden;
                ShowBlock();
                Report(_blockHidden ? "Block hidden" : "Block shown");
                break;
            case WordStarCommand.BlockCopy: CopyBlock(); break;
            case WordStarCommand.BlockMove: MoveBlock(); break;
            case WordStarCommand.BlockDelete: DeleteBlock(); break;

            case WordStarCommand.SaveAndExit:
                AppCommandRequested?.Invoke(AppCommand.Save);
                AppCommandRequested?.Invoke(AppCommand.Exit);
                break;

            case WordStarCommand.App:
                AppCommandRequested?.Invoke(step.App);
                break;
        }
    }

    // ========================================
    // MOTION AND DELETION
    // ========================================

    private void GoTo(int? offset, string missing)
    {
        if (offset is not { } at) { Report(missing); return; }
        at = Math.Clamp(at, 0, _editor.Document.Length);
        _editor.SetSelection(at, at);
    }

    /// <summary>Deletes from the caret to <paramref name="target"/>, whichever side it is on.</summary>
    private void DeleteTo(int target)
    {
        var caret = _editor.CaretIndex;
        if (target == caret) return;

        _editor.SetSelection(Math.Min(caret, target), Math.Max(caret, target));
        _editor.ReplaceSelection(DocumentFragment.Empty);
    }

    /// <summary>
    /// ^Y: the whole line the caret is on. Where that line ends its paragraph,
    /// the break goes too, so the next line moves up — as it did on a screen of
    /// hard lines.
    /// </summary>
    private void DeleteLine()
    {
        var start = _editor.TargetOf(CaretMove.LineStart);
        var end = _editor.TargetOf(CaretMove.LineEnd);

        var text = _editor.Text;
        if (end < text.Length && text[end] == '\n') end++;
        else if (end == text.Length && start > 0 && text[start - 1] == '\n') start--;   // last line: take the break before

        if (end <= start) return;

        _editor.SetSelection(start, end);
        _editor.ReplaceSelection(DocumentFragment.Empty);
    }

    // ========================================
    // BLOCKS
    // ========================================

    private void MarkBlock(bool begin)
    {
        if (begin) _blockBegin = _editor.CaretIndex;
        else _blockEnd = _editor.CaretIndex;

        _blockHidden = false;
        ShowBlock();
        Report(begin ? "Block begin marked" : "Block end marked");
    }

    private void ClearBlock()
    {
        _blockBegin = _blockEnd = null;
        _blockHidden = false;
        ShowBlock();
    }

    /// <summary>The marked block, when both ends are set and in order.</summary>
    private (int Start, int Length)? Marked() =>
        _blockBegin is { } b && _blockEnd is { } e && e > b ? (b, e - b) : null;

    private void ShowBlock() =>
        _editor.MarkedBlock = _blockHidden ? null : Marked();

    private bool RequireBlock(out int start, out int length)
    {
        (start, length) = Marked() ?? (0, 0);
        if (length > 0 && !_blockHidden) return true;

        Report(_blockHidden ? "The block is hidden (^KH shows it)" : "Mark a block first: ^KB at its start, ^KK at its end");
        return false;
    }

    /// <summary>^KC: a copy of the block at the caret, which then becomes the marked block.</summary>
    private void CopyBlock()
    {
        if (!RequireBlock(out var start, out var length)) return;

        var caret = _editor.CaretIndex;
        var copy = _editor.Document.Extract(start, length);

        _editor.SetSelection(caret, caret);
        _editor.ReplaceSelection(copy);

        _blockBegin = caret;
        _blockEnd = caret + length;
        ShowBlock();
        Report("Block copied");
    }

    /// <summary>
    /// ^KV: the block moves to the caret.
    ///
    /// Done as one replacement over the span from the caret to the far end of
    /// the block, with the block and the text it jumps over swapped round —
    /// so it is a single undo step rather than a delete and an insert, and
    /// offsets elsewhere in the document never move.
    /// </summary>
    private void MoveBlock()
    {
        if (!RequireBlock(out var start, out var length)) return;

        var caret = _editor.CaretIndex;
        var end = start + length;

        if (caret > start && caret < end) { Report("The cursor is inside the block"); return; }
        if (caret == start || caret == end) { Report("The block is already here"); return; }

        var document = _editor.Document;
        var block = document.Extract(start, length);

        int spanStart, spanEnd;
        DocumentFragment between;
        bool blockFirst;

        if (caret < start)
        {
            spanStart = caret; spanEnd = end;
            between = document.Extract(caret, start - caret);
            blockFirst = true;
        }
        else
        {
            spanStart = start; spanEnd = caret;
            between = document.Extract(end, caret - end);
            blockFirst = false;
        }

        var swapped = blockFirst ? Join(block, between) : Join(between, block);

        _editor.SetSelection(spanStart, spanEnd);
        _editor.ReplaceSelection(swapped);

        _blockBegin = blockFirst ? spanStart : spanEnd - length;
        _blockEnd = _blockBegin + length;
        _editor.SetSelection(_blockBegin.Value, _blockBegin.Value);
        ShowBlock();
        Report("Block moved");
    }

    /// <summary>Two fragments as one, joined the way the document itself joins them.</summary>
    private static DocumentFragment Join(DocumentFragment first, DocumentFragment second)
    {
        var scratch = new TextDocument(first.Paragraphs);
        scratch.Replace(scratch.Length, 0, second);
        return scratch.Extract(0, scratch.Length);
    }

    private void DeleteBlock()
    {
        if (!RequireBlock(out var start, out var length)) return;

        _editor.SetSelection(start, start + length);
        _editor.ReplaceSelection(DocumentFragment.Empty);

        ClearBlock();
        Report("Block deleted");
    }

    // ========================================
    // KEEPING OFFSETS WITH THE TEXT
    // ========================================

    /// <summary>
    /// Follows the editor's current document. A new or opened document starts
    /// with no block and no markers: they belonged to the text that was there.
    /// </summary>
    private void Track()
    {
        if (ReferenceEquals(_tracked, _editor.Document)) return;

        if (_tracked != null) _tracked.Changed -= OnChanged;
        _tracked = _editor.Document;
        _tracked.Changed += OnChanged;

        ClearBlock();
        Array.Clear(_markers);
    }

    private void OnChanged(TextChange change)
    {
        if (_blockBegin is { } b) _blockBegin = change.Track(b);
        if (_blockEnd is { } e) _blockEnd = change.Track(e, stickToEnd: true);

        for (var i = 0; i < _markers.Length; i++)
            if (_markers[i] is { } m) _markers[i] = change.Track(m);

        ShowBlock();
    }
}

using System;
using Avalonia.Input;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>
/// Optional emacs keybindings, layered over <see cref="DocumentEditor"/>.
///
/// Attached as a tunnel-phase handler so it sees keys before the editor's own
/// bindings and can claim C-f, C-n and friends. Moved out of MainWindow when
/// the editor changed, because all of it had to be rewritten against the
/// document model anyway.
/// </summary>
public sealed class EmacsKeyHandler
{
    private readonly DocumentEditor _editor;

    private bool _markActive;
    private int _markPos;
    private bool _escPrefix;   // ESC pressed; the next key is a Meta key

    public bool Enabled { get; set; }

    /// <summary>Messages for the status bar ("Mark set", "Quit", ...).</summary>
    public event Action<string>? Status;

    public EmacsKeyHandler(DocumentEditor editor) => _editor = editor;

    private void Report(string message) => Status?.Invoke(message);

    public void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        if (!Enabled) return;

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var text = _editor.Text;
        var caret = _editor.CaretIndex;

        if (_escPrefix)
        {
            _escPrefix = false;
            HandleMeta(e.Key, text, caret);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && !ctrl && !alt)
        {
            _escPrefix = true;
            Report("ESC-");
            e.Handled = true;
            return;
        }

        // With a mark set, plain motion keys extend the region.
        if (_markActive && !ctrl && !alt)
        {
            switch (e.Key)
            {
                case Key.Right: MoveCaret(Math.Min(text.Length, caret + 1)); e.Handled = true; return;
                case Key.Left: MoveCaret(Math.Max(0, caret - 1)); e.Handled = true; return;
                case Key.Down: MoveCaret(NextLinePos(text, caret)); e.Handled = true; return;
                case Key.Up: MoveCaret(PrevLinePos(text, caret)); e.Handled = true; return;
                case Key.Home: MoveCaret(LineStart(text, caret)); e.Handled = true; return;
                case Key.End: MoveCaret(LineEnd(text, caret)); e.Handled = true; return;
            }
        }

        if (ctrl && !alt)
        {
            switch (e.Key)
            {
                case Key.Right: MoveCaret(NextWordPos(text, caret)); e.Handled = true; return;
                case Key.Left: MoveCaret(PrevWordPos(text, caret)); e.Handled = true; return;
            }

            switch (e.Key)
            {
                case Key.A: MoveCaret(LineStart(text, caret)); break;
                case Key.E: MoveCaret(LineEnd(text, caret)); break;
                case Key.F: MoveCaret(Math.Min(text.Length, caret + 1)); break;
                case Key.B: MoveCaret(Math.Max(0, caret - 1)); break;
                case Key.N: MoveCaret(NextLinePos(text, caret)); break;
                case Key.P: MoveCaret(PrevLinePos(text, caret)); break;

                case Key.D:
                    if (caret < text.Length) DeleteRange(caret, 1);
                    ClearMark();
                    break;

                case Key.K:
                    KillLine(text, caret);
                    break;

                case Key.W:
                    KillRegion();
                    break;

                case Key.Y:
                    _ = _editor.PasteAsync();
                    ClearMark();
                    break;

                case Key.Space:
                    _markActive = true;
                    _markPos = caret;
                    _editor.SetSelection(caret, caret);
                    Report("Mark set");
                    break;

                case Key.G:
                    ClearMark();
                    _editor.SetSelection(caret, caret);
                    Report("Quit");
                    break;

                default:
                    return;   // leave everything else to the editor
            }

            e.Handled = true;
            return;
        }

        if (alt)
        {
            HandleMeta(e.Key, text, caret);
            e.Handled = true;
        }
    }

    /// <summary>Meta commands, reached by Alt+key or ESC then key.</summary>
    private void HandleMeta(Key key, string text, int caret)
    {
        switch (key)
        {
            case Key.F:
                MoveCaret(NextWordPos(text, caret));
                break;

            case Key.B:
                MoveCaret(PrevWordPos(text, caret));
                break;

            case Key.D:
            {
                var wordEnd = NextWordPos(text, caret);
                if (wordEnd > caret) DeleteRange(caret, wordEnd - caret);
                ClearMark();
                break;
            }

            case Key.W:
                CopyRegion();
                break;

            default:
                Report($"Unknown: M-{key}");
                break;
        }
    }

    // ========================================
    // REGION / KILLING
    // ========================================

    private void MoveCaret(int newPos)
    {
        if (_markActive) _editor.SetSelection(_markPos, newPos);
        else _editor.SetSelection(newPos, newPos);
    }

    private void ClearMark() => _markActive = false;

    private void DeleteRange(int start, int length)
    {
        _editor.SetSelection(start, start + length);
        _editor.ReplaceSelection(DocumentFragment.Empty);
    }

    /// <summary>C-k: kill to end of line, or swallow the line break when already there.</summary>
    private void KillLine(string text, int caret)
    {
        var lineEnd = LineEnd(text, caret);

        if (lineEnd == caret && caret < text.Length) DeleteRange(caret, 1);
        else if (lineEnd > caret) DeleteRange(caret, lineEnd - caret);

        ClearMark();
    }

    /// <summary>The region, from the mark to the caret, or the live selection.</summary>
    private (int Start, int Length) Region()
    {
        var (start, length) = _editor.Selection;
        if (length > 0) return (start, length);

        if (!_markActive) return (0, 0);

        var from = Math.Min(_markPos, _editor.CaretIndex);
        var to = Math.Max(_markPos, _editor.CaretIndex);
        return (from, to - from);
    }

    private void CopyRegion()
    {
        var (start, length) = Region();
        if (length == 0) { Report("No region to copy"); ClearMark(); return; }

        _editor.SetSelection(start, start + length);
        _ = _editor.CopyAsync();
        Report($"Copied {length} chars");
        ClearMark();
    }

    private void KillRegion()
    {
        var (start, length) = Region();
        if (length == 0) { Report("No region to kill"); ClearMark(); return; }

        _editor.SetSelection(start, start + length);
        _ = _editor.CutAsync();
        Report($"Killed {length} chars");
        ClearMark();
    }

    // ========================================
    // TEXT POSITIONS (pure helpers over the plain text)
    // ========================================

    internal static int LineStart(string text, int pos)
    {
        if (pos <= 0) return 0;
        var idx = text.LastIndexOf('\n', Math.Min(pos - 1, text.Length - 1));
        return idx < 0 ? 0 : idx + 1;
    }

    internal static int LineEnd(string text, int pos)
    {
        for (var i = pos; i < text.Length; i++)
            if (text[i] == '\n') return i;
        return text.Length;
    }

    internal static int NextLinePos(string text, int pos)
    {
        var lineStart = LineStart(text, pos);
        var column = pos - lineStart;
        var lineEnd = LineEnd(text, pos);

        if (lineEnd >= text.Length) return text.Length;

        var nextStart = lineEnd + 1;
        var nextEnd = LineEnd(text, nextStart);
        return Math.Min(nextStart + column, nextEnd);
    }

    internal static int PrevLinePos(string text, int pos)
    {
        var lineStart = LineStart(text, pos);
        var column = pos - lineStart;
        if (lineStart <= 0) return 0;

        var prevEnd = lineStart - 1;
        var prevStart = LineStart(text, prevEnd);
        return Math.Min(prevStart + column, prevEnd);
    }

    internal static int NextWordPos(string text, int pos)
    {
        if (pos >= text.Length) return text.Length;
        while (pos < text.Length && !char.IsWhiteSpace(text[pos])) pos++;
        while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++;
        return pos;
    }

    internal static int PrevWordPos(string text, int pos)
    {
        if (pos <= 0) return 0;
        pos--;
        while (pos > 0 && char.IsWhiteSpace(text[pos])) pos--;
        while (pos > 0 && !char.IsWhiteSpace(text[pos - 1])) pos--;
        return pos;
    }
}

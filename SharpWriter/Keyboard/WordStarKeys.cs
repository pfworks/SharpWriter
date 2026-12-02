using System.Collections.Generic;

namespace SharpWriter.Keyboard;

/// <summary>Everything a WordStar keystroke can ask for.</summary>
public enum WordStarCommand
{
    None,

    // The cursor diamond and its neighbours
    LineUp, LineDown, CharLeft, CharRight,
    WordLeft, WordRight,
    PageUp, PageDown,
    ScrollUp, ScrollDown,

    // ^Q: the "quick" versions — to the far end of something
    LineStart, LineEnd, ScreenTop, ScreenBottom, DocumentStart, DocumentEnd,
    GoToBlockBegin, GoToBlockEnd, GoToMarker,

    // Deleting
    DeleteChar, Backspace, DeleteWord, DeleteLine, DeleteToLineEnd, DeleteToLineStart,

    // Editing
    ToggleInsert, SplitLine, Undo, Tab, Enter, Reform,

    // ^K: blocks and files
    BlockBegin, BlockEnd, BlockCopy, BlockMove, BlockDelete, BlockHide, SetMarker,
    SaveAndExit,

    // Anything the window does rather than the editor: saving, finding, printing,
    // formatting through the same path as the toolbar.
    App,
}

/// <summary>What one keystroke did.</summary>
public enum WordStarStepKind
{
    /// <summary>Not a WordStar key: let the editor have it.</summary>
    NotMine,

    /// <summary>A prefix (^K, ^Q, ^O, ^P) is waiting for its second key.</summary>
    Pending,

    /// <summary>A complete command.</summary>
    Command,

    /// <summary>A prefix followed by a key it does not know; swallowed and reported.</summary>
    Unknown,

    /// <summary>Esc after a prefix: nothing happens.</summary>
    Cancelled,
}

public readonly record struct WordStarStep(
    WordStarStepKind Kind,
    WordStarCommand Command = WordStarCommand.None,
    AppCommand App = AppCommand.None,
    int Marker = -1,
    string Echo = "");

/// <summary>
/// WordStar's keys, as a state machine: feed it keystrokes, get commands.
///
/// Everything is a control key — WordStar predates the arrow keys it was
/// designed to do without, so the left hand never leaves home row. ^E/^S/^D/^X
/// are the cursor diamond, with words, pages and scrolling on the keys around
/// it. ^K, ^Q, ^O and ^P are prefixes; their second key is accepted with or
/// without Ctrl held, as the original accepted ^KB and ^K^B alike.
///
/// Keys arrive as characters — a letter or digit, or one of the constants
/// below — rather than as a UI toolkit's key codes, so the whole map is
/// testable without a UI. <see cref="WordStarKeyHandler"/> does the translating.
/// </summary>
public sealed class WordStarKeys
{
    public const char Escape = '\x1b';
    public const char Backspace = '\b';
    public const char Delete = '\x7f';

    /// <summary>Any key with no character of its own: an arrow, a function key.</summary>
    public const char Other = '\0';

    private char? _prefix;

    /// <summary>The prefix awaiting its second key, if any.</summary>
    public char? Prefix => _prefix;

    public void Reset() => _prefix = null;

    private static readonly Dictionary<char, WordStarCommand> Singles = new()
    {
        ['E'] = WordStarCommand.LineUp,
        ['X'] = WordStarCommand.LineDown,
        ['S'] = WordStarCommand.CharLeft,
        ['D'] = WordStarCommand.CharRight,
        ['A'] = WordStarCommand.WordLeft,
        ['F'] = WordStarCommand.WordRight,
        ['R'] = WordStarCommand.PageUp,
        ['C'] = WordStarCommand.PageDown,
        ['W'] = WordStarCommand.ScrollUp,
        ['Z'] = WordStarCommand.ScrollDown,
        ['G'] = WordStarCommand.DeleteChar,
        ['H'] = WordStarCommand.Backspace,
        ['T'] = WordStarCommand.DeleteWord,
        ['Y'] = WordStarCommand.DeleteLine,
        ['V'] = WordStarCommand.ToggleInsert,
        ['N'] = WordStarCommand.SplitLine,
        ['U'] = WordStarCommand.Undo,
        ['I'] = WordStarCommand.Tab,
        ['M'] = WordStarCommand.Enter,
        ['B'] = WordStarCommand.Reform,
    };

    private static readonly Dictionary<char, AppCommand> SingleApps = new()
    {
        ['L'] = AppCommand.FindNext,
        ['J'] = AppCommand.Help,
    };

    private static readonly Dictionary<(char, char), WordStarCommand> Pairs = new()
    {
        [('Q', 'S')] = WordStarCommand.LineStart,
        [('Q', 'D')] = WordStarCommand.LineEnd,
        [('Q', 'E')] = WordStarCommand.ScreenTop,
        [('Q', 'X')] = WordStarCommand.ScreenBottom,
        [('Q', 'R')] = WordStarCommand.DocumentStart,
        [('Q', 'C')] = WordStarCommand.DocumentEnd,
        [('Q', 'B')] = WordStarCommand.GoToBlockBegin,
        [('Q', 'K')] = WordStarCommand.GoToBlockEnd,
        [('Q', 'Y')] = WordStarCommand.DeleteToLineEnd,
        [('Q', Backspace)] = WordStarCommand.DeleteToLineStart,
        [('Q', Delete)] = WordStarCommand.DeleteToLineStart,
        [('Q', 'H')] = WordStarCommand.DeleteToLineStart,

        [('K', 'B')] = WordStarCommand.BlockBegin,
        [('K', 'K')] = WordStarCommand.BlockEnd,
        [('K', 'C')] = WordStarCommand.BlockCopy,
        [('K', 'V')] = WordStarCommand.BlockMove,
        [('K', 'Y')] = WordStarCommand.BlockDelete,
        [('K', 'H')] = WordStarCommand.BlockHide,
        [('K', 'X')] = WordStarCommand.SaveAndExit,
    };

    private static readonly Dictionary<(char, char), AppCommand> PairApps = new()
    {
        [('Q', 'F')] = AppCommand.Find,
        [('Q', 'A')] = AppCommand.Replace,

        [('K', 'S')] = AppCommand.Save,
        [('K', 'D')] = AppCommand.Save,
        [('K', 'Q')] = AppCommand.Exit,
        [('K', 'P')] = AppCommand.Print,

        [('O', 'C')] = AppCommand.AlignCenter,
        [('O', 'J')] = AppCommand.ToggleJustify,

        [('P', 'B')] = AppCommand.Bold,
        [('P', 'S')] = AppCommand.Underline,
        [('P', 'Y')] = AppCommand.Italic,
        [('P', 'X')] = AppCommand.Strikethrough,
    };

    /// <summary>
    /// Every binding, as the help screen lists it: the keys as WordStar wrote
    /// them, and what they do. Aliases (^Q^H and ^Q Del for ^Q Backspace) are
    /// left out, so each line is a distinct command.
    /// </summary>
    public static IEnumerable<(string Keys, string What)> Reference()
    {
        foreach (var (key, command) in Singles) yield return ($"^{key}", Describe(command));
        foreach (var (key, command) in SingleApps) yield return ($"^{key}", Describe(command));
        foreach (var ((prefix, key), command) in Pairs)
            if (key is not (Delete or 'H')) yield return ($"^{prefix}{Name(key)}", Describe(command));
        foreach (var ((prefix, key), command) in PairApps) yield return ($"^{prefix}{Name(key)}", Describe(command));
        yield return ("^K0-9", "Set place marker");
        yield return ("^Q0-9", "Go to place marker");
    }

    private static string Name(char key) => key switch
    {
        Backspace => " Bksp",
        Delete => " Del",
        Escape => " Esc",
        Other => " ?",
        _ => key.ToString(),
    };

    private static string Describe(object command) => command switch
    {
        WordStarCommand.Reform => "Reform paragraph (always reflowed)",
        WordStarCommand.SplitLine => "Split line, cursor stays",
        WordStarCommand.SaveAndExit => "Save and exit",
        WordStarCommand.BlockHide => "Hide / show block",
        AppCommand.Save => "Save",
        AppCommand.FindNext => "Find again",
        AppCommand.ToggleJustify => "Justify on / off",
        _ => System.Text.RegularExpressions.Regex.Replace(command.ToString()!, "(?<=[a-z])(?=[A-Z])", " "),
    };

    /// <summary>
    /// Feeds one keystroke: a letter or digit (either case), or one of the
    /// constants above. Pure modifier keys must not be fed at all — they are
    /// not keystrokes in WordStar's sense.
    /// </summary>
    public WordStarStep Feed(char key, bool ctrl)
    {
        key = char.ToUpperInvariant(key);

        if (_prefix is not { } prefix)
        {
            if (!ctrl) return new(WordStarStepKind.NotMine);

            if (key is 'K' or 'Q' or 'O' or 'P')
            {
                _prefix = key;
                return new(WordStarStepKind.Pending, Echo: $"^{key}");
            }

            if (Singles.TryGetValue(key, out var single))
                return new(WordStarStepKind.Command, single, Echo: $"^{key}");

            if (SingleApps.TryGetValue(key, out var singleApp))
                return new(WordStarStepKind.Command, WordStarCommand.App, singleApp, Echo: $"^{key}");

            return new(WordStarStepKind.NotMine);
        }

        _prefix = null;

        if (key == Escape) return new(WordStarStepKind.Cancelled, Echo: $"^{prefix} cancelled");

        var echo = $"^{prefix}{Name(key)}";

        if (key is >= '0' and <= '9' && prefix is 'K' or 'Q')
        {
            return new(WordStarStepKind.Command,
                prefix == 'K' ? WordStarCommand.SetMarker : WordStarCommand.GoToMarker,
                Marker: key - '0', Echo: echo);
        }

        if (Pairs.TryGetValue((prefix, key), out var pair))
            return new(WordStarStepKind.Command, pair, Echo: echo);

        if (PairApps.TryGetValue((prefix, key), out var pairApp))
            return new(WordStarStepKind.Command, WordStarCommand.App, pairApp, Echo: echo);

        return new(WordStarStepKind.Unknown, Echo: echo);
    }
}

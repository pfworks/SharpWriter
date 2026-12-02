namespace SharpWriter.Model;

/// <summary>
/// Character-level formatting for a <see cref="Run"/>.
///
/// Colours are hex strings rather than Avalonia brushes so the whole model
/// stays UI-free and serialisable. An empty <see cref="Foreground"/> means
/// "use the theme's editor colour", which is what keeps existing text
/// recolouring correctly when the user switches to a phosphor theme.
/// </summary>
public sealed record CharacterFormat
{
    public static readonly CharacterFormat Default = new();

    public string FontFamily { get; init; } = "Consolas";
    public double FontSize { get; init; } = 14;
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strikethrough { get; init; }

    /// <summary>Hex colour, or "" to follow the theme.</summary>
    public string Foreground { get; init; } = "";

    /// <summary>Hex highlight colour, or null for none.</summary>
    public string? Highlight { get; init; }

    /// <summary>
    /// A tracked change this text is part of: inserted, or deleted (still in the
    /// document, so offsets still index <c>GetText()</c>, until the deletion is
    /// accepted). Null for text that is not a change.
    /// </summary>
    public Revision? Revision { get; init; }

    /// <summary>
    /// The comments this text is under, as their ids separated by spaces, in
    /// order ("3 7"); null for none. A string, so formats compare by value and
    /// runs under the same comments still merge.
    /// </summary>
    public string? Comments { get; init; }

    /// <summary>
    /// The bookmarks this character is in (Phase 63), as tokens separated by
    /// spaces: a name for a bookmark around text, "&gt;name" for one at a
    /// point just before the character. Null for none. On a paragraph's mark
    /// (<see cref="ParagraphFormat.MarkFormat"/>) too, so a bookmark can cross
    /// paragraphs or stand at a paragraph's end (<see cref="Bookmarks"/>).
    /// </summary>
    public string? Bookmarks { get; init; }

    /// <summary>
    /// The address this text links to ("https://…", "mailto:…"), or null for
    /// none. Neighbouring text with the same address is one link. The editor
    /// shows a link underlined, in the link colour unless it has its own.
    /// </summary>
    public string? Link { get; init; }

    /// <summary>Raised or lowered, small, as superscript and subscript are; or on the line.</summary>
    public VerticalPosition Position { get; init; }

    /// <summary>Lower-case letters shown as small capitals. The text itself keeps its case.</summary>
    public bool SmallCaps { get; init; }

    /// <summary>Every letter shown as a capital. The text itself keeps its case, so turning it off gives it back.</summary>
    public bool AllCaps { get; init; }

    /// <summary>How an underline is drawn, when <see cref="Underline"/> is on.</summary>
    public UnderlineStyle UnderlineStyle { get; init; }

    /// <summary>Hex colour of the underline, or "" for the text's own.</summary>
    public string UnderlineColour { get; init; } = "";

    /// <summary>
    /// Hidden text, as Word's: kept in the document and its files, but taking
    /// no room, and never printed. With formatting marks shown, it shows,
    /// underlined with dots.
    /// </summary>
    public bool Hidden { get; init; }

    public CharacterFormat WithBold(bool on) => this with { Bold = on };
    public CharacterFormat WithItalic(bool on) => this with { Italic = on };
    public CharacterFormat WithUnderline(bool on) => this with { Underline = on };
    public CharacterFormat WithStrikethrough(bool on) => this with { Strikethrough = on };

    /// <summary>Superscript on, or back on the line; subscript the same. Turning one on turns the other off.</summary>
    public CharacterFormat WithPosition(VerticalPosition position, bool on) =>
        this with { Position = on ? position : Position == position ? VerticalPosition.Normal : Position };

    /// <summary>The share of the text's size superscript and subscript are drawn at.</summary>
    public const double ScriptSizeShare = 0.65;

    /// <summary>How far superscript's baseline is raised, and subscript's lowered, as shares of the text's own size.</summary>
    public const double SuperscriptRaise = 0.33, SubscriptDrop = 0.14;

    /// <summary>The share of the text's size small capitals are drawn at.</summary>
    public const double SmallCapsShare = 0.8;

    /// <summary>
    /// A letter as it is shown: a capital under all caps, and under small caps
    /// a lower-case letter's capital (whether it is small is <see cref="IsSmallCap"/>).
    /// Always one character for one, so every offset still has its character.
    /// </summary>
    public char Shown(char c) => AllCaps || SmallCaps ? char.ToUpperInvariant(c) : c;

    /// <summary>Whether a character is drawn as a small capital: a lower-case letter under small caps, but not under all caps.</summary>
    public bool IsSmallCap(char c) => SmallCaps && !AllCaps && char.IsLower(c) && char.ToUpperInvariant(c) != c;

    /// <summary>Text as it is shown, character for character (<see cref="Shown(char)"/>).</summary>
    public string Shown(string text)
    {
        if (!AllCaps && !SmallCaps) return text;
        return string.Create(text.Length, (text, this), static (span, state) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = state.Item2.Shown(state.text[i]);
        });
    }
}

/// <summary>Where text sits against the line.</summary>
public enum VerticalPosition
{
    Normal,
    Superscript,
    Subscript,
}

/// <summary>How an underline is drawn. Word's names, and the ones every format has a word for.</summary>
public enum UnderlineStyle
{
    Single,
    Double,
    Thick,
    Dotted,
    Dashed,
    Wavy,

    /// <summary>Under the words only, not the spaces between them.</summary>
    Words,
}

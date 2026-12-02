using System;
using System.Globalization;
using System.Text;

namespace SharpWriter.Model;

/// <summary>Format ▸ Text ▸ Change Case, as Word has it.</summary>
public enum CaseChange
{
    /// <summary>The first letter of each sentence a capital, the rest as they are.</summary>
    Sentence,
    Lower,
    Upper,

    /// <summary>The first letter of each word a capital, the rest lower.</summary>
    Title,

    /// <summary>Every letter the other case.</summary>
    Toggle,
}

/// <summary>
/// Character formatting that is more than a switch: the Font dialog's changes
/// to a selection, and changing the case of text. UI-free, so it is tested.
/// </summary>
public static class Lettering
{
    /// <summary>
    /// What the Font dialog's choice makes of a run's format: each setting the
    /// user changed from what the dialog showed (<paramref name="shown"/>, the
    /// format at the start of the selection) is set, and every other is the
    /// run's own. So a selection of a bold word and a plain one, made italic,
    /// keeps the one bold and the other plain.
    /// </summary>
    public static CharacterFormat Apply(CharacterFormat run, CharacterFormat shown, CharacterFormat chosen) => run with
    {
        FontFamily = chosen.FontFamily != shown.FontFamily ? chosen.FontFamily : run.FontFamily,
        FontSize = Math.Abs(chosen.FontSize - shown.FontSize) >= 0.01 ? chosen.FontSize : run.FontSize,
        Bold = chosen.Bold != shown.Bold ? chosen.Bold : run.Bold,
        Italic = chosen.Italic != shown.Italic ? chosen.Italic : run.Italic,
        Underline = chosen.Underline != shown.Underline ? chosen.Underline : run.Underline,
        UnderlineStyle = chosen.UnderlineStyle != shown.UnderlineStyle ? chosen.UnderlineStyle : run.UnderlineStyle,
        UnderlineColour = chosen.UnderlineColour != shown.UnderlineColour ? chosen.UnderlineColour : run.UnderlineColour,
        Strikethrough = chosen.Strikethrough != shown.Strikethrough ? chosen.Strikethrough : run.Strikethrough,
        Foreground = chosen.Foreground != shown.Foreground ? chosen.Foreground : run.Foreground,
        Position = chosen.Position != shown.Position ? chosen.Position : run.Position,
        SmallCaps = chosen.SmallCaps != shown.SmallCaps ? chosen.SmallCaps : run.SmallCaps,
        AllCaps = chosen.AllCaps != shown.AllCaps ? chosen.AllCaps : run.AllCaps,
        Hidden = chosen.Hidden != shown.Hidden ? chosen.Hidden : run.Hidden,
    };

    /// <summary>
    /// Text in another case, one character for one: a letter whose other case
    /// is more than one character ("ß" upper-cased) stays as it is, so every
    /// offset still has its character, and pictures, breaks and the rest are
    /// never touched. <paramref name="before"/> is the text just before, for
    /// sentence case to know whether the text starts a sentence.
    /// </summary>
    public static string ChangeCase(string text, CaseChange change, string before = "")
    {
        var culture = CultureInfo.CurrentCulture;
        var sb = new StringBuilder(text.Length);

        // Sentence case: a sentence starts at the beginning, after a paragraph,
        // and after . ! or ? with a space; title case: at each word.
        var startOfSentence = StartsSentence(before);
        var startOfWord = before.Length == 0 || !char.IsLetterOrDigit(before[^1]) && before[^1] != '\'' && before[^1] != '’';

        foreach (var c in text)
        {
            var changed = change switch
            {
                CaseChange.Lower => Lower(c, culture),
                CaseChange.Upper => Upper(c, culture),
                CaseChange.Toggle => char.IsUpper(c) ? Lower(c, culture) : char.IsLower(c) ? Upper(c, culture) : c,
                CaseChange.Title => char.IsLetter(c) ? startOfWord ? Upper(c, culture) : Lower(c, culture) : c,
                _ => char.IsLetter(c) && startOfSentence ? Upper(c, culture) : c,
            };
            sb.Append(changed);

            if (char.IsLetterOrDigit(c)) startOfSentence = false;
            else if (c is '.' or '!' or '?' or '\n' or TextDocument.LineBreak) startOfSentence = true;
            else if (!char.IsWhiteSpace(c) && c is not ('"' or '\'' or '“' or '‘' or '(' or '[' or '’' or '”' or ')' or ']'))
                startOfSentence = false;

            // An apostrophe inside a word ("don't", "o'clock") does not start one.
            startOfWord = !char.IsLetterOrDigit(c) && c != '\'' && c != '’';
        }
        return sb.ToString();
    }

    private static bool StartsSentence(string before)
    {
        for (var i = before.Length - 1; i >= 0; i--)
        {
            var c = before[i];
            if (char.IsWhiteSpace(c) && c != '\n' && c != TextDocument.LineBreak) continue;
            if (c is '"' or '\'' or '“' or '‘' or '(' or '[' or '’' or '”' or ')' or ']') continue;
            return c is '.' or '!' or '?' or '\n' or TextDocument.LineBreak;
        }
        return true;
    }

    private static char Upper(char c, CultureInfo culture) =>
        char.ToUpper(c, culture).ToString().Length == 1 ? char.ToUpper(c, culture) : c;

    private static char Lower(char c, CultureInfo culture) => char.ToLower(c, culture);

    /// <summary>What each change is called, on the menu and in the status bar.</summary>
    public static string Name(CaseChange change) => change switch
    {
        CaseChange.Sentence => "Sentence case.",
        CaseChange.Lower => "lowercase",
        CaseChange.Upper => "UPPERCASE",
        CaseChange.Title => "Capitalize Each Word",
        _ => "tOGGLE cASE",
    };
}

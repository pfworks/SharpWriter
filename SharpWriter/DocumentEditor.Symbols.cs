using SharpWriter.Model;

namespace SharpWriter;

// Symbols: the symbol picker's Insert, and Word's Alt+X. Both go through
// ReplaceSelection like typing, so they are undoable and tracked.
public partial class DocumentEditor
{
    /// <summary>
    /// Inserts a symbol at the caret (over the selection), in the caret's
    /// lettering, or in another font when one is named and differs: the font
    /// the picker showed it in, which may be the only one that has it.
    /// </summary>
    public void InsertSymbol(string symbol, string? fontFamily = null)
    {
        if (symbol.Length == 0) return;
        var format = _pendingFormat ?? _document.CharacterFormatAt(Selection.Start);
        if (fontFamily != null && fontFamily != format.FontFamily) format = format with { FontFamily = fontFamily };
        ReplaceSelection(DocumentFragment.FromText(symbol, format, _document.ParagraphFormatAt(Selection.Start)));
    }

    /// <summary>
    /// Alt+X: the hex code before the caret becomes its character, or the
    /// character before it its code (see <see cref="AltX"/>). The result is
    /// left before the caret, as Word does. False when there was nothing to convert.
    /// </summary>
    public bool ConvertCode()
    {
        var (start, length) = Selection;
        if (AltX.Convert(Text, start, length) is not { } change) return false;
        SetSelection(change.Start, change.Start + change.Length);
        InsertSymbol(change.Replacement);
        return true;
    }
}

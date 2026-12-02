using System;
using SharpWriter.Model;

namespace SharpWriter;

// Insert ▸ Date and Time (Phase 52), as Word's: the date as text, or as a
// field that shows the date whenever it is laid out.
public partial class DocumentEditor
{
    /// <summary>
    /// Puts a date at the caret, over any selection, as one undo step: a field
    /// (Word's "Update automatically"), or the date as it is now, as plain text
    /// in the caret's formatting.
    /// </summary>
    public void InsertDate(DateFieldContent field, bool asField)
    {
        var format = Hyperlinks.ForTyping(_document, Selection.Start, _pendingFormat ?? _document.CharacterFormatAt(Selection.Start));
        if (!asField)
        {
            ReplaceSelection(DocumentFragment.FromText(DateFields.Shown(field, _document.Properties), format));
            return;
        }
        ReplaceSelection(new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForDateField(field, format) }, _document.ParagraphFormatAt(Selection.Start)),
        }));
    }

    /// <summary>What a date field would show here now: for the dialog's list and the status bar.</summary>
    public string DateShown(DateFieldContent field) => DateFields.Shown(field, _document.Properties);

    /// <summary>Lays out every date field again, with the clock as it is now (Word's F9 on them).</summary>
    public void UpdateDateFields()
    {
        _datesUpdated++;
        InvalidateLayoutCache();
    }

    /// <summary>Counts Update Fields, so no line laid out before it is kept.</summary>
    private int _datesUpdated;

    // ---- table formulas (Phase 61.3) ----

    /// <summary>The caret's cell, as a formula there would see its table: for the dialog's guess.</summary>
    public TableFormulas.Grid FormulaGrid() => TableFormulas.GridFor(_document.Paragraphs, CaretParagraph);

    /// <summary>
    /// Table ▸ Formula: Word's = field at the caret, over any selection, its
    /// result worked out from the table now, one undo step. The formula is
    /// without its "=", which the field adds.
    /// </summary>
    public void InsertFormula(string formula, string picture)
    {
        var expression = formula.Trim().TrimStart('=').Trim();
        var result = TableFormulas.Evaluate(expression, picture, FormulaGrid());
        var format = Hyperlinks.ForTyping(_document, Selection.Start, _pendingFormat ?? _document.CharacterFormatAt(Selection.Start));
        ReplaceSelection(new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForDateField(new DateFieldContent(DateFieldKind.Formula, picture, expression, result), format) },
                          _document.ParagraphFormatAt(Selection.Start)),
        }));
    }

    /// <summary>
    /// Table ▸ Update Formulas, as Word's F9 on them: every formula worked out
    /// again from its table as it is now, one undo step. False when none changed.
    /// </summary>
    public bool UpdateFormulas()
    {
        if (TableFormulas.UpdateAll(_document.Paragraphs) is not { } updated) return false;
        var (anchor, caret) = (_anchorIndex, _caretIndex);
        RestyleDocument(updated, new DocumentState(_document.Styles, _document.Adventure, _document.Comments, _document.FinalSection));
        SetSelection(Math.Min(anchor, _document.Length), Math.Min(caret, _document.Length));
        return true;
    }
}

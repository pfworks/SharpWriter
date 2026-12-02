using System;
using System.Linq;
using SharpWriter.Model;

namespace SharpWriter;

// Sorting (Phase 49), as Word's Table ▸ Sort: the rows of the table the caret
// is in, or the selected paragraphs, by up to three keys. One undo step.
public partial class DocumentEditor
{
    /// <summary>Why a sort cannot be done here, or null when it can.</summary>
    public string? SortProblem()
    {
        if (CurrentTable is { } table)
            return table.Cells().Any(c => c.RowSpan > 1) ? "A table with cells merged down its rows cannot be sorted" : null;
        var (first, last) = SelectedParagraphs();
        if (Enumerable.Range(first, last - first + 1).Any(i => _document.Paragraphs[i].Format.InTable)) return "Select whole paragraphs, or put the caret in a table, to sort";
        return last > first ? null : "Select the paragraphs to sort, or put the caret in a table";
    }

    /// <summary>Whether the sort would be of a table's rows.</summary>
    public bool SortsTable => CurrentTable != null;

    /// <summary>
    /// Sorts the table's rows, or the selected paragraphs, whole. True when
    /// it did. A table keeps its header rows (or, with the option, its
    /// first row) at the top.
    /// </summary>
    public bool Sort(SortOptions options)
    {
        if (SortProblem() != null) return false;
        if (CurrentTable is { } table)
        {
            var header = options.HeaderRow ? Math.Max(1, table.Format.HeaderRows) : table.Format.HeaderRows;
            if (TableOperations.SortRows(table, _document.Paragraphs, options, header) is not { } sorted) return false;
            ReshapeTable(_ => sorted);
            return true;
        }

        var (first, last) = SelectedParagraphs();
        var paragraphs = _document.Paragraphs.Skip(first).Take(last - first + 1).ToList();
        var reordered = Sorting.SortParagraphs(paragraphs, options);
        var start = _document.StartOfParagraph(first);
        var end = _document.StartOfParagraph(last) + _document.Paragraphs[last].Length;
        SetSelection(start, end);
        // Authoritative: each paragraph keeps its own format, the first's included.
        ReplaceSelection(new DocumentFragment(reordered).AsAuthoritative());
        SetSelection(start, _document.StartOfParagraph(last) + _document.Paragraphs[last].Length);
        return true;
    }
}

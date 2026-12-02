using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SharpWriter.Model;

/// <summary>How a sort key compares: as words, as the first number in them, or as a date.</summary>
public enum SortType
{
    Text,
    Number,
    Date,
}

/// <summary>One sort key, as Word's Sort dialog's "Sort by" and "Then by": which field (a table's column, a paragraph's field), how, and which way.</summary>
public sealed record SortKey(int Field = 0, SortType Type = SortType.Text, bool Descending = false);

/// <summary>
/// A sort (Phase 49), as Word's: up to three keys, capitals told apart or not,
/// a paragraph's fields apart by tabs, commas or another character, and a
/// header row left where it is.
/// </summary>
public sealed record SortOptions
{
    public IReadOnlyList<SortKey> Keys { get; init; } = new[] { new SortKey() };
    public bool CaseSensitive { get; init; }
    /// <summary>What divides a paragraph's fields: a tab, a comma, or another character.</summary>
    public char Separator { get; init; } = '\t';
    /// <summary>The first row (or paragraph) is a header, and stays first.</summary>
    public bool HeaderRow { get; init; }
}

public static class Sorting
{
    private static readonly Regex Number = new(@"[-−]?\d[\d,]*(\.\d+)?|[-−]?\.\d+", RegexOptions.CultureInvariant);

    /// <summary>The first number in a text, thousands commas and all, as Word's number sort reads it; null for none.</summary>
    public static double? NumberOf(string text)
    {
        var match = Number.Match(text);
        if (!match.Success) return null;
        var digits = match.Value.Replace(",", "").Replace('−', '-');
        return double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    /// <summary>A text as a date, in the reader's own way of writing them or the invariant one; null for none.</summary>
    public static DateTime? DateOf(string text)
    {
        var trimmed = text.Trim();
        if (DateTime.TryParse(trimmed, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var date)) return date;
        if (DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date)) return date;
        return null;
    }

    /// <summary>
    /// Two fields by one key, ascending: words in the culture's order,
    /// capitals ignored unless told; a field with no number (or date) before
    /// those with one, as Word puts them.
    /// </summary>
    public static int Compare(string a, string b, SortType type, bool caseSensitive)
    {
        switch (type)
        {
            case SortType.Number:
                var (na, nb) = (NumberOf(a), NumberOf(b));
                if (na == null || nb == null) return (na == null ? 0 : 1) - (nb == null ? 0 : 1);
                return na.Value.CompareTo(nb.Value);
            case SortType.Date:
                var (da, db) = (DateOf(a), DateOf(b));
                if (da == null || db == null) return (da == null ? 0 : 1) - (db == null ? 0 : 1);
                return da.Value.CompareTo(db.Value);
            default:
                var compare = CultureInfo.CurrentCulture.CompareInfo;
                var result = compare.Compare(a.Trim(), b.Trim(), caseSensitive ? CompareOptions.None : CompareOptions.IgnoreCase);
                return result;
        }
    }

    /// <summary>The order the rows go in: each a list of fields, compared key by key; ties keep their order.</summary>
    public static IReadOnlyList<int> Order(IReadOnlyList<IReadOnlyList<string>> rows, SortOptions options)
    {
        string Field(int row, int field) => field >= 0 && field < rows[row].Count ? rows[row][field] : "";
        var order = Enumerable.Range(0, rows.Count).ToList();
        // Stable: OrderBy keeps ties as they came.
        return order.OrderBy(i => i, Comparer<int>.Create((x, y) =>
        {
            foreach (var key in options.Keys)
            {
                var c = Compare(Field(x, key.Field), Field(y, key.Field), key.Type, options.CaseSensitive);
                if (c != 0) return key.Descending ? -c : c;
            }
            return 0;
        })).ToList();
    }

    /// <summary>
    /// A paragraph's fields, as the Sort dialog numbers them: 0 the whole
    /// paragraph (Word's "Paragraphs"), then its text apart at the separator, 1 on.
    /// </summary>
    public static IReadOnlyList<string> FieldsOf(Paragraph paragraph, char separator)
    {
        var text = paragraph.Text.Replace(Run.ObjectReplacementText, "");
        return new[] { text }.Concat(text.Split(separator)).ToList();
    }

    /// <summary>Paragraphs sorted, whole, formats and all; a header paragraph stays first.</summary>
    public static IReadOnlyList<Paragraph> SortParagraphs(IReadOnlyList<Paragraph> paragraphs, SortOptions options)
    {
        var head = options.HeaderRow && paragraphs.Count > 0 ? 1 : 0;
        var rest = paragraphs.Skip(head).ToList();
        var order = Order(rest.Select(p => FieldsOf(p, options.Separator)).ToList(), options);
        return paragraphs.Take(head).Concat(order.Select(i => rest[i])).ToList();
    }
}

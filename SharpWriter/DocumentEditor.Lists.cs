using System;
using System.Collections.Generic;
using System.Linq;
using SharpWriter.Model;

namespace SharpWriter;

// Multilevel lists (Phase 46). A list is the paragraphs naming one list
// definition by its id: each list a definition of its own in the sheet, so
// two lists of one scheme count apart, as Word's do. Applying a scheme apart
// from any list makes a new one; right after a list of the same scheme it
// joins it; on a list, it changes that list's scheme.
public partial class DocumentEditor
{
    /// <summary>The paragraphs the selection touches, first and last.</summary>
    private (int First, int Last) SelectedParagraphs()
    {
        var (start, length) = Selection;
        var first = _document.Locate(start).Index;
        var last = _document.Locate(Math.Max(start, start + length - (length > 0 ? 1 : 0))).Index;
        return (first, Math.Max(first, last));
    }

    /// <summary>The definition a paragraph is an item of, or null (not a list, or a plain one).</summary>
    private ListDefinition? DefinitionOf(Paragraph paragraph) =>
        paragraph.Format.IsList ? _document.Styles.List(paragraph.Format.ListId) : null;

    /// <summary>A definition as a new list: the same levels under an id no list in the sheet has.</summary>
    private static ListDefinition NewList(StyleSheet sheet, ListDefinition scheme)
    {
        var root = scheme.Id.Split('~')[0];
        var n = 1;
        while (sheet.List($"{root}~{n}") != null) n++;
        return scheme with { Id = $"{root}~{n}" };
    }

    /// <summary>
    /// Format ▸ Multilevel List: the scheme for the selection. With the caret
    /// on a list, that whole list takes it; otherwise the selected paragraphs
    /// become a list of it, joining the list just before them when it is of
    /// the same scheme, else a new one. One undo step.
    /// </summary>
    public void ApplyListDefinition(ListDefinition scheme)
    {
        var (first, last) = SelectedParagraphs();
        var paragraphs = _document.Paragraphs.ToList();
        var sheet = _document.Styles;

        if (scheme.Id == ListLibrary.None.Id) { RemoveList(first, last); return; }

        // A named list style: kept in the document under its name, and every list of it takes its levels.
        if (!string.IsNullOrWhiteSpace(scheme.Name))
        {
            scheme = scheme with { Id = ListLibrary.StylePrefix + scheme.Name!.Trim(), Name = scheme.Name.Trim() };
            sheet = sheet.WithList(scheme);
            foreach (var of in sheet.Lists.Where(l => l.Name == scheme.Name && !ListLibrary.IsListStyle(l)).ToList())
                Redefine(paragraphs, ref sheet, of, scheme.Levels);
        }
        if (ListLibrary.NumbersHeadings(scheme)) { NumberHeadings(scheme, sheet, paragraphs); return; }

        // On a list: the list changes, every item of it restamped; a heading list keeps its headings.
        if (DefinitionOf(paragraphs[first]) is { } current)
        {
            var levels = Enumerable.Range(0, ListLibrary.Levels).Select(l => scheme.Level(l) with { LinkedStyle = current.Level(l).LinkedStyle }).ToList();
            var changed = current with { Name = scheme.Name, Levels = levels };
            if (ListLibrary.NumbersHeadings(changed)) { NumberHeadings(changed, sheet, paragraphs); return; }
            Redefine(paragraphs, ref sheet, changed, levels);
            RestyleKeepingSelection(paragraphs, sheet);
            return;
        }

        // The list just before, when it has this scheme (and list style), goes on; otherwise a new list.
        var before = Enumerable.Range(0, first).Reverse().Select(i => paragraphs[i]).FirstOrDefault(p => p.Format.IsList || p.Length > 0);
        ListDefinition list;
        // (Looked up in the sheet as changed so far: a list style just changed has its new levels.)
        if (before is { Format.IsList: true } && sheet.List(before.Format.ListId) is { } previous && previous.Equivalent(scheme) && previous.Name == scheme.Name) list = previous;
        else
        {
            list = NewList(sheet, scheme);
            sheet = sheet.WithList(list);
        }
        for (var i = first; i <= last; i++)
            paragraphs[i] = paragraphs[i].WithFormat(ListNumbering.Stamp(paragraphs[i].Format with { ListStartAt = null, ListFromStyle = false }, list,
                                                                          paragraphs[i].Format.IsList ? paragraphs[i].Format.ListLevel : 0));
        RestyleKeepingSelection(paragraphs, sheet);
    }

    /// <summary>
    /// Numbered headings: the scheme's levels on the styles they are linked
    /// to (Heading 1 is level 1, and so on), so every paragraph in such a
    /// style is an item, from its style, and a new one numbers itself. One
    /// heading list a document, as in Word: a new heading scheme takes the
    /// old one's place. A heading with a list of its own keeps it. One undo step.
    /// </summary>
    private void NumberHeadings(ListDefinition scheme, StyleSheet? sheetSoFar = null, List<Paragraph>? paragraphsSoFar = null)
    {
        var sheet = sheetSoFar ?? _document.Styles;
        var old = sheet.Lists.FirstOrDefault(ListLibrary.NumbersHeadings);
        var list = old != null ? scheme with { Id = old.Id, Name = old.Name ?? scheme.Name } : NewList(sheet, scheme);
        sheet = sheet.WithList(list);

        // Each style's list: its level's, or none when the scheme no longer links it.
        var linked = Enumerable.Range(0, ListLibrary.Levels).Where(l => list.Level(l).LinkedStyle is { } s && sheet.Contains(s))
                               .ToDictionary(l => list.Level(l).LinkedStyle!, l => l, StringComparer.OrdinalIgnoreCase);
        foreach (var style in sheet.Styles.ToList())
        {
            if (linked.TryGetValue(style.Name, out var level))
                sheet = sheet.With(style with { Paragraph = ListNumbering.Stamp(style.Paragraph, list, level) with { ListFromStyle = true, ListStartAt = null } });
            else if (style.Paragraph.IsList && style.Paragraph.ListId == old?.Id)
                sheet = sheet.With(style with { Paragraph = ListNumbering.Unlisted(style.Paragraph) });
        }

        // And every paragraph whose list is its style's.
        var paragraphs = (paragraphsSoFar ?? _document.Paragraphs.ToList()).Select(p => p.Format.IsList && !p.Format.ListFromStyle ? p : p.WithFormat(FromStyle(p.Format, sheet))).ToList();
        RestyleKeepingSelection(paragraphs, sheet);
    }

    /// <summary>A paragraph's list as its style has it: the style's, or none.</summary>
    private static ParagraphFormat FromStyle(ParagraphFormat format, StyleSheet sheet)
    {
        var style = sheet.Get(format.StyleName).Paragraph;
        return style.IsList
            ? format with { List = style.List, ListId = style.ListId, ListLevel = style.ListLevel, ListTextAt = style.ListTextAt, ListFromStyle = true }
            : format.ListFromStyle ? ListNumbering.Unlisted(format) : format;
    }

    /// <summary>
    /// The gallery's None: the list at the caret taken away, every item of it
    /// (a heading list from its styles too); off a list, the selected
    /// paragraphs' lists. One undo step.
    /// </summary>
    private void RemoveList(int first, int last)
    {
        var sheet = _document.Styles;
        var paragraphs = _document.Paragraphs.ToList();
        if (DefinitionOf(paragraphs[first]) is { } list)
        {
            foreach (var style in sheet.Styles.Where(s => s.Paragraph.IsList && s.Paragraph.ListId == list.Id).ToList())
                sheet = sheet.With(style with { Paragraph = ListNumbering.Unlisted(style.Paragraph) });
            sheet = sheet.WithoutList(list.Id);
            for (var i = 0; i < paragraphs.Count; i++)
                if (paragraphs[i].Format.IsList && paragraphs[i].Format.ListId == list.Id)
                    paragraphs[i] = paragraphs[i].WithFormat(ListNumbering.Unlisted(paragraphs[i].Format));
        }
        else
            for (var i = first; i <= last; i++)
                if (!paragraphs[i].Format.ListFromStyle) paragraphs[i] = paragraphs[i].WithFormat(ListNumbering.Unlisted(paragraphs[i].Format));
        RestyleKeepingSelection(paragraphs, sheet);
    }

    /// <summary>A list given new levels, in the sheet, and every item of it restamped from them.</summary>
    private static void Redefine(List<Paragraph> paragraphs, ref StyleSheet sheet, ListDefinition list, IReadOnlyList<ListLevelFormat> levels)
    {
        var changed = list with { Levels = levels };
        sheet = sheet.WithList(changed);
        for (var i = 0; i < paragraphs.Count; i++)
            if (paragraphs[i].Format.IsList && paragraphs[i].Format.ListId == list.Id)
                paragraphs[i] = paragraphs[i].WithFormat(ListNumbering.Stamp(paragraphs[i].Format, changed, paragraphs[i].Format.ListLevel));
    }

    /// <summary>
    /// A list style deleted: gone from the gallery; its lists keep their
    /// numbering, as lists of their own. One undo step. False when there is none of that name.
    /// </summary>
    public bool DeleteListStyle(string name)
    {
        var sheet = _document.Styles;
        if (sheet.List(ListLibrary.StylePrefix + name) == null) return false;
        sheet = sheet.WithoutList(ListLibrary.StylePrefix + name);
        foreach (var list in sheet.Lists.Where(l => l.Name == name).ToList()) sheet = sheet.WithList(list with { Name = null });
        RestyleKeepingSelection(_document.Paragraphs.ToList(), sheet);
        return true;
    }

    /// <summary>The document's list styles, by name.</summary>
    public IReadOnlyList<ListDefinition> ListStyles => _document.Styles.Lists.Where(ListLibrary.IsListStyle).OrderBy(l => l.Name).ToList();

    /// <summary>
    /// A plain list's items around a paragraph made a list of #Writer's
    /// default scheme, the same to look at, so it can be restarted or
    /// continued: the items of its kind in the run of items it is in.
    /// Returns the list's id.
    /// </summary>
    private string Define(List<Paragraph> paragraphs, ref StyleSheet sheet, int at)
    {
        var kind = paragraphs[at].Format.List;
        var before = sheet;
        var list = NewList(sheet, kind == ListKind.Bullet ? ListLibrary.DefaultBullets : ListLibrary.DefaultNumbers);
        sheet = sheet.WithList(list);
        // A plain item: a list item naming no definition the sheet has, in the same place (body or a table).
        bool Plain(int i) => i >= 0 && i < paragraphs.Count && paragraphs[i].Format.IsList && before.List(paragraphs[i].Format.ListId) == null &&
                             paragraphs[i].Format.InTable == paragraphs[at].Format.InTable;
        var from = at;
        while (Plain(from - 1)) from--;
        var to = at;
        while (Plain(to + 1)) to++;
        for (var i = from; i <= to; i++)
            if (paragraphs[i].Format.List == kind)
                paragraphs[i] = paragraphs[i].WithFormat(ListNumbering.Stamp(paragraphs[i].Format, list, paragraphs[i].Format.ListLevel));
        return list.Id;
    }

    /// <summary>
    /// Restart Numbering (null) or Set Numbering Value: the caret's item takes
    /// that number, or its level's first, and the list counts on from it.
    /// False when the caret is not on a numbered item. One undo step.
    /// </summary>
    public bool SetListNumber(int? value = null)
    {
        var at = _document.Locate(Selection.Start).Index;
        var paragraphs = _document.Paragraphs.ToList();
        if (paragraphs[at].Format.List != ListKind.Number) return false;
        var sheet = _document.Styles;
        if (DefinitionOf(paragraphs[at]) == null) Define(paragraphs, ref sheet, at);
        var definition = sheet.List(paragraphs[at].Format.ListId)!;
        var start = value ?? definition.Level(paragraphs[at].Format.ListLevel).Start;
        paragraphs[at] = paragraphs[at].WithFormat(paragraphs[at].Format with { ListStartAt = Math.Max(0, start) });
        RestyleKeepingSelection(paragraphs, sheet);
        return true;
    }

    /// <summary>
    /// Continue Numbering: the caret's item counts on from the list before it.
    /// An item that was restarted just loses its restart; otherwise it and
    /// the rest of its list join the numbered list before it, in that list's
    /// scheme. False when there is nothing before it to go on from. One undo step.
    /// </summary>
    public bool ContinueListNumbering()
    {
        var at = _document.Locate(Selection.Start).Index;
        var paragraphs = _document.Paragraphs.ToList();
        var format = paragraphs[at].Format;
        if (format.List != ListKind.Number) return false;
        var sheet = _document.Styles;

        if (format.ListStartAt != null && DefinitionOf(paragraphs[at]) != null)
        {
            paragraphs[at] = paragraphs[at].WithFormat(format with { ListStartAt = null });
            RestyleKeepingSelection(paragraphs, sheet);
            return true;
        }

        // The list's own id (a plain list given one first), and its first item.
        var own = DefinitionOf(paragraphs[at])?.Id ?? Define(paragraphs, ref sheet, at);
        var firstOfOwn = Enumerable.Range(0, at + 1).First(i => paragraphs[i].Format.IsList && paragraphs[i].Format.ListId == own);

        // The numbered list before it: the nearest numbered item of another list.
        var previous = Enumerable.Range(0, firstOfOwn).Reverse().FirstOrDefault(i => paragraphs[i].Format.List == ListKind.Number && paragraphs[i].Format.ListId != own, -1);
        if (previous < 0) return false;
        var target = sheet.List(paragraphs[previous].Format.ListId)?.Id ?? Define(paragraphs, ref sheet, previous);
        var definition = sheet.List(target)!;
        for (var i = at; i < paragraphs.Count; i++)
            if (paragraphs[i].Format.IsList && paragraphs[i].Format.ListId == own)
                paragraphs[i] = paragraphs[i].WithFormat(ListNumbering.Stamp(paragraphs[i].Format with { ListStartAt = null }, definition, paragraphs[i].Format.ListLevel));
        if (paragraphs.All(p => p.Format.ListId != own)) sheet = sheet.WithoutList(own);
        RestyleKeepingSelection(paragraphs, sheet);
        return true;
    }

    /// <summary>The paragraphs and sheet in place of the document's, one undo step, the selection where it was.</summary>
    private void RestyleKeepingSelection(IReadOnlyList<Paragraph> paragraphs, StyleSheet sheet)
    {
        var (start, length) = Selection;
        RestyleDocument(paragraphs, new DocumentState(sheet, _document.Adventure, _document.Comments, _document.FinalSection));
        SetSelection(Math.Min(start, _document.Length), Math.Min(_document.Length, start + length));
    }

    /// <summary>The list definition the caret's paragraph is an item of, or null (none, or a plain list).</summary>
    public ListDefinition? CurrentListDefinition => DefinitionOf(_document.Paragraphs[_document.Locate(Selection.Start).Index]);

    /// <summary>The caret's item's number as shown, or null when it is not a numbered item.</summary>
    public string? CurrentListMarker
    {
        get
        {
            var at = _document.Locate(Selection.Start).Index;
            return _document.Paragraphs[at].Format.List == ListKind.Number ? _document.ListMarkers()[at] : null;
        }
    }
}

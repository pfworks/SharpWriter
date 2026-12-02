using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// One heading in a document's outline: the paragraph it is, its level, its
/// text, and the section it heads — up to the next heading at its own level or
/// above, or the end.
/// </summary>
public sealed record OutlineEntry(int Paragraph, int Level, string Text, int SectionEnd, string Number = "")
{
    /// <summary>Paragraphs in the section, the heading included.</summary>
    public int SectionLength => SectionEnd - Paragraph;

    /// <summary>
    /// The heading as the contents, the navigation pane and a PDF's bookmarks
    /// show it: its number (Phase 46, a numbered heading's) and its words.
    /// <see cref="Text"/> is the words alone, as a cross-reference to them shows.
    /// </summary>
    public string Shown => Number.Length > 0 ? Number + " " + Text : Text;
}

/// <summary>
/// The headings of a document as an outline, and the rearranging the
/// navigation pane does with them: moving a heading's whole section, and
/// promoting or demoting a heading with the headings under it. UI-free.
///
/// A heading is a paragraph whose style has an outline level (Title and
/// Heading 1 are level 1, Heading 2 is 2, Heading 3 is 3). Headings inside
/// tables are left out: a section cannot start in a cell.
/// </summary>
public static class DocumentOutline
{
    /// <summary>The deepest heading level there is a style for.</summary>
    public const int DeepestLevel = 9;

    /// <summary>A paragraph's outline level, or 0 when it is not a heading.</summary>
    public static int LevelOf(TextDocument document, Paragraph paragraph) =>
        paragraph.Format.InTable ? 0 : document.Styles.Get(paragraph.Format.StyleName).OutlineLevel;

    /// <summary>Every heading, in order, each with the section it heads.</summary>
    public static IReadOnlyList<OutlineEntry> Of(TextDocument document)
    {
        var paragraphs = document.Paragraphs;
        var headings = new List<(int Index, int Level)>();
        for (var i = 0; i < paragraphs.Count; i++)
        {
            var level = LevelOf(document, paragraphs[i]);
            if (level > 0) headings.Add((i, level));
        }

        var entries = new List<OutlineEntry>(headings.Count);
        // A numbered heading's number, as its list shows it.
        var markers = headings.Any(h => paragraphs[h.Index].Format.IsList) ? document.ListMarkers() : null;
        for (var h = 0; h < headings.Count; h++)
        {
            var (index, level) = headings[h];
            var end = paragraphs.Count;
            for (var n = h + 1; n < headings.Count; n++)
                if (headings[n].Level <= level) { end = headings[n].Index; break; }
            var number = markers != null && paragraphs[index].Format.List == ListKind.Number ? markers[index] : "";
            entries.Add(new OutlineEntry(index, level, Display(paragraphs[index]), end, number));
        }
        return entries;
    }

    /// <summary>A heading's text as the outline shows it: objects left out, line breaks as spaces.</summary>
    public static string Display(Paragraph paragraph)
    {
        var text = paragraph.Text.Replace(Run.ObjectReplacement.ToString(), "").Replace(TextDocument.LineBreak, ' ').Trim();
        return text.Length == 0 ? "(empty heading)" : text;
    }

    /// <summary>
    /// Whether a heading has a row in a table of contents: deep enough, and not
    /// the document's Title, which Word leaves out (the navigation pane shows it).
    /// </summary>
    public static bool ListedInContents(TextDocument document, OutlineEntry entry, TocContent toc) =>
        entry.Level <= toc.Levels && document.Paragraphs[entry.Paragraph].Format.StyleName != "Title";

    /// <summary>The headings a table of contents lists, in order; for a table of figures, its label's captions, each one level.</summary>
    public static IReadOnlyList<OutlineEntry> ContentsOf(TextDocument document, TocContent toc) =>
        toc.Caption is { } label
            ? Captions.Of(document.Paragraphs, label).Select(c => new OutlineEntry(c.Paragraph, 1, c.Text, c.Paragraph + 1)).ToList()
            : Of(document).Where(e => ListedInContents(document, e, toc)).ToList();

    /// <summary>The heading the given paragraph is under: the last at or before it, or null.</summary>
    public static OutlineEntry? Containing(IReadOnlyList<OutlineEntry> outline, int paragraph) =>
        outline.LastOrDefault(e => e.Paragraph <= paragraph);

    // ========================================
    // REARRANGING
    // ========================================

    /// <summary>
    /// The paragraphs with a heading's section moved to stand before another
    /// paragraph (a heading, or <c>Count</c> for the end). Null when the move
    /// means nothing: onto itself, or into its own section.
    /// </summary>
    public static List<Paragraph>? MoveSection(IReadOnlyList<Paragraph> paragraphs, OutlineEntry section, int before)
    {
        if (before >= section.Paragraph && before <= section.SectionEnd) return null;
        if (before < 0 || before > paragraphs.Count) return null;

        // The last section does not take the document's final empty paragraph
        // with it: that stays where it is, last.
        var end = section.SectionEnd;
        if (end == paragraphs.Count && end - 1 > section.Paragraph && paragraphs[end - 1].Length == 0 && !paragraphs[end - 1].Format.InTable) end--;
        var length = end - section.Paragraph;

        var moving = paragraphs.Skip(section.Paragraph).Take(length).ToList();
        var rest = paragraphs.Take(section.Paragraph).Concat(paragraphs.Skip(end)).ToList();
        var at = before > section.Paragraph ? before - length : before;

        // A section moved to the very end goes before the document's final
        // empty paragraph, if it has one, so the document still ends with it.
        if (before == paragraphs.Count && rest.Count > 0 && rest[^1].Length == 0 && !rest[^1].Format.InTable) at = rest.Count - 1;

        rest.InsertRange(at, moving);
        return rest;
    }

    /// <summary>The paragraph a section moved up one place goes before: the previous heading at its level or above.</summary>
    public static int? PlaceAbove(IReadOnlyList<OutlineEntry> outline, OutlineEntry section)
    {
        var previous = outline.LastOrDefault(e => e.Paragraph < section.Paragraph && e.Level <= section.Level);
        return previous?.Paragraph;
    }

    /// <summary>The paragraph a section moved down one place goes before: the end of the next section at its level.</summary>
    public static int? PlaceBelow(IReadOnlyList<OutlineEntry> outline, OutlineEntry section)
    {
        var next = outline.FirstOrDefault(e => e.Paragraph >= section.SectionEnd && e.Level <= section.Level);
        if (next == null || next.Level < section.Level) return null;
        return next.SectionEnd;
    }

    /// <summary>
    /// The paragraphs with a heading and every heading under it one level up
    /// (<paramref name="delta"/> -1) or down (+1), as Word's promote and demote
    /// do. Null when any of them would leave Heading 1–3, or the heading is not
    /// a Heading style (a Title stays a Title).
    /// </summary>
    public static List<Paragraph>? ChangeLevel(TextDocument document, OutlineEntry heading, int delta)
    {
        var paragraphs = document.Paragraphs;
        if (!IsNumberedHeading(paragraphs[heading.Paragraph].Format.StyleName, out _)) return null;

        var changed = paragraphs.ToList();
        for (var i = heading.Paragraph; i < heading.SectionEnd; i++)
        {
            var name = paragraphs[i].Format.StyleName;
            if (paragraphs[i].Format.InTable || !IsNumberedHeading(name, out var level)) continue;
            var to = level + delta;
            if (to < 1 || to > DeepestLevel || !document.Styles.Contains($"Heading {to}")) return null;

            var style = document.Styles.Get($"Heading {to}");
            var previous = document.Styles.Get(name).Character;
            var runs = paragraphs[i].Runs.Select(r => r.WithFormat(StyleSheet.Restamp(r.Format, previous, style.Character))).ToList();
            changed[i] = new Paragraph(runs, StyleSheet.ApplyTo(paragraphs[i].Format, style) with
            {
                SectionEnd = paragraphs[i].Format.SectionEnd,
                BreakBefore = paragraphs[i].Format.BreakBefore,
            });
        }
        return changed;
    }

    static bool IsNumberedHeading(string? style, out int level)
    {
        level = 0;
        return style != null && style.StartsWith("Heading ", StringComparison.Ordinal) &&
               int.TryParse(style.AsSpan(8), out level) && level is >= 1 and <= DeepestLevel;
    }
}

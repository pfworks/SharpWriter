using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// Find and Replace in footnotes and endnotes (Phase 62.3), as Word's Replace
/// All goes through every story: a note's text as Find sees it, and the note
/// with replacements made, each as the body's are.
/// </summary>
public static class NoteSearch
{
    /// <summary>The note with each replacement made, back to front, its offsets the note's text's.</summary>
    public static NoteContent Apply(NoteContent note, IReadOnlyList<TextReplacement> replacements)
    {
        if (replacements.Count == 0) return note;
        var text = new TextDocument(note.Paragraphs);
        foreach (var (at, length, replacement, given, keep) in replacements.OrderByDescending(r => r.Start))
        {
            if (at < 0 || at + length > text.Length) continue;
            if (keep)
            {
                if (given != null) text.MapCharacterFormat(at, length, given.Apply);
                continue;
            }
            var format = text.CharacterFormatAt(at + 1);
            if (given != null) format = given.Apply(format);
            text.Replace(at, length, DocumentFragment.FromText(replacement, format, text.ParagraphFormatAt(at)));
        }
        return note with { Paragraphs = text.Paragraphs.ToList() };
    }

    /// <summary>The note's number as its mark shows it: "footnote 2", "endnote iii".</summary>
    public static string Name(IReadOnlyList<Paragraph> paragraphs, NoteContent note) =>
        (note.Kind == NoteKind.Footnote ? "footnote " : "endnote ") +
        (NoteNumbering.Markers(paragraphs).TryGetValue(note, out var marker) ? marker : "");
}

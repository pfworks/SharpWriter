using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>Where a note's text is set: at the foot of its page, or at the end of the document.</summary>
public enum NoteKind
{
    Footnote,
    Endnote,
}

/// <summary>
/// A footnote or endnote: its reference is one object-replacement character in
/// the text, like a picture's, and its own text — paragraphs with their
/// formatting — travels with it. Its number is not kept: notes are numbered
/// by where they stand, so moving or deleting one renumbers the rest.
/// </summary>
public sealed record NoteContent
{
    public NoteKind Kind { get; init; } = NoteKind.Footnote;

    /// <summary>The note's own text. Plain paragraphs: no tables, pictures or notes of their own.</summary>
    public IReadOnlyList<Paragraph> Paragraphs { get; init; } = new[] { Paragraph.Empty };

    /// <summary>The note's text, paragraphs joined by line ends.</summary>
    public string Text => string.Join("\n", Paragraphs.Select(p => p.Text));

    /// <summary>A note of this kind holding plain text, in a format.</summary>
    public static NoteContent FromText(NoteKind kind, string text, CharacterFormat? format = null) => new()
    {
        Kind = kind,
        Paragraphs = text.Split('\n').Select(line => new Paragraph(line, format ?? CharacterFormat.Default)).ToList(),
    };

    /// <summary>Two notes say the same: kind, and each paragraph's runs and format.</summary>
    public bool SameAs(NoteContent? other) =>
        other != null && other.Kind == Kind && other.Paragraphs.Count == Paragraphs.Count &&
        Paragraphs.Zip(other.Paragraphs).All(pair =>
            pair.First.Format.Equals(pair.Second.Format) &&
            pair.First.Runs.Count == pair.Second.Runs.Count &&
            pair.First.Runs.Zip(pair.Second.Runs).All(r => r.First.Text == r.Second.Text && r.First.Format.Equals(r.Second.Format)));
}

/// <summary>
/// Notes numbered by where they stand: footnotes 1, 2, 3 and endnotes
/// i, ii, iii, each through the whole document, as Word numbers them by default.
/// </summary>
public static class NoteNumbering
{
    /// <summary>What a note's reference shows: its number in its kind's style.</summary>
    public static string Marker(NoteKind kind, int number) =>
        kind == NoteKind.Footnote
            ? number.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : PageNumbering.Format(number, PageNumberFormat.LowerRoman);

    /// <summary>Every note's marker, by the note itself (each note is its own object).</summary>
    public static IReadOnlyDictionary<NoteContent, string> Markers(IEnumerable<Paragraph> paragraphs)
    {
        var markers = new Dictionary<NoteContent, string>(ReferenceEqualityComparer.Instance);
        var counts = new int[2];
        foreach (var run in paragraphs.SelectMany(p => p.Runs))
        {
            if (run.Note is not { } note || markers.ContainsKey(note)) continue;
            markers[note] = Marker(note.Kind, ++counts[(int)note.Kind]);
        }
        return markers;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SharpWriter.Model;

/// <summary>What kind of reference entry: a creature, a spell, a magic item, a condition.</summary>
public enum SrdKind { Monster, Spell, MagicItem, Condition }

/// <summary>A paragraph of reference text, its spans bold or italic as the source sets them.</summary>
public sealed record SrdParagraph(IReadOnlyList<StatSpan> Spans)
{
    [JsonIgnore]
    public string Text => string.Concat(Spans.Select(s => s.Text));
}

/// <summary>
/// One entry in the SRD library: a monster as a stat block, or a spell, magic
/// item or condition as paragraphs. <see cref="Summary"/> is the line the
/// library lists it with: a monster's size, type and CR; a spell's level and
/// school; an item's type and rarity.
/// </summary>
public sealed record SrdEntry
{
    public SrdKind Kind { get; init; }
    public string Name { get; init; } = "";
    public string Summary { get; init; } = "";
    public StatBlockContent? Monster { get; init; }
    public IReadOnlyList<SrdParagraph> Paragraphs { get; init; } = Array.Empty<SrdParagraph>();

    /// <summary>The entry's text, for searching: its name, summary and every paragraph.</summary>
    [JsonIgnore]
    public string SearchText => Monster != null
        ? Name + " " + Summary + " " + Monster.PlainText()
        : Name + " " + Summary + " " + string.Join(" ", Paragraphs.Select(p => p.Text));
}

/// <summary>
/// The reference content of a game system's open licence — for 5e, the
/// System Reference Document 5.2.1 — bundled with #Writer as JSON, made by
/// tools/srd from the published PDF. It carries the credit the licence asks
/// for, which #Writer adds to a document the first time anything from it goes in.
/// </summary>
public sealed class SrdLibrary
{
    /// <summary>The system it belongs to (<see cref="AdventureSystem.Id"/>).</summary>
    public string System { get; init; } = AdventureSystem.Dnd5e.Id;

    /// <summary>What it was made from: "SRD 5.2.1".</summary>
    public string Source { get; init; } = "";

    public string Credit { get; init; } = "";

    public IReadOnlyList<SrdEntry> Entries { get; init; } = Array.Empty<SrdEntry>();

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    /// <summary>
    /// What an entry that is not a monster becomes in a document: its name as a
    /// Heading 3, its summary in italic, then its paragraphs with their bold and
    /// italic, in the document's own styles. (A monster goes in as a stat block.)
    /// </summary>
    public static List<Paragraph> ToParagraphs(SrdEntry entry, StyleSheet styles)
    {
        var heading = styles.Get("Heading 3");
        var normal = styles.Get(StyleSheet.NormalStyle);
        var paragraphs = new List<Paragraph>
        {
            new(new List<Run> { new(entry.Name, heading.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, heading)),
        };
        if (entry.Summary.Length > 0)
            paragraphs.Add(new Paragraph(new List<Run> { new(entry.Summary, normal.Character with { Italic = true }) }, StyleSheet.ApplyTo(ParagraphFormat.Default, normal)));
        foreach (var paragraph in entry.Paragraphs)
            paragraphs.Add(new Paragraph(paragraph.Spans.Where(s => s.Text.Length > 0)
                .Select(s => new Run(s.Text, normal.Character with { Bold = s.Bold, Italic = s.Italic })).ToList(), StyleSheet.ApplyTo(ParagraphFormat.Default, normal)));
        return paragraphs;
    }

    /// <summary>The credit as a paragraph: small and italic, for the end of a document that uses the library.</summary>
    public Paragraph CreditParagraph(StyleSheet styles) => CreditParagraphs(styles)[0];

    /// <summary>
    /// Whatever the licence asks a document using the library to carry, for
    /// its end: the credit, small and italic; then, for a library under the
    /// Open Game License, the licence itself and its copyright notices (its
    /// section 15), which must go with any of its content passed on.
    /// </summary>
    public IReadOnlyList<Paragraph> CreditParagraphs(StyleSheet styles)
    {
        var normal = styles.Get(StyleSheet.NormalStyle);
        var small = normal.Character with { Italic = true, FontSize = Math.Max(7, normal.Character.FontSize - 2) };
        var format = StyleSheet.ApplyTo(ParagraphFormat.Default, normal);
        var paragraphs = new List<Paragraph> { new(new List<Run> { new(Credit, small) }, format with { SpaceBefore = 12 }) };
        foreach (var line in Licence)
        {
            var heading = line.StartsWith("# ", StringComparison.Ordinal);
            var text = heading ? line[2..] : line;
            paragraphs.Add(new Paragraph(new List<Run> { new(text, small with { Italic = false, Bold = heading }) }, format with { SpaceAfter = heading ? 4 : 2 }));
        }
        return paragraphs;
    }

    /// <summary>
    /// The licence text that must travel with the content, a paragraph each
    /// ("# " before a heading); empty when the credit is enough, as under CC BY.
    /// </summary>
    public IReadOnlyList<string> Licence { get; init; } = Array.Empty<string>();

    /// <summary>Whether a document already carries the credit, anywhere in its text.</summary>
    public bool IsCredited(TextDocument document) => Credit.Length > 0 && document.GetText().Contains(Credit[..Math.Min(80, Credit.Length)], StringComparison.Ordinal);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static SrdLibrary FromJson(string json) =>
        JsonSerializer.Deserialize<SrdLibrary>(json, Json) ?? throw new InvalidDataException("The SRD library is empty.");

    /// <summary>
    /// The entries a search finds, best first: names that start with it, then
    /// names that contain it, then entries whose text does. Every word must be
    /// there. Empty finds every entry of the kinds asked for, by name.
    /// </summary>
    public IReadOnlyList<SrdEntry> Search(string query, ISet<SrdKind>? kinds = null)
    {
        var candidates = Entries.Where(e => kinds == null || kinds.Contains(e.Kind));
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return candidates.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();

        int Rank(SrdEntry e)
        {
            if (e.Name.StartsWith(query.Trim(), StringComparison.OrdinalIgnoreCase)) return 0;
            if (words.All(w => e.Name.Contains(w, StringComparison.OrdinalIgnoreCase))) return 1;
            if (words.All(w => e.SearchText.Contains(w, StringComparison.OrdinalIgnoreCase))) return 2;
            return 3;
        }
        return candidates.Select(e => (Entry: e, Rank: Rank(e))).Where(x => x.Rank < 3)
            .OrderBy(x => x.Rank).ThenBy(x => x.Entry.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.Entry).ToList();
    }
}

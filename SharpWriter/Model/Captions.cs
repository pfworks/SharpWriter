using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SharpWriter.Model;

/// <summary>
/// A caption's number (Insert ▸ Caption): one character in the text, showing
/// the count of its label so far, as Word's SEQ field does: the third "Figure"
/// in the document shows 3. Worked out afresh at every layout, so adding,
/// deleting or moving a caption renumbers every one after it.
/// </summary>
public sealed record SequenceContent(string Label, PageNumberFormat Format = PageNumberFormat.Decimal)
{
    /// <summary>Word's field for it: <c>SEQ Figure \* ARABIC</c>.</summary>
    public string FieldInstruction => $"SEQ {Captions.FieldLabel(Label)} \\* {Format switch
    {
        PageNumberFormat.LowerRoman => "roman",
        PageNumberFormat.UpperRoman => "ROMAN",
        PageNumberFormat.LowerLetter => "alphabetic",
        PageNumberFormat.UpperLetter => "ALPHABETIC",
        _ => "ARABIC",
    }}";
}

public static class Captions
{
    /// <summary>The built-in style captions are in.</summary>
    public const string CaptionStyle = "Caption";

    /// <summary>The labels offered first, as Word's.</summary>
    public static readonly IReadOnlyList<string> Labels = new[] { "Figure", "Table", "Equation" };

    /// <summary>A label as Word's field names it: no spaces (Word's SEQ takes one word).</summary>
    public static string FieldLabel(string label) => string.Concat(label.Trim().Where(c => !char.IsWhiteSpace(c)));

    /// <summary>A SEQ field's label and format from its instruction (<c>SEQ Table \* ROMAN</c>), or null when it is not one.</summary>
    public static SequenceContent? FromField(string? instruction)
    {
        if (instruction == null) return null;
        var parts = instruction.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !parts[0].Equals("SEQ", StringComparison.OrdinalIgnoreCase) || parts[1].StartsWith('\\')) return null;
        var format = PageNumberFormat.Decimal;
        for (var i = 2; i + 1 < parts.Length; i++)
            if (parts[i] == "\\*")
                format = parts[i + 1] switch
                {
                    "roman" => PageNumberFormat.LowerRoman,
                    "ROMAN" => PageNumberFormat.UpperRoman,
                    "alphabetic" => PageNumberFormat.LowerLetter,
                    "ALPHABETIC" => PageNumberFormat.UpperLetter,
                    _ => format,
                };
        return new SequenceContent(parts[1].Trim('"'), format);
    }

    /// <summary>
    /// What each number shows, by its paragraph and its place in it: every
    /// label counted from 1 through the body, in order, cells and all; a
    /// note's are its own business and are not counted.
    /// </summary>
    public static IReadOnlyDictionary<Paragraph, IReadOnlyDictionary<int, string>> Numbers(IReadOnlyList<Paragraph> paragraphs)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var numbers = new Dictionary<Paragraph, IReadOnlyDictionary<int, string>>(ReferenceEqualityComparer.Instance);
        foreach (var paragraph in paragraphs)
        {
            Dictionary<int, string>? own = null;
            var at = 0;
            foreach (var run in paragraph.Runs)
            {
                if (run.Sequence is { } seq)
                {
                    var key = FieldLabel(seq.Label);
                    counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;
                    (own ??= new())[at] = PageNumbering.Format(counts[key], seq.Format);
                }
                at += run.Length;
            }
            if (own != null) numbers[paragraph] = own;
        }
        return numbers;
    }

    /// <summary>Which labels stand where, in order: the same only while no caption has been added, removed or moved.</summary>
    public static string Signature(IReadOnlyList<Paragraph> paragraphs)
    {
        var sb = new StringBuilder();
        foreach (var paragraph in paragraphs)
            foreach (var run in paragraph.Runs)
                if (run.Sequence is { } seq) sb.Append(seq.Label).Append('|').Append((int)seq.Format).Append(';');
        return sb.ToString();
    }

    /// <summary>A paragraph's text with each number as it shows and every other object left out: a caption as a list of figures shows it.</summary>
    public static string Display(Paragraph paragraph, IReadOnlyDictionary<Paragraph, IReadOnlyDictionary<int, string>> numbers)
    {
        var sb = new StringBuilder();
        var at = 0;
        numbers.TryGetValue(paragraph, out var own);
        foreach (var run in paragraph.Runs)
        {
            if (run.Sequence != null) sb.Append(own != null && own.TryGetValue(at, out var shown) ? shown : "?");
            else if (!run.IsObject && !run.Format.Hidden) sb.Append(run.Text);
            at += run.Length;
        }
        return sb.ToString().Replace(TextDocument.LineBreak, ' ').Trim();
    }

    /// <summary>The captions of one label, in order: each paragraph with a number of it, and its words as shown.</summary>
    public static IReadOnlyList<(int Paragraph, string Text)> Of(IReadOnlyList<Paragraph> paragraphs, string label)
    {
        var numbers = Numbers(paragraphs);
        var key = FieldLabel(label);
        var list = new List<(int, string)>();
        for (var i = 0; i < paragraphs.Count; i++)
            if (paragraphs[i].Runs.Any(r => r.Sequence is { } s && string.Equals(FieldLabel(s.Label), key, StringComparison.OrdinalIgnoreCase)))
                list.Add((i, Display(paragraphs[i], numbers)));
        return list;
    }

    /// <summary>The labels the document's captions use, Word's first, then its own, in order of first use.</summary>
    public static IReadOnlyList<string> LabelsIn(IReadOnlyList<Paragraph> paragraphs)
    {
        var used = paragraphs.SelectMany(p => p.Runs).Where(r => r.Sequence != null).Select(r => r.Sequence!.Label)
                             .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return Labels.Concat(used.Where(u => !Labels.Contains(u, StringComparer.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>
    /// A caption paragraph: its label, its number, and its words after a colon
    /// (none when it has none: "Figure 3"), in the Caption style.
    /// </summary>
    public static Paragraph Make(string label, PageNumberFormat format, string text, ParagraphStyle style)
    {
        var lettering = style.Character;
        var runs = new List<Run> { new(label.Trim() + " ", lettering), Run.ForSequence(new SequenceContent(label.Trim(), format), lettering) };
        if (text.Trim().Length > 0) runs.Add(new Run(": " + text.Trim(), lettering));
        return new Paragraph(runs, StyleSheet.ApplyTo(ParagraphFormat.Default, style));
    }
}

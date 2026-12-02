using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SharpWriter.Model;

/// <summary>
/// One paragraph: an ordered list of formatted runs plus paragraph formatting.
/// Immutable — every operation returns a new paragraph.
/// </summary>
public sealed class Paragraph
{
    public IReadOnlyList<Run> Runs { get; }
    public ParagraphFormat Format { get; }

    public static Paragraph Empty { get; } = new(Array.Empty<Run>(), ParagraphFormat.Default);

    public Paragraph(IReadOnlyList<Run> runs, ParagraphFormat? format = null)
    {
        Runs = Normalize(runs);
        Format = format ?? ParagraphFormat.Default;
    }

    public Paragraph(string text, CharacterFormat? format = null, ParagraphFormat? paragraphFormat = null)
        : this(text.Length == 0 ? Array.Empty<Run>() : new[] { new Run(text, format) }, paragraphFormat)
    {
    }

    public int Length
    {
        get
        {
            var total = 0;
            foreach (var run in Runs) total += run.Length;
            return total;
        }
    }

    public string Text
    {
        get
        {
            if (Runs.Count == 0) return "";
            if (Runs.Count == 1) return Runs[0].Text;
            var sb = new StringBuilder(Length);
            foreach (var run in Runs) sb.Append(run.Text);
            return sb.ToString();
        }
    }

    /// <summary>The character at an offset within the paragraph, or '\0' outside it.</summary>
    public char CharAt(int offset)
    {
        if (offset < 0) return '\0';
        foreach (var run in Runs)
        {
            if (offset < run.Length) return run.Text[offset];
            offset -= run.Length;
        }
        return '\0';
    }

    public Paragraph WithFormat(ParagraphFormat format) => new(Runs, format);

    /// <summary>
    /// Drops runs that became empty and merges neighbours that ended up with
    /// identical formatting, so repeated edits cannot fragment a paragraph into
    /// thousands of single-character runs.
    ///
    /// Object runs (pictures, equations) are never merged: each carries its own
    /// object and must stay exactly one character long.
    /// </summary>
    private static IReadOnlyList<Run> Normalize(IReadOnlyList<Run> runs)
    {
        var result = new List<Run>(runs.Count);
        foreach (var run in runs)
        {
            if (run.Length == 0) continue;

            var mergeable = result.Count > 0
                            && !run.IsObject
                            && !result[^1].IsObject
                            && result[^1].Format.Equals(run.Format);

            if (mergeable) result[^1] = result[^1].WithText(result[^1].Text + run.Text);
            else result.Add(run);
        }
        return result;
    }

    /// <summary>Characters [start, start+length) keeping their formatting.</summary>
    public Paragraph Slice(int start, int length)
    {
        if (start < 0 || length < 0 || start + length > Length)
            throw new ArgumentOutOfRangeException(nameof(start), "Slice outside paragraph.");

        var result = new List<Run>();
        var end = start + length;
        var pos = 0;

        foreach (var run in Runs)
        {
            var runStart = pos;
            var runEnd = pos + run.Length;
            pos = runEnd;

            if (runEnd <= start) continue;
            if (runStart >= end) break;

            var from = Math.Max(start, runStart) - runStart;
            var to = Math.Min(end, runEnd) - runStart;
            result.Add(run.Slice(from, to - from));
        }

        return new Paragraph(result, Format);
    }

    /// <summary>This paragraph's runs followed by <paramref name="other"/>'s, keeping this one's paragraph format.</summary>
    public Paragraph Append(Paragraph other) =>
        new(Runs.Concat(other.Runs).ToList(), Format);

    /// <summary>Inserts text at <paramref name="offset"/>, adopting the given format (or the neighbouring run's).</summary>
    public Paragraph Insert(int offset, string text, CharacterFormat? format = null)
    {
        if (text.Length == 0) return this;
        var effective = format ?? FormatAt(offset);
        var head = Slice(0, offset);
        var tail = Slice(offset, Length - offset);
        return new Paragraph(
            head.Runs.Append(new Run(text, effective)).Concat(tail.Runs).ToList(),
            Format);
    }

    /// <summary>
    /// Formatting that newly typed text at <paramref name="offset"/> should
    /// inherit: the run to the left, which is what every word processor does.
    /// </summary>
    public CharacterFormat FormatAt(int offset)
    {
        if (Runs.Count == 0) return CharacterFormat.Default;

        var pos = 0;
        foreach (var run in Runs)
        {
            var runEnd = pos + run.Length;
            // Strictly inside, or exactly at this run's right edge.
            if (offset > pos && offset <= runEnd) return run.Format;
            pos = runEnd;
        }
        return Runs[0].Format;
    }

    /// <summary>Applies a transform to the character format across [start, start+length).</summary>
    public Paragraph MapFormat(int start, int length, Func<CharacterFormat, CharacterFormat> transform)
    {
        if (length <= 0) return this;

        var head = Slice(0, start);
        var middle = Slice(start, length);
        var tail = Slice(start + length, Length - start - length);

        var reformatted = middle.Runs.Select(r => r.WithFormat(transform(r.Format)));

        return new Paragraph(
            head.Runs.Concat(reformatted).Concat(tail.Runs).ToList(),
            Format);
    }

    /// <summary>The distinct character formats used across [start, start+length).</summary>
    public IEnumerable<CharacterFormat> FormatsIn(int start, int length)
    {
        if (length <= 0) yield break;
        foreach (var run in Slice(start, length).Runs) yield return run.Format;
    }

    public override string ToString() => $"Paragraph(\"{Text}\")";
}

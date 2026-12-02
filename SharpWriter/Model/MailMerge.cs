using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpWriter.Model;

/// <summary>
/// A document's mail merge, kept with it: the recipient list it was attached
/// to, and that list's columns, the names its «fields» may use. Only those
/// names are fields, so text in guillemets that is not one («Bonjour») is
/// left as text.
/// </summary>
public sealed record MailMergeSettings
{
    /// <summary>The recipient list's file (a CSV); empty when the fields came from a Word file without it.</summary>
    public string DataSource { get; init; } = "";

    /// <summary>The list's column names, as its first row gave them.</summary>
    public IReadOnlyList<string> Fields { get; init; } = Array.Empty<string>();

    public bool IsField(string name) => Fields.Any(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A recipient list: its column names and its rows, each as many values as there are columns.</summary>
public sealed record MergeData(IReadOnlyList<string> Fields, IReadOnlyList<IReadOnlyList<string>> Rows)
{
    /// <summary>A row as name → value (a short row's missing values are empty).</summary>
    public IReadOnlyDictionary<string, string> Record(int row)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Fields.Count; i++)
            if (!values.ContainsKey(Fields[i])) values[Fields[i]] = i < Rows[row].Count ? Rows[row][i] : "";
        return values;
    }
}

/// <summary>
/// Mail merge: reading a recipient list from CSV, the «fields» a document
/// uses, one recipient's copy, and every recipient's in one document.
/// </summary>
public static class MailMerge
{
    public const char Open = '«';
    public const char Close = '»';

    /// <summary>A field as it is written in the text.</summary>
    public static string FieldText(string name) => Open + name + Close;

    private static readonly Regex Pattern = new(@"«([^«»\n ]{1,64})»", RegexOptions.Compiled);

    // ========================================
    // CSV
    // ========================================

    /// <summary>
    /// A recipient list from CSV text (RFC 4180, as Excel saves it): values in
    /// double quotes may hold the separator, quotes (doubled) and line breaks.
    /// The separator is whichever of comma, semicolon or tab the first line
    /// has most of (Excel in much of Europe saves with semicolons). The first
    /// row names the columns; empty rows are skipped; a column with no name is
    /// called Column 3, say.
    /// </summary>
    public static MergeData ReadCsv(string text)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var firstLine = text.Split('\n')[0];
        var separator = new[] { ',', ';', '\t' }.OrderByDescending(c => firstLine.Count(x => x == c)).First();

        var rows = new List<List<string>>();
        var row = new List<string>();
        var value = new StringBuilder();
        var quoted = false;
        var wasQuoted = false;
        void EndValue() { row.Add(wasQuoted ? value.ToString() : value.ToString().Trim()); value.Clear(); wasQuoted = false; }
        void EndRow() { EndValue(); if (row.Any(v => v.Length > 0)) rows.Add(row); row = new List<string>(); }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { value.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else value.Append(c == '\r' ? '\0' : c);
            }
            else if (c == '"' && value.ToString().Trim().Length == 0) { value.Clear(); quoted = true; wasQuoted = true; }
            else if (c == separator) EndValue();
            else if (c == '\n') EndRow();
            else if (c != '\r') value.Append(c);
        }
        if (value.Length > 0 || row.Count > 0) EndRow();

        // Line breaks inside a value keep the \n, not the \r.
        foreach (var r in rows) for (var j = 0; j < r.Count; j++) r[j] = r[j].Replace("\0", "");

        if (rows.Count == 0) return new MergeData(Array.Empty<string>(), Array.Empty<IReadOnlyList<string>>());
        var headers = rows[0].Select((h, i) => h.Trim().Length > 0 ? h.Trim().Replace(Open, ' ').Replace(Close, ' ').Trim() : $"Column {i + 1}").ToList();
        return new MergeData(headers, rows.Skip(1).Select(r => (IReadOnlyList<string>)r).ToList());
    }

    // ========================================
    // FIELDS
    // ========================================

    /// <summary>The fields a document uses, in the order they first come, that the settings name.</summary>
    public static IReadOnlyList<string> FieldsIn(TextDocument document, MailMergeSettings settings) =>
        Pattern.Matches(document.GetText() + "\n" + Furniture(document)).Select(m => m.Groups[1].Value)
            .Where(settings.IsField).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Fields used that the list has no column for: before a merge, worth saying.</summary>
    public static IReadOnlyList<string> Missing(TextDocument document, MailMergeSettings settings, MergeData data) =>
        FieldsIn(document, settings).Where(f => !data.Fields.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();

    private static string Furniture(TextDocument document) =>
        string.Join("\n", document.Sections().SelectMany(s => new[] { s.Format.Header, s.Format.Footer })
                                              .SelectMany(f => new[] { f.Left, f.Center, f.Right }));

    /// <summary>
    /// A Word or RTF MERGEFIELD's name, from its instruction ("MERGEFIELD
    /// FirstName \* MERGEFORMAT", or "First Name" in quotes); null for any other field.
    /// </summary>
    public static string? FieldNameOf(string? instruction)
    {
        if (instruction == null) return null;
        var match = Regex.Match(instruction, @"^\s*MERGEFIELD\s+(?:""([^""]+)""|([^\s\\]+))", RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var name = (match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value).Trim();
        return name.Length == 0 || name.Length > 64 || name.Contains(Open) || name.Contains(Close) ? null : name;
    }

    /// <summary>A field's instruction, as Word writes it: the name in quotes when it has a space.</summary>
    public static string Instruction(string name) => " MERGEFIELD " + (name.Contains(' ') ? "\"" + name + "\"" : name) + " ";

    /// <summary>The fields in a piece of text, as (start, length, name), that the settings name.</summary>
    public static IEnumerable<(int Start, int Length, string Name)> Matches(string text, MailMergeSettings settings) =>
        Pattern.Matches(text).Where(m => settings.IsField(m.Groups[1].Value)).Select(m => (m.Index, m.Length, m.Groups[1].Value));

    /// <summary>
    /// One recipient's copy: each field replaced by its value, in the field's
    /// own formatting, in the text and in headers and footers. A value with
    /// line breaks becomes line breaks within the paragraph.
    /// </summary>
    public static TextDocument Fill(TextDocument document, MailMergeSettings settings, IReadOnlyDictionary<string, string> record)
    {
        // The final text, as a letter goes out: changes accepted, no comments.
        var copy = DocumentFile.Deserialize(DocumentFile.Serialize(Revisions.Resolved(document)));
        copy.Comments = Array.Empty<Comment>();
        copy.TrackChanges = false;
        copy.History = Array.Empty<DocumentVersion>();   // a letter carries no history
        copy.HistoryPictures = new Dictionary<string, string>();
        string Value(string name) => (record.TryGetValue(name, out var v) ? v : "").Replace("\r\n", "\n").Replace('\n', TextDocument.LineBreak);

        foreach (var match in Matches(copy.GetText(), settings).Reverse().ToList())
        {
            var format = copy.CharacterFormatAt(match.Start + 1);
            var value = Value(match.Name);
            copy.Replace(match.Start, match.Length, value.Length == 0 ? DocumentFragment.Empty : DocumentFragment.FromText(value, format));
        }

        string Line(string text) => Pattern.Replace(text, m => settings.IsField(m.Groups[1].Value) ? Value(m.Groups[1].Value).Replace(TextDocument.LineBreak, ' ') : m.Value);
        PageFurniture Furnish(PageFurniture f) => f with { Left = Line(f.Left), Center = Line(f.Center), Right = Line(f.Right) };
        copy.FinalSection = copy.FinalSection with { Header = Furnish(copy.FinalSection.Header), Footer = Furnish(copy.FinalSection.Footer) };
        for (var i = 0; i < copy.Paragraphs.Count; i++)
            if (copy.Paragraphs[i].Format.SectionEnd is { } section)
                copy.MapParagraphFormat(copy.StartOfParagraph(i), 0, f => f with { SectionEnd = section with { Header = Furnish(section.Header), Footer = Furnish(section.Footer) } });

        copy.MailMerge = null;   // a filled copy is a letter, not a merge document
        return copy;
    }

    /// <summary>
    /// Every recipient's copy (or those chosen) in one document, each starting
    /// on a new page: what Merge to New Document makes.
    /// </summary>
    public static TextDocument MergeAll(TextDocument document, MailMergeSettings settings, MergeData data, IEnumerable<int>? rows = null)
    {
        var chosen = (rows ?? Enumerable.Range(0, data.Rows.Count)).ToList();
        if (chosen.Count == 0) return Fill(document, settings, new Dictionary<string, string>());

        var result = Fill(document, settings, data.Record(chosen[0]));
        var nextTable = TableOperations.NextTableId(result);
        foreach (var row in chosen.Skip(1))
        {
            var copy = Fill(document, settings, data.Record(row));
            var paragraphs = WithNewTableIds(copy.Paragraphs, ref nextTable);
            paragraphs[0] = paragraphs[0].WithFormat(paragraphs[0].Format with { BreakBefore = BreakKind.Page });

            // After the last paragraph: an empty one first, which joins it, so the copy's paragraphs follow as they are.
            result.Insert(result.Length, new DocumentFragment(new[] { Paragraph.Empty }.Concat(paragraphs).ToList()));
        }
        return result;
    }

    /// <summary>A copy's paragraphs with each of its tables given an id of its own, so no two copies' tables are taken for one.</summary>
    private static List<Paragraph> WithNewTableIds(IReadOnlyList<Paragraph> paragraphs, ref int next)
    {
        var ids = new Dictionary<int, int>();
        var result = new List<Paragraph>(paragraphs.Count);
        foreach (var p in paragraphs)
        {
            var levels = p.Format.TableLevels();
            if (levels.Count == 0) { result.Add(p); continue; }
            var renumbered = new List<TableLevel>();
            foreach (var level in levels)
            {
                if (!ids.TryGetValue(level.Table.Id, out var id)) ids[level.Table.Id] = id = next++;
                renumbered.Add(level with { Table = level.Table with { Id = id } });
            }
            result.Add(p.WithFormat(p.Format.WithTableLevels(renumbered)));
        }
        return result;
    }
}

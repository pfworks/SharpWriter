using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpWriter.Model;

/// <summary>
/// An index entry's mark (Insert ▸ Mark Index Entry, Word's XE field): one
/// hidden character in the text, after the words it marks. <see cref="Entry"/>
/// is Word's: its levels separated by colons ("Apples:Green"), a colon that
/// is part of the words written "\:". With <see cref="See"/> the entry lists
/// that cross-reference ("See Fruit") instead of the mark's page.
/// </summary>
public sealed record IndexMarkContent(string Entry, string? See = null)
{
    /// <summary>The entry's levels, main entry first, each with any "\:" made a colon again.</summary>
    public IReadOnlyList<string> Levels => Indexing.SplitLevels(Entry);

    /// <summary>Word's field for it: <c>XE "Apples:Green"</c>, with <c>\t "See Fruit"</c> for a cross-reference.</summary>
    public string FieldInstruction =>
        $"XE \"{Indexing.Quoted(Entry)}\"" + (string.IsNullOrWhiteSpace(See) ? "" : $" \\t \"{Indexing.Quoted(See!)}\"");

    /// <summary>What it shows with formatting marks on, as Word shows the field: <c>{XE "Apples"}</c>.</summary>
    public string Shown => "{" + FieldInstruction + "}";
}

/// <summary>
/// An index (Insert ▸ Index): one object character in its own paragraph; its
/// entries are made afresh from the marks at every layout, sorted, each with
/// its pages. Word's look by default: two columns, subentries indented, the
/// pages after a comma.
/// </summary>
public sealed record IndexContent
{
    /// <summary>Columns it is set in, 1 to 4.</summary>
    public int Columns { get; init; } = 2;

    /// <summary>A heading of its letter before each group of entries (Word's <c>\h "A"</c>).</summary>
    public bool LetterHeadings { get; init; }

    /// <summary>The page numbers at the right, after dot leaders (Word's <c>\e</c> with a tab), not after a comma.</summary>
    public bool RightAlign { get; init; }

    /// <summary>Word's field for it: <c>INDEX \c "2"</c> and the like.</summary>
    public string FieldInstruction =>
        "INDEX" + (RightAlign ? " \\e \"\t\"" : "") + (LetterHeadings ? " \\h \"A\"" : "") + (Columns > 1 ? $" \\c \"{Columns}\"" : "");

    /// <summary>An index from Word's INDEX field, or null when the instruction is not one. Word's default is one column.</summary>
    public static IndexContent? FromField(string? instruction)
    {
        if (instruction == null) return null;
        var text = instruction.Trim();
        if (!Regex.IsMatch(text, @"^INDEX(\s|$)", RegexOptions.IgnoreCase)) return null;
        var columns = Regex.Match(text, @"\\c\s*""?(\d+)""?");
        return new IndexContent
        {
            Columns = columns.Success ? Math.Clamp(int.Parse(columns.Groups[1].Value, CultureInfo.InvariantCulture), 1, 4) : 1,
            LetterHeadings = Regex.IsMatch(text, @"\\h(\s|$)"),
            RightAlign = Regex.Match(text, @"\\e\s*""([^""]*)""") is { Success: true } e && e.Groups[1].Value.Contains('\t'),
        };
    }
}

/// <summary>One line of an index as built: a letter heading, or an entry with where it was marked.</summary>
public sealed record IndexLine(int Level, string Text, IReadOnlyList<int> Marks, IReadOnlyList<string> Sees, bool Heading = false)
{
    /// <summary>The line as the index shows it, given each mark's page: "Apples, 1, 3", "Pears. See Fruit".</summary>
    public string Display(Func<int, string?> pageOf, bool rightAlign)
    {
        if (Heading) return Text;
        var pages = new List<string>();
        foreach (var mark in Marks)
            if (pageOf(mark) is { } page && !pages.Contains(page)) pages.Add(page);
        var sb = new StringBuilder(Text);
        if (pages.Count > 0) sb.Append(rightAlign ? "\t" : ", ").Append(string.Join(", ", pages));
        if (Sees.Count > 0) sb.Append(rightAlign && pages.Count == 0 ? "\t" : ". ").Append(string.Join("; ", Sees));
        return sb.ToString();
    }
}

public static class Indexing
{
    /// <summary>What Word's index says when nothing is marked.</summary>
    public const string NoEntries = "No index entries found.";

    /// <summary>Word's order: case ignored, digits before letters; then exact, so "apples" and "Apples" stay apart but together.</summary>
    private static readonly StringComparer Order = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase);

    /// <summary>An entry's levels: split at each colon not written "\:".</summary>
    public static IReadOnlyList<string> SplitLevels(string entry)
    {
        var levels = new List<string>();
        var sb = new StringBuilder();
        for (var i = 0; i < entry.Length; i++)
        {
            if (entry[i] == '\\' && i + 1 < entry.Length && entry[i + 1] == ':') { sb.Append(':'); i++; }
            else if (entry[i] == ':') { levels.Add(sb.ToString().Trim()); sb.Clear(); }
            else sb.Append(entry[i]);
        }
        levels.Add(sb.ToString().Trim());
        // An empty level in the middle means nothing; trailing ones, nothing either.
        return levels.Where(l => l.Length > 0).ToList();
    }

    /// <summary>One level's words as an entry writes them: a colon in them as "\:".</summary>
    public static string EscapeLevel(string words) => words.Trim().Replace(":", "\\:");

    /// <summary>An entry from its main entry and subentry, as the Mark Index Entry dialog has them.</summary>
    public static string EntryOf(string main, string? sub) =>
        string.IsNullOrWhiteSpace(sub) ? EscapeLevel(main) : EscapeLevel(main) + ":" + EscapeLevel(sub!);

    /// <summary>Text inside a field's quotes: Word's fields take no straight double quote there.</summary>
    internal static string Quoted(string text) => text.Replace("\"", "\u201D");

    /// <summary>A mark from Word's XE field instruction (<c>XE "Apples:Green" \t "See Fruit"</c>), or null when it is not one.</summary>
    public static IndexMarkContent? FromField(string? instruction)
    {
        if (instruction == null) return null;
        var match = Regex.Match(instruction.Trim(), @"^XE\s+(""(?<entry>[^""]*)""|(?<entry>\S+))(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!match.Success) return null;
        var entry = match.Groups["entry"].Value.Trim();
        if (entry.Length == 0) return null;
        var see = Regex.Match(match.Groups["rest"].Value, @"\\t\s*""([^""]*)""");
        return new IndexMarkContent(entry, see.Success && see.Groups[1].Value.Trim().Length > 0 ? see.Groups[1].Value.Trim() : null);
    }

    /// <summary>Every index mark in the text, in order: its paragraph, its offset in the document, and the mark.</summary>
    public static IReadOnlyList<(int Paragraph, int Offset, IndexMarkContent Mark)> Marks(IReadOnlyList<Paragraph> paragraphs)
    {
        var marks = new List<(int, int, IndexMarkContent)>();
        var offset = 0;
        for (var i = 0; i < paragraphs.Count; i++)
        {
            var at = offset;
            foreach (var run in paragraphs[i].Runs)
            {
                if (run.IndexMark is { } mark) marks.Add((i, at, mark));
                at += run.Length;
            }
            offset += paragraphs[i].Length + 1;   // each paragraph's mark counts one, as GetText's newline
        }
        return marks;
    }

    /// <summary>Whether any paragraph holds an index mark.</summary>
    public static bool HasMarks(IReadOnlyList<Paragraph> paragraphs) => paragraphs.Any(p => p.Runs.Any(r => r.IsIndexMark));

    /// <summary>
    /// An index's lines, in Word's order: each entry once, its subentries
    /// indented under it, each listing the offsets of the marks for it (the
    /// editor turns them into pages) and its cross-references; with letter
    /// headings, a heading before each group with a new first letter.
    /// </summary>
    public static IReadOnlyList<IndexLine> Build(IReadOnlyList<Paragraph> paragraphs, bool letterHeadings = false)
    {
        var root = new Node("");
        foreach (var (_, offset, mark) in Marks(paragraphs))
        {
            var levels = mark.Levels;
            if (levels.Count == 0) continue;
            var node = root;
            foreach (var level in levels) node = node.Child(level);
            if (!string.IsNullOrWhiteSpace(mark.See)) { if (!node.Sees.Contains(mark.See!)) node.Sees.Add(mark.See!); }
            else node.Marks.Add(offset);
        }

        var lines = new List<IndexLine>();
        string? group = null;
        foreach (var main in root.Sorted())
        {
            if (letterHeadings)
            {
                var letter = char.ToUpperInvariant(main.Text[0]).ToString();
                if (group != letter) lines.Add(new IndexLine(0, group = letter, Array.Empty<int>(), Array.Empty<string>(), Heading: true));
            }
            Flatten(main, 1, lines);
        }
        return lines;
    }

    private static void Flatten(Node node, int level, List<IndexLine> lines)
    {
        lines.Add(new IndexLine(level, node.Text, node.Marks, node.Sees));
        foreach (var child in node.Sorted()) Flatten(child, level + 1, lines);
    }

    /// <summary>What an index looks like with no page numbers: for formats that have no pages (Markdown, HTML, plain text).</summary>
    public static IReadOnlyList<(int Level, string Text)> Plain(IReadOnlyList<Paragraph> paragraphs, IndexContent index) =>
        Build(paragraphs, index.LetterHeadings).Select(l => (l.Heading ? 0 : l.Level,
            l.Heading ? l.Text : l.Sees.Count > 0 ? l.Text + ". " + string.Join("; ", l.Sees) : l.Text)).ToList();

    private sealed class Node
    {
        public Node(string text) => Text = text;
        public string Text { get; }
        public List<int> Marks { get; } = new();
        public List<string> Sees { get; } = new();
        private readonly Dictionary<string, Node> _children = new(StringComparer.Ordinal);

        public Node Child(string text)
        {
            if (!_children.TryGetValue(text, out var child)) _children[text] = child = new Node(text);
            return child;
        }

        public IEnumerable<Node> Sorted() =>
            _children.Values.OrderBy(c => c.Text, Order).ThenBy(c => c.Text, StringComparer.Ordinal);
    }
}

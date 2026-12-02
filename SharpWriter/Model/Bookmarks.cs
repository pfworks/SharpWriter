using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>A bookmark and where it is: its text's offsets in GetText(), Length 0 for one at a point.</summary>
public sealed record BookmarkPlace(string Name, int Start, int Length)
{
    /// <summary>Word's hidden bookmarks are those named from an underscore (_Toc, _Ref, _GoBack).</summary>
    public bool Hidden => Name.StartsWith('_');
}

/// <summary>
/// Bookmarks (Phase 63), as Word's: a name for a stretch of text, or for a
/// point in it, to go to, link to and refer to. Kept on the text itself, as
/// comments are (<see cref="CharacterFormat.Bookmarks"/>): each character in
/// one carries its name, a point one is "&gt;name" on the character just after
/// it (or on the paragraph's mark), so a bookmark moves with its text, goes
/// with it when it is deleted, and comes back with undo; offsets still index
/// GetText(). A name is Word's: a letter first, then letters, digits and
/// underscores, forty at most; names are the same in either case.
/// </summary>
public static class Bookmarks
{
    public const int MaximumLength = 40;

    /// <summary>Why a name cannot be a bookmark's, or null when it can (Word's own rule and its word for breaking it).</summary>
    public static string? Problem(string name)
    {
        if (name.Length == 0) return "A bookmark needs a name.";
        if (name.Length > MaximumLength) return $"A bookmark name has at most {MaximumLength} characters.";
        if (!char.IsLetter(name[0])) return "Bookmark names begin with a letter.";
        if (!name.All(c => char.IsLetterOrDigit(c) || c == '_')) return "Bookmark names have only letters, numbers and underscores: no spaces.";
        return null;
    }

    public static IEnumerable<string> Tokens(string? tokens) =>
        string.IsNullOrEmpty(tokens) ? Enumerable.Empty<string>() : tokens.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string? Join(IEnumerable<string> tokens)
    {
        var list = tokens.Distinct(StringComparer.Ordinal).ToList();
        return list.Count == 0 ? null : string.Join(' ', list);
    }

    /// <summary>The tokens with a bookmark's taken away, whatever its case.</summary>
    public static string? Without(string? tokens, string name) =>
        Join(Tokens(tokens).Where(t => !string.Equals(t.TrimStart('>'), name, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The tokens with one added.</summary>
    public static string? With(string? tokens, string token) => Join(Tokens(tokens).Append(token));

    /// <summary>
    /// Every bookmark, by where it starts (Word's Location order): around
    /// text, its first stretch of characters with its name, marks included;
    /// at a point, where its "&gt;name" is.
    /// </summary>
    public static List<BookmarkPlace> All(TextDocument document)
    {
        var open = new Dictionary<string, (string Name, int Start, int End)>(StringComparer.OrdinalIgnoreCase);
        var done = new Dictionary<string, BookmarkPlace>(StringComparer.OrdinalIgnoreCase);
        var offset = 0;
        void At(int position, string? tokens)
        {
            var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var token in Tokens(tokens))
            {
                if (token.StartsWith('>'))
                {
                    var name = token[1..];
                    if (name.Length > 0 && !done.ContainsKey(name) && !open.ContainsKey(name)) done[name] = new BookmarkPlace(name, position, 0);
                    continue;
                }
                here.Add(token);
                if (done.ContainsKey(token)) continue;
                if (open.TryGetValue(token, out var stretch)) open[token] = (stretch.Name, stretch.Start, position + 1);
                else open[token] = (token, position, position + 1);
            }
            foreach (var name in open.Keys.Where(n => !here.Contains(n)).ToList())
            {
                var (shown, start, end) = open[name];
                done[name] = new BookmarkPlace(shown, start, end - start);
                open.Remove(name);
            }
        }
        foreach (var paragraph in document.Paragraphs)
        {
            var inner = offset;
            foreach (var run in paragraph.Runs)
            {
                for (var k = 0; k < run.Length; k++) At(inner + k, run.Format.Bookmarks);
                inner += run.Length;
            }
            offset += paragraph.Length;
            At(offset, paragraph.Format.MarkFormat?.Bookmarks);   // the paragraph's mark
            offset++;
        }
        foreach (var (name, start, end) in open.Values)
        {
            // A bookmark running to the end: its last mark is not text, so it stops before it.
            done[name] = new BookmarkPlace(name, start, Math.Min(end, document.Length) - start);
        }
        return done.Values.OrderBy(b => b.Start).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>A bookmark by name, either case; null when there is none.</summary>
    public static BookmarkPlace? Find(TextDocument document, string name) =>
        All(document).FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The document with a bookmark put on a stretch (or at a point, length
    /// 0), any other of that name taken away first, as Word moves a name
    /// added again. Not undoable here: the editor makes it one undo step.
    /// </summary>
    public static void Add(TextDocument document, string name, int start, int length)
    {
        Remove(document, name);
        start = Math.Clamp(start, 0, document.Length);
        length = Math.Clamp(length, 0, document.Length - start);
        if (length == 0)
        {
            Mark(document, start, t => With(t, ">" + name));
            return;
        }
        document.MapCharacterFormat(start, length, f => f with { Bookmarks = With(f.Bookmarks, name) });
        // The marks of the paragraphs it crosses carry it too, or it would stop at each.
        var (first, _) = document.Locate(start);
        var (last, _) = document.Locate(start + length);
        for (var p = first; p < last; p++)
            Mark(document, document.StartOfParagraph(p) + document.Paragraphs[p].Length, t => With(t, name));
    }

    /// <summary>Takes a bookmark away from all the text it was on; its text stays.</summary>
    public static void Remove(TextDocument document, string name)
    {
        document.MapCharacterFormat(0, document.Length, f => f.Bookmarks == null ? f : f with { Bookmarks = Without(f.Bookmarks, name) });
        for (var p = 0; p < document.Paragraphs.Count; p++)
            if (document.Paragraphs[p].Format.MarkFormat?.Bookmarks != null)
                Mark(document, document.StartOfParagraph(p) + document.Paragraphs[p].Length, t => Without(t, name));
    }

    /// <summary>A change to the tokens at one offset: a character's, or a paragraph's mark's where the offset is a paragraph's end.</summary>
    private static void Mark(TextDocument document, int offset, Func<string?, string?> change)
    {
        var (index, inner) = document.Locate(offset);
        var paragraph = document.Paragraphs[index];
        if (inner < paragraph.Length)
        {
            document.MapCharacterFormat(offset, 1, f => f with { Bookmarks = change(f.Bookmarks) });
            return;
        }
        var mark = paragraph.Format.MarkFormat ?? (paragraph.Runs.Count > 0 ? paragraph.Runs[^1].Format : CharacterFormat.Default);
        var start = document.StartOfParagraph(index);
        document.MapParagraphFormat(start, Math.Max(paragraph.Length, 0), f => f with { MarkFormat = mark with { Bookmarks = change(mark.Bookmarks) } });
    }

    /// <summary>
    /// The bookmarks text typed here is in: those of the character after it,
    /// as Word's (hidden Word, Selection.TypeText): typed at a bookmark's start
    /// or in it, the text joins it; at its end, not; at a point, the point
    /// stays before the text (the text carries the point too, and the first
    /// place with it is where the point is).
    /// </summary>
    public static CharacterFormat ForTyping(TextDocument document, int offset, CharacterFormat inherited)
    {
        var after = Join(TokensAt(document, offset));
        return inherited.Bookmarks == after ? inherited : inherited with { Bookmarks = after };
    }

    /// <summary>The bookmark tokens of the character at an offset (or the paragraph's mark there).</summary>
    private static List<string> TokensAt(TextDocument document, int offset)
    {
        var set = new List<string>();
        if (offset < 0 || offset >= document.Length) return set;
        var (index, inner) = document.Locate(offset);
        var paragraph = document.Paragraphs[index];
        string? tokens = null;
        if (inner >= paragraph.Length) tokens = paragraph.Format.MarkFormat?.Bookmarks;
        else
        {
            var at = 0;
            foreach (var run in paragraph.Runs)
            {
                if (inner < at + run.Length) { tokens = run.Format.Bookmarks; break; }
                at += run.Length;
            }
        }
        set.AddRange(Tokens(tokens));
        return set;
    }
}

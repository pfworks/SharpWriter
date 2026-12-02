using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>A Unicode block: "Arrows", 2190 to 21FF.</summary>
public sealed record UnicodeBlock(int Start, int End, string Name)
{
    public bool Contains(int codePoint) => codePoint >= Start && codePoint <= End;
}

/// <summary>
/// The characters Unicode names, and its blocks, for the symbol picker: read
/// from Assets/unicode-names.txt.gz (made by tools/unicode from the Unicode
/// Character Database). Names one character, lists a block's, and searches by
/// name words, by code (U+2192, 2192) or by the character itself.
/// </summary>
public sealed class UnicodeCatalog
{
    private readonly Dictionary<int, (string Name, string? OldName, string Category)> _named = new();
    private readonly List<(int Start, int End, string Category, string Prefix)> _ranges = new();
    private readonly List<UnicodeBlock> _blocks = new();
    private int[] _codes = Array.Empty<int>();

    public IReadOnlyList<UnicodeBlock> Blocks => _blocks;

    /// <summary>The version line the file begins with, as "Unicode 18.0.0".</summary>
    public string Version { get; private set; } = "";

    /// <summary>Reads the gzipped catalogue.</summary>
    public static UnicodeCatalog Load(Stream gzipped)
    {
        using var gzip = new GZipStream(gzipped, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return Parse(reader);
    }

    /// <summary>Reads the catalogue's text (see tools/unicode for its lines).</summary>
    public static UnicodeCatalog Parse(TextReader reader)
    {
        var catalog = new UnicodeCatalog();
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            if (line[0] == '#')
            {
                if (catalog.Version.Length == 0 && line.StartsWith("# Unicode ")) catalog.Version = line[2..].Split(',')[0];
                continue;
            }
            if (line[0] == '@')
            {
                var parts = line[1..].Split(' ', 3);
                catalog._blocks.Add(new UnicodeBlock(Hex(parts[0]), Hex(parts[1]), parts[2]));
                continue;
            }

            var first = line.IndexOf(' ');
            var second = line.IndexOf(' ', first + 1);
            var code = line[..first];
            var category = line[(first + 1)..second];
            var name = line[(second + 1)..];
            if (code.Contains(".."))
            {
                var bounds = code.Split("..");
                catalog._ranges.Add((Hex(bounds[0]), Hex(bounds[1]), category, name));
                continue;
            }
            var bar = name.IndexOf('|');
            catalog._named[Hex(code)] = bar < 0 ? (name, null, category) : (name[..bar], name[(bar + 1)..], category);
        }
        catalog._codes = catalog._named.Keys.OrderBy(c => c).ToArray();
        return catalog;
    }

    private static int Hex(string s) => int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>A character's name, as Unicode gives it ("RIGHTWARDS ARROW"); null when it has none here.</summary>
    public string? NameOf(int codePoint)
    {
        if (_named.TryGetValue(codePoint, out var entry)) return entry.Name;
        foreach (var range in _ranges)
            if (codePoint >= range.Start && codePoint <= range.End) return range.Prefix + codePoint.ToString("X4");
        return null;
    }

    /// <summary>Its general category ("Sm", "Lu"); null when unknown here.</summary>
    public string? CategoryOf(int codePoint)
    {
        if (_named.TryGetValue(codePoint, out var entry)) return entry.Category;
        foreach (var range in _ranges)
            if (codePoint >= range.Start && codePoint <= range.End) return range.Category;
        return null;
    }

    public bool IsAssigned(int codePoint) => NameOf(codePoint) != null;

    public UnicodeBlock? BlockOf(int codePoint) => _blocks.FirstOrDefault(b => b.Contains(codePoint));

    /// <summary>The block's characters that Unicode has assigned, in order.</summary>
    public IReadOnlyList<int> CharactersIn(UnicodeBlock block)
    {
        var result = new List<int>();
        foreach (var range in _ranges)
        {
            var from = Math.Max(range.Start, block.Start);
            var to = Math.Min(range.End, block.End);
            for (var c = from; c <= to; c++) result.Add(c);
        }
        var at = Array.BinarySearch(_codes, block.Start);
        if (at < 0) at = ~at;
        for (; at < _codes.Length && _codes[at] <= block.End; at++) result.Add(_codes[at]);
        if (result.Count > 0 && _ranges.Count > 0) result.Sort();
        return result;
    }

    /// <summary>
    /// Characters for what someone typed: a code (U+2192, 2192, 0x2192), the
    /// character itself, or words each of which begins a word of the name (or
    /// of its Unicode 1.0 name). Best first: the code or character, a name
    /// that is the words exactly, one that starts with them, then the shortest names.
    /// </summary>
    public IReadOnlyList<int> Search(string query, int limit = 500)
    {
        var results = new List<int>();
        var text = query.Trim();
        if (text.Length == 0 || limit <= 0) return results;

        // A code.
        var hex = text.StartsWith("U+", StringComparison.OrdinalIgnoreCase) ? text[2..]
                : text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..]
                : text;
        if (hex.Length is >= 2 and <= 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code) &&
            code <= 0x10FFFF && IsAssigned(code))
            results.Add(code);

        // The character itself (one, perhaps a surrogate pair).
        if (SingleCodePoint(text) is { } typed && IsAssigned(typed) && !results.Contains(typed))
            results.Add(typed);

        var words = text.ToUpperInvariant().Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return results;
        var upper = string.Join(" ", words);

        var found = new List<(int Code, int Rank, int Length)>();
        foreach (var (c, entry) in _named)
        {
            var rank = Rank(entry.Name, words, upper);
            // The old name counts a little less (and MaxValue, no match, must not wrap round).
            if (entry.OldName != null && Rank(entry.OldName, words, upper) is var old and < int.MaxValue) rank = Math.Min(rank, old + 1);
            if (rank < int.MaxValue && !results.Contains(c)) found.Add((c, rank, entry.Name.Length));
        }
        results.AddRange(found.OrderBy(f => f.Rank).ThenBy(f => f.Code > 0xFFFF).ThenBy(f => f.Length).ThenBy(f => f.Code).Select(f => f.Code));
        return results.Count > limit ? results.GetRange(0, limit) : results;
    }

    /// <summary>
    /// How well a name matches, best 0: the words exactly; each a whole word
    /// of it; the name starting with the letters; each beginning some word of
    /// it. MaxValue: no match. Whole words come first, so "arrow" finds the
    /// arrows before ARROWHEAD; then (in Search) the basic plane, which fonts
    /// have, and the shortest names: UPWARDS ARROW before ARROW POINTING UPWARDS THEN NORTH WEST.
    /// </summary>
    private static int Rank(string name, string[] words, string upper)
    {
        if (name == upper) return 0;
        var nameWords = name.Split(' ', '-');
        var whole = true;
        foreach (var word in words)
        {
            if (nameWords.Contains(word)) continue;
            if (!nameWords.Any(w => w.StartsWith(word, StringComparison.Ordinal))) return int.MaxValue;
            whole = false;
        }
        if (whole) return 1;
        return name.StartsWith(upper, StringComparison.Ordinal) ? 2 : 3;
    }

    /// <summary>The code point a string is when it is one character (or one surrogate pair); null otherwise.</summary>
    public static int? SingleCodePoint(string text) =>
        text.Length == 1 && !char.IsSurrogate(text[0]) ? text[0]
        : text.Length == 2 && char.IsSurrogatePair(text[0], text[1]) ? char.ConvertToUtf32(text[0], text[1])
        : null;

    /// <summary>"RIGHTWARDS ARROW" as "Rightwards Arrow", for showing; a CJK or other code-named one keeps its code.</summary>
    public static string TitleCase(string name) =>
        string.Join(" ", name.Split(' ').Select(word => string.Join("-", word.Split('-').Select(part =>
            part.Length <= 1 || part == "CJK" || part.Any(char.IsDigit) && part.All(Uri.IsHexDigit)
                ? part
                : part[0] + part[1..].ToLowerInvariant()))));
}

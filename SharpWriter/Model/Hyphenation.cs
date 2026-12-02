using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// A document's hyphenation (Phase 55), as Word's Hyphenation Options:
/// whether words are broken at the end of lines automatically, whether words
/// in capitals are too, how much room a line may leave before a word is broken
/// (the zone), and how many lines in a row may end in a hyphen. Word keeps it
/// for the whole document.
/// </summary>
public sealed record HyphenationSettings
{
    public static readonly HyphenationSettings Default = new();

    /// <summary>Word's "Automatically hyphenate document"; off unless turned on, as Word's.</summary>
    public bool Automatic { get; init; }

    /// <summary>Word's "Hyphenate words in CAPS": on to begin with, as Word's.</summary>
    public bool Caps { get; init; } = true;

    /// <summary>Word's hyphenation zone, in points: a line leaving less room than this at its end has no word broken. Word's quarter inch.</summary>
    public double Zone { get; init; } = 18;

    /// <summary>Word's "Limit consecutive hyphens to"; 0 for no limit.</summary>
    public int ConsecutiveLimit { get; init; }

    public HyphenationSettings Sanitized() => this with
    {
        Zone = Math.Clamp(Zone, 0, 1584),
        ConsecutiveLimit = Math.Clamp(ConsecutiveLimit, 0, 32767),
    };
}

/// <summary>
/// Where English words may be broken, by Frank Liang's method as TeX uses it,
/// with TeX's American English patterns (hyph-en-us, Gerard D.C. Kuiken's;
/// Assets/hyph-en-us.txt keeps their notice) and TeX's minimums: two letters
/// before a break, three after.
/// </summary>
public sealed class Hyphenator
{
    /// <summary>The fewest letters before a break and after it: TeX's for English, 2 and 3.</summary>
    public const int LeftMin = 2, RightMin = 3;

    private readonly Dictionary<string, byte[]> _patterns = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int[]> _exceptions = new(StringComparer.Ordinal);
    private int _longest;

    private static readonly Lazy<Hyphenator> _english = new(() =>
    {
        using var stream = typeof(Hyphenator).Assembly.GetManifestResourceStream("SharpWriter.hyph-en-us.txt")
                           ?? throw new InvalidOperationException("The hyphenation patterns are not in the program.");
        using var reader = new StreamReader(stream);
        return new Hyphenator(reader);
    });

    /// <summary>American English, from the patterns in the program.</summary>
    public static Hyphenator English => _english.Value;

    /// <summary>Patterns and exceptions from a file as Assets/hyph-en-us.txt has them: "%" lines are notes, "% exceptions" starts the words with their hyphens.</summary>
    public Hyphenator(TextReader reader)
    {
        var exceptions = false;
        for (var line = reader.ReadLine(); line != null; line = reader.ReadLine())
        {
            line = line.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('%'))
            {
                if (line.Equals("% exceptions", StringComparison.Ordinal)) exceptions = true;
                continue;
            }
            if (exceptions) AddException(line);
            else AddPattern(line);
        }
    }

    /// <summary>A pattern, "a1b2c": its letters, and the number between each pair (0 where none is written).</summary>
    private void AddPattern(string pattern)
    {
        var letters = new System.Text.StringBuilder();
        var values = new List<byte> { 0 };
        foreach (var c in pattern)
        {
            if (char.IsDigit(c)) values[^1] = (byte)(c - '0');
            else
            {
                letters.Append(c);
                values.Add(0);
            }
        }
        var key = letters.ToString();
        _patterns[key] = values.ToArray();
        _longest = Math.Max(_longest, key.Length);
    }

    private void AddException(string word)
    {
        var points = new List<int>();
        var letters = 0;
        foreach (var c in word)
        {
            if (c == '-') points.Add(letters);
            else letters++;
        }
        _exceptions[word.Replace("-", "")] = points.ToArray();
    }

    /// <summary>
    /// The places in <paramref name="word"/> where it may be broken: each the
    /// number of letters before the break, in order. None for a word with
    /// anything but the letters a to z in it, or too short to break.
    /// </summary>
    public IReadOnlyList<int> Points(string word)
    {
        if (word.Length < LeftMin + RightMin || !word.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z')) return Array.Empty<int>();
        var lower = word.ToLowerInvariant();
        if (_exceptions.TryGetValue(lower, out var known)) return known.Where(p => p >= LeftMin && lower.Length - p >= RightMin).ToArray();

        var text = "." + lower + ".";
        var values = new byte[text.Length + 1];
        for (var start = 0; start < text.Length; start++)
            for (var length = 1; length <= _longest && start + length <= text.Length; length++)
                if (_patterns.TryGetValue(text.Substring(start, length), out var pattern))
                    for (var k = 0; k < pattern.Length; k++)
                        values[start + k] = Math.Max(values[start + k], pattern[k]);

        // values[i] sits before text[i]: a break after the word's p-th letter is before text[p + 1].
        var points = new List<int>();
        for (var p = LeftMin; p <= lower.Length - RightMin; p++)
            if (values[p + 1] % 2 == 1) points.Add(p);
        return points;
    }

    /// <summary>The word with its breaks shown: "hy-phen-ation". For checks and the manual.</summary>
    public string Show(string word)
    {
        var points = Points(word);
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < word.Length; i++)
        {
            if (points.Contains(i)) sb.Append('-');
            sb.Append(word[i]);
        }
        return sb.ToString();
    }
}

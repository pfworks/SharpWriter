using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SharpWriter.Model;

/// <summary>A word's part of speech, as the thesaurus labels a meaning.</summary>
public enum WordClass { Noun, Verb, Adjective, Adverb }

/// <summary>One meaning of a word: Word's label for it (its first synonym), its class, WordNet's definition, its synonyms.</summary>
public sealed record Meaning(string Label, WordClass Class, string Gloss, IReadOnlyList<string> Synonyms)
{
    /// <summary>As Word's Thesaurus pane heads a meaning: "content (adj.)".</summary>
    public string Heading => Label + " (" + Thesaurus.Abbreviation(Class) + ")";
}

/// <summary>What the thesaurus has for a word: its meanings, most used first, and its antonyms.</summary>
public sealed record ThesaurusEntry(string Word, IReadOnlyList<Meaning> Meanings, IReadOnlyList<string> Antonyms);

/// <summary>
/// The thesaurus (Phase 59), from Princeton WordNet 3.0, as Word's Thesaurus
/// gives it: a word's meanings, each headed by its first synonym and its part
/// of speech, the synonyms of each (WordNet's synset, an adjective's similar
/// words, a noun's or verb's broader terms where it has few of its own), and
/// antonyms. A word looked up in an inflected form ("ran", "houses",
/// "running", "bigger") is found by WordNet's rules and exceptions, and its
/// synonyms come back in the same form ("sprinted", "homes"), as Word's do.
/// </summary>
public sealed class Thesaurus
{
    private readonly struct Synset
    {
        public readonly WordClass Class;
        public readonly string[] Words;
        public readonly int[] Similar;
        public readonly int[] Broader;
        public readonly string Gloss;

        public Synset(WordClass type, string[] words, int[] similar, int[] broader, string gloss) =>
            (Class, Words, Similar, Broader, Gloss) = (type, words, similar, broader, gloss);
    }

    private sealed record Sense(WordClass Class, int[] Synsets, string[] Antonyms, int Tagged);

    private readonly List<Synset> _synsets = new();
    private readonly Dictionary<string, List<Sense>> _words = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(WordClass, string), List<string>> _irregular = new();          // form: bases
    private readonly Dictionary<(WordClass, string), List<string>> _irregularForms = new();     // base: forms
    private string[] _sorted = Array.Empty<string>();

    /// <summary>The thesaurus's data as #Writer carries it (SharpWriter.thesaurus-en.gz), read once, the first time it is wanted.</summary>
    public static Task<Thesaurus?> Shared => _shared.Value;

    private static readonly Lazy<Task<Thesaurus?>> _shared = new(() => Task.Run(() =>
    {
        using var stream = typeof(Thesaurus).Assembly.GetManifestResourceStream("SharpWriter.thesaurus-en.gz");
        return stream == null ? null : Load(stream);
    }));

    /// <summary>The thesaurus from its data, gzipped, as tools/wordnet writes it.</summary>
    public static Thesaurus Load(Stream gzipped)
    {
        var t = new Thesaurus();
        using var reader = new StreamReader(new GZipStream(gzipped, CompressionMode.Decompress), Encoding.UTF8);
        static int[] Numbers(string s) => s.Length == 0 ? Array.Empty<int>() : s.Split(',').Select(int.Parse).ToArray();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length < 2 || line[1] != '\t') continue;
            var f = line.Split('\t');
            switch (line[0])
            {
                case 'S':
                    t._synsets.Add(new Synset(ClassOf(f[1][0]), f[2].Split('|'), Numbers(f[3]), Numbers(f[4]), f[5]));
                    break;
                case 'W':
                    if (!t._words.TryGetValue(f[1], out var senses)) t._words[f[1]] = senses = new List<Sense>();
                    senses.Add(new Sense(ClassOf(f[2][0]), Numbers(f[3]), f[4].Length == 0 ? Array.Empty<string>() : f[4].Split('|'), f.Length > 5 ? int.Parse(f[5]) : 0));
                    break;
                case 'X':
                    var type = ClassOf(f[1][0]);
                    Add(t._irregular, (type, f[2].ToLowerInvariant()), f[3]);
                    Add(t._irregularForms, (type, f[3].ToLowerInvariant()), f[2]);
                    break;
            }
        }
        t._sorted = t._words.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        return t;
    }

    private static void Add(Dictionary<(WordClass, string), List<string>> map, (WordClass, string) key, string value)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = new List<string>();
        if (!list.Contains(value)) list.Add(value);
    }

    private static WordClass ClassOf(char pos) => pos switch { 'v' => WordClass.Verb, 'a' => WordClass.Adjective, 'r' => WordClass.Adverb, _ => WordClass.Noun };

    /// <summary>Word's abbreviations: n., v., adj., adv.</summary>
    public static string Abbreviation(WordClass type) => type switch
    {
        WordClass.Verb => "v.", WordClass.Adjective => "adj.", WordClass.Adverb => "adv.", _ => "n.",
    };

    /// <summary>How many words it knows.</summary>
    public int Count => _words.Count;

    // ---- looking up ---------------------------------------------------------------

    /// <summary>The form a word was looked up in, which its synonyms are put into.</summary>
    public enum Form { Base, Plural, ThirdPerson, Past, Gerund, Comparative, Superlative }

    /// <summary>What a word is, as WordNet's morphology finds it: its base forms, their class, the form it is in.</summary>
    private IEnumerable<(string Base, WordClass Class, Form Form)> Bases(string word)
    {
        var w = word.ToLowerInvariant();
        var found = new List<(string, WordClass, Form)>();
        void Try(string b, WordClass type, Form form)
        {
            if (b.Length == 0 || !_words.TryGetValue(b, out var senses) || !senses.Any(s => s.Class == type)) return;
            if (form != Form.Base && b.Equals(w, StringComparison.OrdinalIgnoreCase)) return;
            if (!found.Any(x => x.Item1.Equals(b, StringComparison.OrdinalIgnoreCase) && x.Item2 == type)) found.Add((b, type, form));
        }
        foreach (var type in Enum.GetValues<WordClass>()) Try(w, type, Form.Base);

        foreach (var type in Enum.GetValues<WordClass>())
            if (_irregular.TryGetValue((type, w), out var bases))
                foreach (var b in bases)
                    Try(b, type, type switch
                    {
                        WordClass.Noun => Form.Plural,
                        WordClass.Verb => w.EndsWith("ing") ? Form.Gerund : w.EndsWith("s") && !b.EndsWith("s") ? Form.ThirdPerson : Form.Past,
                        WordClass.Adjective or WordClass.Adverb => w.EndsWith("st") ? Form.Superlative : Form.Comparative,
                        _ => Form.Base,
                    });

        // WordNet's detachment rules, and a doubled consonant undone (running, bigger).
        void Rules(WordClass type, Form form, params (string Suffix, string Ending)[] rules)
        {
            foreach (var (suffix, ending) in rules)
            {
                if (!w.EndsWith(suffix) || w.Length <= suffix.Length + 1) continue;
                var stem = w[..^suffix.Length];
                Try(stem + ending, type, form);
                if (ending.Length == 0 && stem.Length > 2 && stem[^1] == stem[^2] && !"aeiou".Contains(stem[^1])) Try(stem[..^1], type, form);
            }
        }
        Rules(WordClass.Noun, Form.Plural, ("ses", "s"), ("xes", "x"), ("zes", "z"), ("ches", "ch"), ("shes", "sh"), ("men", "man"), ("ies", "y"), ("s", ""));
        Rules(WordClass.Verb, Form.ThirdPerson, ("ies", "y"), ("es", "e"), ("es", ""), ("s", ""));
        Rules(WordClass.Verb, Form.Past, ("ied", "y"), ("ed", "e"), ("ed", ""));
        Rules(WordClass.Verb, Form.Gerund, ("ying", "ie"), ("ing", "e"), ("ing", ""));
        Rules(WordClass.Adjective, Form.Comparative, ("ier", "y"), ("er", "e"), ("er", ""));
        Rules(WordClass.Adjective, Form.Superlative, ("iest", "y"), ("est", "e"), ("est", ""));
        return found;
    }

    /// <summary>What the thesaurus has for a word, or null when it has nothing.</summary>
    public ThesaurusEntry? Lookup(string word)
    {
        var w = word.Trim().Trim('.', ',', ';', ':', '!', '?', '"', '\'', '’', '“', '”', '(', ')');
        if (w.Length == 0) return null;
        var bases = Bases(w).ToList();
        if (bases.Count == 0) return null;

        // The word as it is first, then as an inflected form; each class by how much it is used.
        var ordered = bases
            .Select(b => (b.Base, b.Class, b.Form, Sense: _words[b.Base].First(s => s.Class == b.Class)))
            .OrderBy(b => b.Form == Form.Base ? 0 : 1).ThenByDescending(b => b.Sense.Tagged).ThenByDescending(b => b.Sense.Synsets.Length)
            .ToList();

        var groups = new List<List<Meaning>>();
        var seen = new List<IReadOnlyList<string>>();
        var antonyms = new List<string>();
        foreach (var (lemma, type, form, sense) in ordered)
        {
            var group = new List<Meaning>();
            foreach (var number in sense.Synsets)
            {
                var synonyms = Synonyms(number, lemma).Select(s => Inflect(s, type, form)).Distinct(StringComparer.OrdinalIgnoreCase)
                                                      .Where(s => !s.Equals(w, StringComparison.OrdinalIgnoreCase))
                                                      // Single words first, phrases after, as Word lists them ("..., in high spirits, on cloud nine").
                                                      .OrderBy(s => s.Contains(' ') ? 1 : 0).Take(MaximumSynonyms).ToList();
                if (synonyms.Count == 0) continue;
                // One meaning with the same words as another is the same meaning, for choosing a word.
                if (seen.Any(m => m.SequenceEqual(synonyms, StringComparer.OrdinalIgnoreCase))) continue;
                seen.Add(synonyms);
                // Headed, as Word's are, by a word: its first one alone, else its first phrase.
                group.Add(new Meaning(synonyms.FirstOrDefault(s => !s.Contains(' ')) ?? synonyms[0], type, _synsets[number].Gloss, synonyms));
            }
            groups.Add(group);
            foreach (var a in sense.Antonyms.Select(a => Inflect(a, type, form)))
                if (!antonyms.Contains(a, StringComparer.OrdinalIgnoreCase)) antonyms.Add(a);
        }

        // Each part of speech its share first (run: its nouns as well as its many verbs), then the rest, most used first.
        var share = Math.Max(4, MaximumMeanings / Math.Max(1, groups.Count(g => g.Count > 0)));
        var chosen = new HashSet<Meaning>(groups.SelectMany(g => g.Take(share)));
        foreach (var extra in groups.SelectMany(g => g.Skip(share)))
        {
            if (chosen.Count >= MaximumMeanings) break;
            chosen.Add(extra);
        }
        var meanings = groups.SelectMany(g => g).Where(chosen.Contains).Take(MaximumMeanings).ToList();
        return meanings.Count == 0 && antonyms.Count == 0 ? null : new ThesaurusEntry(w, meanings, antonyms);
    }

    /// <summary>At most so many meanings (Word shows about a dozen) and so many words a meaning.</summary>
    public const int MaximumMeanings = 24, MaximumSynonyms = 20;

    /// <summary>
    /// A meaning's words: its synset's others; an adjective's similar ones and
    /// a verb's also-see; and, while there are fewer than three, its broader terms.
    /// </summary>
    private IEnumerable<string> Synonyms(int number, string lemma)
    {
        var s = _synsets[number];
        var words = new List<string>();
        // The word's own forms are not other words for it (good: better, best).
        var own = _irregularForms.TryGetValue((s.Class, lemma.ToLowerInvariant()), out var forms) ? forms : new List<string>();
        void Take(IEnumerable<string> more)
        {
            foreach (var m in more)
                if (!m.Equals(lemma, StringComparison.OrdinalIgnoreCase) && !own.Contains(m, StringComparer.OrdinalIgnoreCase) &&
                    !words.Contains(m, StringComparer.OrdinalIgnoreCase)) words.Add(m);
        }
        Take(s.Words);
        if (s.Class == WordClass.Adjective)
            foreach (var similar in s.Similar) Take(_synsets[similar].Words);
        if (words.Count < 3) foreach (var broader in s.Broader) Take(_synsets[broader].Words);
        // A verb's also-see words are looser than its broader terms: only where it still has few.
        if (s.Class == WordClass.Verb && words.Count < 3)
            foreach (var similar in s.Similar) Take(_synsets[similar].Words);
        return words;
    }

    /// <summary>Words near a word alphabetically, for one the thesaurus does not have (Word's Alphabetical List).</summary>
    public IReadOnlyList<string> Nearby(string word, int count = 12)
    {
        if (_sorted.Length == 0) return Array.Empty<string>();
        var at = Array.BinarySearch(_sorted, word.Trim(), StringComparer.OrdinalIgnoreCase);
        if (at < 0) at = ~at;
        var from = Math.Clamp(at - count / 2, 0, Math.Max(0, _sorted.Length - count));
        return _sorted.Skip(from).Take(count).ToList();
    }

    // ---- putting a synonym into the word's form -------------------------------------

    /// <summary>A synonym in the form the word was in; a phrase as it is, as Word leaves "take part".</summary>
    public string Inflect(string word, WordClass type, Form form)
    {
        if (form == Form.Base || word.Contains(' ') || word.Contains('-') || word.Any(char.IsUpper) && type == WordClass.Noun) return word;
        var irregular = _irregularForms.TryGetValue((type, word.ToLowerInvariant()), out var forms) ? forms : null;
        if (type == WordClass.Verb && word.Equals("be", StringComparison.OrdinalIgnoreCase))
            return form switch { Form.ThirdPerson => "is", Form.Past => "was", Form.Gerund => "being", _ => word };
        // Verbs whose past is themselves, which WordNet's exceptions leave out (spread, not "spreaded").
        if (type == WordClass.Verb && form == Form.Past && SamePast.Contains(word)) return word;
        switch (form)
        {
            case Form.Plural:
                return irregular?.FirstOrDefault() ?? Suffixed(word, "s");
            case Form.ThirdPerson:
                return irregular?.FirstOrDefault(f => f.EndsWith("s")) ?? Suffixed(word, "s");
            case Form.Past:
                // Of the irregular forms, the past rather than the participle (ran, not run; went, not gone).
                var past = irregular?.Where(f => !f.EndsWith("ing") && !(f.EndsWith("s") && !word.EndsWith("s")) && !Participle(f)).ToList();
                if (past is { Count: > 0 }) return past[0];
                // Only a participle (overflown): the past is regular (overflowed).
                return Suffixed(word, "ed");
            case Form.Gerund:
                return irregular?.FirstOrDefault(f => f.EndsWith("ing")) ?? Suffixed(word, "ing");
            case Form.Comparative or Form.Superlative:
                var degree = form == Form.Comparative ? "er" : "est";
                // Already a comparative or a "-ish" (larger, biggish): left as it is.
                if (word.EndsWith("er") || word.EndsWith("est") || word.EndsWith("ish")) return word;
                if (irregular?.FirstOrDefault(f => form == Form.Comparative ? !f.EndsWith("st") : f.EndsWith("st")) is { } more) return more;
                // "more beautiful": a long word is left as it is, as Word leaves "beneficial".
                return Syllables(word) <= 2 ? Suffixed(word, degree) : word;
            default:
                return word;
        }
    }

    /// <summary>A past participle by its look (gone, taken, flown, worn, begun), told from a past (went, took, ran).</summary>
    private static bool Participle(string form) =>
        new[] { "en", "wn", "ne", "rn", "un" }.Any(form.EndsWith) && !form.EndsWith("ran", StringComparison.OrdinalIgnoreCase);

    private static readonly HashSet<string> SamePast = new(StringComparer.OrdinalIgnoreCase)
    {
        "bet", "bid", "broadcast", "burst", "cast", "cost", "cut", "fit", "forecast", "hit", "hurt", "let", "put", "quit", "read",
        "rid", "set", "shed", "shut", "slit", "split", "spread", "thrust", "upset", "wed", "wet", "offset", "outcast", "overcast",
    };

    private static bool Vowel(char c) => "aeiou".Contains(char.ToLowerInvariant(c));

    private static int Syllables(string word)
    {
        var count = 0;
        var previous = false;
        foreach (var c in word.ToLowerInvariant())
        {
            var vowel = Vowel(c) || c == 'y';
            if (vowel && !previous) count++;
            previous = vowel;
        }
        if (word.EndsWith("e", StringComparison.OrdinalIgnoreCase) && count > 1 && !word.EndsWith("le", StringComparison.OrdinalIgnoreCase)) count--;
        return Math.Max(1, count);
    }

    /// <summary>English's spelling rules for adding -s, -ed, -ing, -er and -est.</summary>
    public static string Suffixed(string word, string suffix)
    {
        var w = word;
        var last = char.ToLowerInvariant(w[^1]);
        var consonantY = last == 'y' && w.Length > 1 && !Vowel(w[^2]);
        switch (suffix)
        {
            case "s":
                if (w.EndsWith("s") || w.EndsWith("x") || w.EndsWith("z") || w.EndsWith("ch") || w.EndsWith("sh") || (last == 'o' && w.Length > 1 && !Vowel(w[^2]))) return w + "es";
                return consonantY ? w[..^1] + "ies" : w + "s";
            case "ing":
                if (w.EndsWith("ie")) return w[..^2] + "ying";
                if (last == 'e' && !w.EndsWith("ee") && !w.EndsWith("ye") && !w.EndsWith("oe") && w.Length > 2) return w[..^1] + "ing";
                return (Doubles(w) ? w + w[^1] : w) + "ing";
            default:   // ed, er, est: a final e takes only d, r, st
                if (last == 'e') return w + suffix[1..];
                if (consonantY) return w[..^1] + "i" + suffix;
                return (Doubles(w) ? w + w[^1] : w) + suffix;
        }
    }

    /// <summary>A short word ending consonant, vowel, consonant doubles its last letter (run, running; big, bigger).</summary>
    private static bool Doubles(string w) =>
        w.Length >= 3 && Syllables(w) == 1 && !Vowel(w[^1]) && !"wxy".Contains(char.ToLowerInvariant(w[^1])) && Vowel(w[^2]) && !Vowel(w[^3]);

    /// <summary>A synonym put in for a word in the word's capitals: "Happy" for "Content", "HAPPY" for "CONTENT".</summary>
    public static string MatchCase(string original, string replacement)
    {
        if (replacement.Length == 0 || original.Length == 0) return replacement;
        var letters = original.Where(char.IsLetter).ToList();
        if (letters.Count > 1 && letters.All(char.IsUpper)) return replacement.ToUpperInvariant();
        if (char.IsUpper(original[0]) && char.IsLower(replacement[0])) return char.ToUpperInvariant(replacement[0]) + replacement[1..];
        return replacement;
    }
}

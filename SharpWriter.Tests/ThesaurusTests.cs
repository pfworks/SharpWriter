using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// The thesaurus (Phase 59): WordNet's meanings, as Word's Thesaurus gives
/// them, a word's inflected form found and its synonyms put in that form.
/// Fixtures/word-thesaurus.txt is what Word's own thesaurus said for the same
/// words; Word's is Microsoft's own, so the words are held to sharing a good
/// part of it, not to being it.
/// </summary>
public class ThesaurusTests
{
    static readonly Thesaurus T = Thesaurus.Shared.Result!;

    static List<string> All(string word) => T.Lookup(word)!.Meanings.SelectMany(m => m.Synonyms).ToList();

    [Fact]
    public void Loads_wordnet()
    {
        Assert.True(T.Count > 140_000, T.Count.ToString());
    }

    [Fact]
    public void Meanings_are_headed_as_words_with_their_part_of_speech()
    {
        var happy = T.Lookup("happy")!;
        Assert.Equal("cheerful (adj.)", happy.Meanings[0].Heading);
        Assert.Equal("enjoying or showing or marked by joy or pleasure", happy.Meanings[0].Gloss);
        // Word's first meaning of happy is content, contented, pleased, glad, joyful, cheerful...
        foreach (var word in new[] { "content", "contented", "glad", "joyful", "cheerful", "blissful" }) Assert.Contains(word, happy.Meanings[0].Synonyms);
        Assert.Equal(new[] { "unhappy" }, happy.Antonyms);
        Assert.Equal(new[] { "slowly" }, T.Lookup("quickly")!.Antonyms);   // as Word's
        Assert.Contains("small", T.Lookup("big")!.Antonyms);
    }

    [Fact]
    public void Every_part_of_speech_has_its_share()
    {
        var run = T.Lookup("run")!;
        Assert.True(run.Meanings.Count <= Thesaurus.MaximumMeanings);
        Assert.Contains(run.Meanings, m => m.Class == WordClass.Verb);
        Assert.Contains(run.Meanings, m => m.Class == WordClass.Noun);
        Assert.Equal(WordClass.Adjective, T.Lookup("good")!.Meanings[0].Class);
        Assert.Contains("put together", All("set up"));
    }

    [Theory]
    [InlineData("ran", "hurried", "went", "flowed", "operated")]           // Word: hurried, went, flowed, operated
    [InlineData("running", "operating", "flowing", "going", "hurrying")]   // Word: operating, flowing, going, hurrying
    [InlineData("houses", "homes", "dwellings", "families", "buildings")]  // Word: homes, dwellings, families, buildings
    [InlineData("runs", "hurries", "flows", "goes", "operates")]
    [InlineData("bigger", "larger", "louder", "prominent", "worse")]
    public void An_inflected_word_finds_synonyms_in_its_form(string word, params string[] expected)
    {
        var all = All(word);
        foreach (var e in expected) Assert.Contains(e, all);
        Assert.DoesNotContain("largerer", all);
    }

    [Fact]
    public void Not_found_offers_words_nearby()
    {
        Assert.Null(T.Lookup("xyzzyq"));   // nor has Word
        var near = T.Lookup("thinkk") == null ? T.Nearby("thinkk") : Array.Empty<string>();
        Assert.Contains("thinking", near);
        Assert.NotNull(T.Lookup("Happy!"));   // punctuation and capitals do not matter
    }

    [Theory]
    [InlineData("word-thesaurus.txt")]
    [InlineData("word-thesaurus-2.txt")]
    public void Shares_a_good_part_of_words(string fixture)
    {
        // Every word Word knows, ours knows too, sharing at least two of Word's words; and a fifth of all Word's (a quarter across both probes).
        string? word = null;
        var words = new List<string>();
        var report = new List<string>();
        int shares = 0, total = 0;
        void Check()
        {
            if (word == null) return;
            var distinct = words.Distinct().ToList();
            var ours = T.Lookup(word)?.Meanings.SelectMany(m => m.Synonyms).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>();
            if (distinct.Count == 0) { Assert.Empty(ours); return; }
            var shared = distinct.Count(ours.Contains);
            (shares, total) = (shares + shared, total + distinct.Count);
            report.Add($"{word} {shared}/{distinct.Count}");
            Assert.True(ours.Count > 0 && shared >= Math.Min(2, distinct.Count), string.Join("; ", report));
            Console.WriteLine($"thesaurus vs Word: {word} {shared}/{distinct.Count}");
        }
        foreach (var line in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture)))
        {
            if (line.StartsWith("== ")) { Check(); word = line[3..line.IndexOf(" :")]; words.Clear(); continue; }
            var colon = line.IndexOf("]: ");
            if (colon > 0) words.AddRange(line[(colon + 3)..].Split(", "));
        }
        Check();
        Assert.True(shares * 5 >= total, $"{shares}/{total}");
    }

    [Theory]
    [InlineData("go", "s", "goes")]
    [InlineData("hurry", "s", "hurries")]
    [InlineData("hurry", "ed", "hurried")]
    [InlineData("stop", "ed", "stopped")]
    [InlineData("visit", "ed", "visited")]
    [InlineData("move", "ed", "moved")]
    [InlineData("move", "ing", "moving")]
    [InlineData("die", "ing", "dying")]
    [InlineData("see", "ing", "seeing")]
    [InlineData("run", "ing", "running")]
    [InlineData("big", "er", "bigger")]
    [InlineData("nice", "est", "nicest")]
    [InlineData("happy", "er", "happier")]
    [InlineData("church", "s", "churches")]
    [InlineData("day", "s", "days")]
    public void Spelling_rules(string word, string suffix, string expected) => Assert.Equal(expected, Thesaurus.Suffixed(word, suffix));

    [Theory]
    [InlineData(WordClass.Verb, Thesaurus.Form.Past, "go", "went")]
    [InlineData(WordClass.Verb, Thesaurus.Form.Past, "take", "took")]
    [InlineData(WordClass.Verb, Thesaurus.Form.Past, "spread", "spread")]
    [InlineData(WordClass.Verb, Thesaurus.Form.Past, "overflow", "overflowed")]
    [InlineData(WordClass.Verb, Thesaurus.Form.Past, "be", "was")]
    [InlineData(WordClass.Verb, Thesaurus.Form.Past, "take part", "take part")]   // a phrase as it is, as Word's
    [InlineData(WordClass.Noun, Thesaurus.Form.Plural, "child", "children")]
    [InlineData(WordClass.Noun, Thesaurus.Form.Plural, "home", "homes")]
    [InlineData(WordClass.Adjective, Thesaurus.Form.Comparative, "good", "better")]
    [InlineData(WordClass.Adjective, Thesaurus.Form.Superlative, "good", "best")]
    [InlineData(WordClass.Adjective, Thesaurus.Form.Comparative, "beneficial", "beneficial")]   // as Word leaves it
    public void Inflections(WordClass type, Thesaurus.Form form, string word, string expected) => Assert.Equal(expected, T.Inflect(word, type, form));

    [Theory]
    [InlineData("Happy", "content", "Content")]
    [InlineData("HAPPY", "content", "CONTENT")]
    [InlineData("happy", "content", "content")]
    [InlineData("happy", "Caesar", "Caesar")]
    public void Case_is_matched(string original, string replacement, string expected) => Assert.Equal(expected, Thesaurus.MatchCase(original, replacement));
}

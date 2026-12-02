using System;
using System.Collections.Generic;
using System.Linq;
using SharpWriter.Model;

namespace SharpWriter.Spelling;

/// <summary>
/// Spell checking for a document: what to check, what to ignore, and what not
/// to re-check.
///
/// The backend does the linguistic work; this decides which text reaches it,
/// filters out things that only look like misspellings, and caches results per
/// paragraph so typing in one paragraph does not re-check the whole document.
/// </summary>
public sealed class SpellCheckService
{
    private readonly ISpellCheckProvider _provider;

    /// <summary>Results keyed by paragraph text: unchanged paragraphs are free.</summary>
    private readonly Dictionary<string, IReadOnlyList<SpellError>> _cache = new();
    private const int CacheCapacity = 2000;

    public SpellCheckService(ISpellCheckProvider provider, UserDictionary? dictionary = null)
    {
        _provider = provider;
        Dictionary = dictionary ?? new UserDictionary();
    }

    public UserDictionary Dictionary { get; }

    public bool IsAvailable => _provider.IsAvailable;
    public string Language => _provider.Language;

    /// <summary>Off by default; the window turns it on once a provider is found.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Misspellings across the document, as absolute offsets.
    ///
    /// Paragraphs are checked one at a time so a cache hit is possible per
    /// paragraph, and because an offset into a paragraph maps onto an absolute
    /// offset by simple addition.
    /// </summary>
    public IReadOnlyList<SpellError> Check(TextDocument document)
    {
        if (!Enabled || !_provider.IsAvailable) return Array.Empty<SpellError>();

        var results = new List<SpellError>();
        var offset = 0;

        foreach (var paragraph in document.Paragraphs)
        {
            var text = paragraph.Text;

            if (text.Length > 0)
            {
                foreach (var error in CheckParagraph(text))
                {
                    if (Dictionary.Contains(error.Word)) continue;

                    results.Add(error with { Start = error.Start + offset });
                }
            }

            offset += paragraph.Length + 1;   // + the paragraph break
        }

        return results;
    }

    private IReadOnlyList<SpellError> CheckParagraph(string text)
    {
        if (_cache.TryGetValue(text, out var cached)) return cached;

        // An embedded image is one character; swapping it for a space keeps
        // every offset aligned while stopping it from joining a neighbouring
        // word and making it look misspelled.
        var probe = text.Replace(Run.ObjectReplacement, ' ');

        var found = _provider.Check(probe)
            .Where(e => !ShouldSkip(probe, e))
            .ToList();

        if (_cache.Count >= CacheCapacity) _cache.Clear();
        _cache[text] = found;

        return found;
    }

    /// <summary>
    /// Things a dictionary will always reject but which are not mistakes: web
    /// addresses, email, file paths, and anything with a digit in it.
    /// </summary>
    private static bool ShouldSkip(string text, SpellError error)
    {
        if (error.Word.Any(char.IsDigit)) return true;

        // A word in ALL CAPS is usually an acronym.
        if (error.Word.Length > 1 && error.Word.All(c => !char.IsLetter(c) || char.IsUpper(c)))
            return true;

        var token = TokenAround(text, error.Start);
        return LooksLikeAddress(token);
    }

    /// <summary>The whitespace-delimited token containing an offset.</summary>
    internal static string TokenAround(string text, int index)
    {
        if (text.Length == 0) return "";

        index = Math.Clamp(index, 0, text.Length - 1);

        var start = index;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1])) start--;

        var end = index;
        while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;

        return text[start..end];
    }

    internal static bool LooksLikeAddress(string token) =>
        token.Contains("://", StringComparison.Ordinal) ||
        token.Contains('@') ||
        token.Contains('\\') ||
        token.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ||
        (token.Contains('/') && token.Length > 3);

    public IReadOnlyList<string> Suggest(string word) => _provider.Suggest(word);

    /// <summary>Accepts a word permanently, and tells the backend too.</summary>
    public void AddToDictionary(string word)
    {
        Dictionary.Add(word);
        _provider.Add(word);
        _cache.Clear();
    }

    /// <summary>Accepts a word for this session only.</summary>
    public void Ignore(string word)
    {
        Dictionary.Ignore(word);
        _cache.Clear();
    }

    /// <summary>Drops cached results, after a language or dictionary change.</summary>
    public void Invalidate() => _cache.Clear();
}

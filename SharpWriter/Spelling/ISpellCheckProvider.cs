using System;
using System.Collections.Generic;

namespace SharpWriter.Spelling;

/// <summary>A misspelling, as an absolute range in the document text.</summary>
public readonly record struct SpellError(int Start, int Length, string Word);

/// <summary>
/// The engine behind spell checking.
///
/// Abstracted because the dictionary is the hard part, not the code: the
/// Windows backend borrows the operating system's dictionaries, which is why
/// SharpWriter ships none of its own. A Hunspell backend can sit behind the
/// same interface on other platforms, where the user supplies the .aff/.dic.
/// </summary>
public interface ISpellCheckProvider
{
    /// <summary>False when no dictionary is available; the feature then stays off.</summary>
    bool IsAvailable { get; }

    /// <summary>The language being checked, for display.</summary>
    string Language { get; }

    /// <summary>Misspellings in a single line of text, as offsets into it.</summary>
    IReadOnlyList<SpellError> Check(string text);

    IReadOnlyList<string> Suggest(string word);

    /// <summary>Adds a word to the backend's own dictionary, where it has one.</summary>
    void Add(string word);
}

/// <summary>
/// The fallback when no dictionary is available: everything is spelled
/// correctly. Lets the rest of the app treat spell checking as always present
/// rather than null-checking a service everywhere.
/// </summary>
public sealed class NullSpellCheckProvider : ISpellCheckProvider
{
    public static readonly NullSpellCheckProvider Instance = new();

    public bool IsAvailable => false;
    public string Language => "";

    public IReadOnlyList<SpellError> Check(string text) => Array.Empty<SpellError>();
    public IReadOnlyList<string> Suggest(string word) => Array.Empty<string>();
    public void Add(string word) { }
}

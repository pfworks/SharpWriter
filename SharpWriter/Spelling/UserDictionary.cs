using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SharpWriter.Spelling;

/// <summary>
/// Words the user has said are fine.
///
/// Two tiers: words added permanently, which persist to a plain text file the
/// user can edit by hand, and words ignored for this session only. Both are
/// matched case-insensitively, so accepting "Kubernetes" also accepts it at the
/// start of a sentence.
/// </summary>
public sealed class UserDictionary
{
    private readonly HashSet<string> _added = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _ignored = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Plain text, one word per line, so it can be edited outside the app.</summary>
    public static string DefaultPath => AppPaths.UserDictionary;

    private readonly string? _path;

    public UserDictionary(string? path = null)
    {
        _path = path ?? DefaultPath;
        Load();
    }

    /// <summary>An in-memory dictionary that never touches disk, for tests.</summary>
    public static UserDictionary Transient() => new(path: "");

    public IReadOnlyCollection<string> Words => _added;

    public bool Contains(string word) => _added.Contains(word) || _ignored.Contains(word);

    /// <summary>Adds permanently and saves.</summary>
    public void Add(string word)
    {
        if (string.IsNullOrWhiteSpace(word)) return;
        if (!_added.Add(word.Trim())) return;
        Save();
    }

    /// <summary>Accepts for this session only; not written to disk.</summary>
    public void Ignore(string word)
    {
        if (string.IsNullOrWhiteSpace(word)) return;
        _ignored.Add(word.Trim());
    }

    public void Remove(string word)
    {
        if (_added.Remove(word)) Save();
        _ignored.Remove(word);
    }

    private void Load()
    {
        if (string.IsNullOrEmpty(_path)) return;

        try
        {
            if (!File.Exists(_path)) return;

            foreach (var line in File.ReadAllLines(_path))
            {
                var word = line.Trim();
                if (word.Length > 0 && !word.StartsWith('#')) _added.Add(word);
            }
        }
        catch
        {
            // An unreadable dictionary must not stop the editor starting.
        }
    }

    private void Save()
    {
        if (string.IsNullOrEmpty(_path)) return;

        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (directory != null) Directory.CreateDirectory(directory);

            File.WriteAllLines(
                _path,
                new[] { "# SharpWriter user dictionary — one word per line." }
                    .Concat(_added.OrderBy(w => w, StringComparer.OrdinalIgnoreCase)));
        }
        catch
        {
            // Losing an addition is not worth an error dialog mid-typing.
        }
    }
}

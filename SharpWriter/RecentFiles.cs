using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SharpWriter;

/// <summary>
/// The most-recently-used file list.
///
/// Kept as its own type rather than a raw list on <see cref="Preferences"/>
/// because the rules — move-to-front, de-duplicate, cap — are easy to get
/// subtly wrong and worth testing on their own.
/// </summary>
public sealed class RecentFiles
{
    public const int Capacity = 10;

    private readonly List<string> _paths = new();

    public RecentFiles(IEnumerable<string>? paths = null)
    {
        if (paths != null)
        {
            foreach (var path in paths) AddQuietly(path);
        }
    }

    public IReadOnlyList<string> Paths => _paths;

    public int Count => _paths.Count;

    /// <summary>
    /// Windows paths differ only by case, so two spellings of one file must
    /// not both appear.
    /// </summary>
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Puts a file at the top, removing any earlier mention of it.</summary>
    public void Add(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        var full = Normalize(path);
        _paths.RemoveAll(p => PathComparer.Equals(p, full));
        _paths.Insert(0, full);

        while (_paths.Count > Capacity) _paths.RemoveAt(_paths.Count - 1);
    }

    private void AddQuietly(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        var full = Normalize(path);
        if (_paths.Any(p => PathComparer.Equals(p, full))) return;
        if (_paths.Count >= Capacity) return;

        _paths.Add(full);
    }

    /// <summary>Resolves to a full path so the same file is recognised however it was reached.</summary>
    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch
        {
            return path.Trim();
        }
    }

    public void Remove(string path) =>
        _paths.RemoveAll(p => PathComparer.Equals(p, Normalize(path)));

    public void Clear() => _paths.Clear();

    /// <summary>Only the entries that still exist, for display.</summary>
    public IReadOnlyList<string> Existing() =>
        _paths.Where(p => { try { return File.Exists(p); } catch { return false; } }).ToList();

    /// <summary>
    /// A short label for the menu: the file name, plus its folder when two
    /// entries share a name.
    /// </summary>
    public static string Label(string path, IReadOnlyList<string> among)
    {
        var name = Path.GetFileName(path);

        var duplicated = among.Count(p =>
            string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase)) > 1;

        if (!duplicated) return name;

        var folder = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
        return folder.Length == 0 ? path : $"{name}  ({folder})";
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SharpWriter.TextMode;

/// <summary>What an entry in a file listing is.</summary>
public enum FileEntryKind { Parent, Drive, Directory, File }

public sealed record FileEntry(FileEntryKind Kind, string Name, string FullPath)
{
    /// <summary>How the listing shows it: directories in brackets, as DOS listings did.</summary>
    public string Display => Kind switch
    {
        FileEntryKind.Parent => "[..]",
        FileEntryKind.Drive => $"[{Name}]",
        FileEntryKind.Directory => $"[{Name}]",
        _ => Name,
    };
}

/// <summary>
/// A directory listing and the rules for a typed file name — the part of a
/// text-mode Open or Save dialog that is not drawing.
///
/// Directories first, then the files matching the patterns, each sorted by
/// name; ".." to climb, and the drives from a drive's root. A name typed
/// into the box can be a file in this directory, a relative or absolute path,
/// or a directory to move into. UI-free, so it is tested against real
/// temporary directories.
/// </summary>
public sealed class FileBrowser
{
    private readonly IReadOnlyList<string> _patterns;

    public FileBrowser(string directory, IEnumerable<string> patterns)
    {
        _patterns = patterns.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        Directory = Exists(directory) ? Path.GetFullPath(directory) : Environment.CurrentDirectory;
    }

    /// <summary>The directory being listed, or empty for the list of drives.</summary>
    public string Directory { get; private set; }

    private static bool Exists(string directory)
    {
        try { return System.IO.Directory.Exists(directory); }
        catch { return false; }
    }

    /// <summary>Whether a file name matches the patterns; no patterns, or "*.*", match everything.</summary>
    public bool Matches(string fileName) =>
        _patterns.Count == 0 || _patterns.Any(p => p is "*" or "*.*" || Glob(p).IsMatch(fileName));

    private static Regex Glob(string pattern) =>
        new("^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The listing: up, then directories, then matching files.</summary>
    public IReadOnlyList<FileEntry> Entries()
    {
        if (Directory.Length == 0)
        {
            return DriveInfo.GetDrives()
                .Where(d => SafeReady(d))
                .Select(d => new FileEntry(FileEntryKind.Drive, d.Name.TrimEnd('\\', '/'), d.RootDirectory.FullName))
                .ToList();
        }

        var entries = new List<FileEntry>();
        var parent = System.IO.Directory.GetParent(Directory);
        entries.Add(new FileEntry(FileEntryKind.Parent, "..", parent?.FullName ?? ""));

        try
        {
            entries.AddRange(new DirectoryInfo(Directory).EnumerateDirectories()
                .Where(d => (d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .Select(d => new FileEntry(FileEntryKind.Directory, d.Name, d.FullName)));

            entries.AddRange(new DirectoryInfo(Directory).EnumerateFiles()
                .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && Matches(f.Name))
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Select(f => new FileEntry(FileEntryKind.File, f.Name, f.FullName)));
        }
        catch (Exception)
        {
            // An unreadable directory lists only the way out of it.
        }

        return entries;
    }

    private static bool SafeReady(DriveInfo drive)
    {
        try { return drive.IsReady; }
        catch { return false; }
    }

    /// <summary>Moves into a directory or drive, or up; empty means the list of drives.</summary>
    public void Enter(FileEntry entry)
    {
        if (entry.Kind == FileEntryKind.File) return;
        Directory = entry.FullPath;
    }

    /// <summary>What a typed name turned out to be.</summary>
    public enum Outcome { Navigated, File, NotFound, Invalid }

    /// <summary>
    /// Works out a typed name. A directory is moved into; anything else is a
    /// file path, relative to the directory being listed. For saving, a name
    /// with no extension gets <paramref name="defaultExtension"/>; for opening,
    /// the file must exist.
    /// </summary>
    public (Outcome Outcome, string Path) Resolve(string typed, bool mustExist, string? defaultExtension = null)
    {
        typed = typed.Trim().Trim('"');
        if (typed.Length == 0) return (Outcome.Invalid, "");

        string full;
        try
        {
            var root = Directory.Length == 0 ? Environment.CurrentDirectory : Directory;
            full = Path.GetFullPath(Path.IsPathRooted(typed) ? typed : Path.Combine(root, typed));
        }
        catch (Exception)
        {
            return (Outcome.Invalid, typed);
        }

        if (Exists(full))
        {
            Directory = full;
            return (Outcome.Navigated, full);
        }

        if (!mustExist && defaultExtension is { Length: > 0 } ext && Path.GetExtension(full).Length == 0)
            full += "." + ext.TrimStart('.');

        if (mustExist && !File.Exists(full)) return (Outcome.NotFound, full);
        return (Outcome.File, full);
    }
}

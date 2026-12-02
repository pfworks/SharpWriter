using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform;

namespace SharpWriter;

/// <summary>
/// Office's cloud fonts, for a document set in one Windows does not have.
///
/// Word has set new documents in Aptos since 2023, and Aptos is not a Windows
/// font: Office downloads it, with the rest of its cloud fonts, into its own
/// cache, one folder a family (%LOCALAPPDATA%\Microsoft\FontCache\n\CloudFonts).
/// Without it a Word document's text is set in the fallback, Segoe UI, whose
/// lines are a tenth taller than Aptos's, so pages run longer than Word's.
///
/// A family the system has is always the system's; one it lacks is looked for
/// in that cache, read from there (never copied or changed) the first time it
/// is asked for, and offered to Avalonia as a font collection of its own.
/// Where there is no Office, or no such family, nothing changes.
/// </summary>
internal static class CloudFonts
{
    private static readonly Uri Key = new("fonts:OfficeCloud", UriKind.Absolute);
    private static readonly ConcurrentDictionary<string, FontFamily?> Resolved = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();
    private static HashSet<string>? _system;
    private static Collection? _collection;

    /// <summary>The family to set a document's font name in: the system's, else Office's copy, else the name as it is.</summary>
    public static FontFamily FamilyFor(string name) =>
        Resolved.GetOrAdd(name, Find) ?? new FontFamily(name);

    private static FontFamily? Find(string name)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || name.Length == 0 || name.Contains(',') || name.Contains(':')) return null;
            lock (Gate)
            {
                _system ??= FontManager.Current.SystemFonts.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (_system.Contains(name)) return null;

                var files = FilesOf(name);
                if (files.Count == 0) return null;

                if (_collection == null)
                {
                    _collection = new Collection();
                    FontManager.Current.AddFontCollection(_collection);
                }
                return _collection.Add(name, files) ? new FontFamily(Key.OriginalString + "#" + name) : null;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return null;   // the fallback font, as before
        }
    }

    /// <summary>A family's font files in Office's cache, newest cache first; none when it is not there.</summary>
    private static List<string> FilesOf(string family)
    {
        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "FontCache");
        if (!Directory.Exists(cache) || family.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return new();
        foreach (var version in Directory.GetDirectories(cache).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var folder = Path.Combine(version, "CloudFonts", family);
            if (!Directory.Exists(folder)) continue;
            var files = Directory.GetFiles(folder).Where(f => f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
                                                              f.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)).ToList();
            if (files.Count > 0) return files;
        }
        return new();
    }

    /// <summary>The cloud families asked for so far, each of its cached faces (regular, bold, italic...).</summary>
    private sealed class Collection : FontCollectionBase
    {
        private readonly List<FontFamily> _families = new();
        private IFontManagerImpl? _fontManager;

        public override Uri Key => CloudFonts.Key;
        public override int Count => _families.Count;
        public override FontFamily this[int index] => _families[index];
        public override IEnumerator<FontFamily> GetEnumerator() => _families.ToList().GetEnumerator();

        public override void Initialize(IFontManagerImpl fontManager) => _fontManager = fontManager;

        /// <summary>
        /// The platform's typeface from a font file's bytes: what Avalonia's own
        /// embedded fonts are made by. The method is public in Avalonia 11.1 but
        /// left out of its reference assemblies (a "private API"), so it is found
        /// by name; it must be the platform's own typeface, which its text
        /// shaper needs. If a later Avalonia drops it, there are no cloud fonts
        /// and the fallback font is used, as before.
        /// </summary>
        private static readonly MethodInfo? FromStream = typeof(IFontManagerImpl).GetMethod(
            "TryCreateGlyphTypeface", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
            new[] { typeof(Stream), typeof(FontSimulations), typeof(IGlyphTypeface).MakeByRefType() }, null);

        private static IGlyphTypeface? Create(IFontManagerImpl fontManager, Stream stream)
        {
            if (FromStream == null) return null;
            try
            {
                var arguments = new object?[] { stream, FontSimulations.None, null };
                return FromStream.Invoke(fontManager, arguments) is true ? arguments[2] as IGlyphTypeface : null;
            }
            catch (TargetInvocationException)
            {
                return null;   // not a font Avalonia can read
            }
        }

        /// <summary>Reads a family's faces; false when none of its files is a font.</summary>
        public bool Add(string family, List<string> files)
        {
            if (_fontManager == null) return false;
            var faces = new ConcurrentDictionary<FontCollectionKey, IGlyphTypeface?>();
            foreach (var file in files)
            {
                // The whole file, read once: the typeface keeps its stream.
                var stream = new MemoryStream(File.ReadAllBytes(file), writable: false);
                if (Create(_fontManager, stream) is { } face)
                    faces.TryAdd(new FontCollectionKey(face.Style, face.Weight, face.Stretch), face);
            }
            if (faces.IsEmpty) return false;
            _glyphTypefaceCache[family] = faces;
            _families.Add(new FontFamily(Key, family));
            return true;
        }

        public override bool TryGetGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch,
            [NotNullWhen(true)] out IGlyphTypeface? glyphTypeface)
        {
            glyphTypeface = null;
            if (!_glyphTypefaceCache.TryGetValue(familyName, out var faces)) return false;
            if (faces.TryGetValue(new FontCollectionKey(style, weight, stretch), out glyphTypeface) && glyphTypeface != null) return true;

            // The nearest face: the style asked for first, then the weight, then the width.
            glyphTypeface = faces
                .Where(f => f.Value != null)
                .OrderBy(f => f.Key.Style == style ? 0 : 1)
                .ThenBy(f => Math.Abs((int)f.Key.Weight - (int)weight))
                .ThenBy(f => Math.Abs((int)f.Key.Stretch - (int)stretch))
                .Select(f => f.Value)
                .FirstOrDefault();
            return glyphTypeface != null;
        }
    }
}

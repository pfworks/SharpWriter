using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Avalonia.Platform;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>
/// The bundled reference libraries, each read once, the first time it is
/// wanted: 5e's SRD, and Pathfinder's open content (Phase 37), which is large
/// enough to be kept gzipped.
/// </summary>
public static class SrdData
{
    private static readonly Dictionary<string, Lazy<SrdLibrary?>> Libraries = new()
    {
        [AdventureSystem.Dnd5e.Id] = new(() => Load("srd-5.2.1.json")),
        [AdventureSystem.Pathfinder1.Id] = new(() => Load("pathfinder-1e.json.gz")),
        [AdventureSystem.Pathfinder2Legacy.Id] = new(() => Load("pathfinder-2e-legacy.json.gz")),
        [AdventureSystem.Pathfinder2Remaster.Id] = new(() => Load("pathfinder-2e-remaster.json.gz")),
    };

    /// <summary>The library for a game system; null when it has none bundled, or it cannot be read.</summary>
    public static SrdLibrary? For(AdventureSystem system) => Libraries.TryGetValue(system.Id, out var library) ? library.Value : null;

    private static SrdLibrary? Load(string name)
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://SharpWriter/Assets/{name}"));
            using var text = name.EndsWith(".gz", StringComparison.Ordinal) ? new GZipStream(stream, CompressionMode.Decompress) : stream;
            using var reader = new StreamReader(text);
            return SrdLibrary.FromJson(reader.ReadToEnd());
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or System.Text.Json.JsonException or InvalidOperationException or FileNotFoundException)
        {
            return null;
        }
    }
}

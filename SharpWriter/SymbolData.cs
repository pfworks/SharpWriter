using System;
using System.IO;
using Avalonia.Platform;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>The bundled Unicode names, read once, the first time the symbol picker wants them.</summary>
public static class SymbolData
{
    private static readonly Lazy<UnicodeCatalog?> Loaded = new(Load);

    /// <summary>The catalogue; null when it cannot be read.</summary>
    public static UnicodeCatalog? Catalog => Loaded.Value;

    /// <summary>True once read, so a menu can name its symbols without waiting for the read.</summary>
    public static bool IsLoaded => Loaded.IsValueCreated;

    private static UnicodeCatalog? Load()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://SharpWriter/Assets/unicode-names.txt.gz"));
            return UnicodeCatalog.Load(stream);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or FormatException or FileNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}

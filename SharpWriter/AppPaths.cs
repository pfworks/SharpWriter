using System;
using System.IO;

namespace SharpWriter;

/// <summary>
/// Where SharpWriter keeps what it writes on its own account: settings, crash
/// snapshots and the user dictionary.
///
/// One place, so it can be moved as a whole. Setting
/// <c>SHARPWRITER_DATA_DIR</c> points everything at another directory — which
/// is how the input harness drives a real <see cref="MainWindow"/> without
/// ever reading or overwriting the user's own settings.
/// </summary>
public static class AppPaths
{
    public const string OverrideVariable = "SHARPWRITER_DATA_DIR";

    public static string DataDirectory
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable(OverrideVariable);
            return !string.IsNullOrWhiteSpace(overridden)
                ? overridden
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "SharpWriter");
        }
    }

    public static string Settings => Path.Combine(DataDirectory, "settings.json");
    public static string Recovery => Path.Combine(DataDirectory, "recovery");
    public static string UserDictionary => Path.Combine(DataDirectory, "dictionary.txt");

    /// <summary>The user's own templates (File ▸ Save as Template): .swdot, and any Word .dotx put there.</summary>
    public static string Templates => Path.Combine(DataDirectory, "templates");
}

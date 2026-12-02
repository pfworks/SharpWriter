using System;
using System.IO;
using System.Linq;

namespace SharpWriter;

/// <summary>
/// What SharpWriter was started with. Windows passes the file a user
/// double-clicked, or chose under Open With, as the first argument; that is
/// the only argument there is.
/// </summary>
public static class CommandLine
{
    /// <summary>
    /// The document to open at startup, as a full path, or null for none. The
    /// first argument that is not a switch; a relative path is taken from the
    /// directory SharpWriter was started in, as a shell would.
    /// </summary>
    public static string? DocumentPath(string[]? args, string? workingDirectory = null)
    {
        var argument = args?.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a) && !a.StartsWith("--", StringComparison.Ordinal));
        if (argument == null) return null;

        // Quotes survive when a path was passed through one more shell than intended.
        argument = argument.Trim().Trim('"');
        if (argument.Length == 0) return null;

        try
        {
            return Path.GetFullPath(argument, workingDirectory ?? Environment.CurrentDirectory);
        }
        catch
        {
            return null;   // not a path at all
        }
    }
}

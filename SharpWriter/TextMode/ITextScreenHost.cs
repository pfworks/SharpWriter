using System.Threading.Tasks;

namespace SharpWriter.TextMode;

/// <summary>
/// A window that can be showing the text screen. Every dialog's ShowAsync
/// asks its owner this first: on a text screen it shows its text-mode
/// rendition instead of a graphical window, returning the same result — so
/// every place in the app that opens a dialog gets text mode with no change.
/// </summary>
public interface ITextScreenHost
{
    bool InTextScreen { get; }

    /// <summary>Shows a dialog over the screen; completes with the button it closed by, or null.</summary>
    Task<string?> ShowTextDialogAsync(TextDialog dialog);
}

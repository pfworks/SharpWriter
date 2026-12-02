using System;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Hyperlinks in the window (Phase 26): Insert ▸ Hyperlink (Ctrl+K), the
// editor's right-click Edit Hyperlink, following a link on Ctrl+click, and
// saying where one goes when pointed at.
public partial class MainWindow
{
    /// <summary>
    /// Opens an address in the system's browser or mail program; true when it
    /// went. A seam for the harnesses, which must never start a browser.
    /// </summary>
    public static Func<string, bool> OpenAddress { get; set; } = address =>
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true });
            return true;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    };

    private async void OnInsertHyperlink(object? sender, RoutedEventArgs e) => await EditHyperlinkAsync();

    /// <summary>The Hyperlink dialog on the link at the caret, or for a new one from the selection.</summary>
    private async Task EditHyperlinkAsync()
    {
        var editor = Editor;
        var link = editor.CurrentLink;
        var choice = await HyperlinkWindow.ShowAsync(this, editor.LinkText, link?.Address, Hyperlinks.Places(editor.Document));
        editor.Focus();
        if (choice == null) return;

        if (choice.Remove)
        {
            editor.RemoveLink();
            SetStatus("Hyperlink removed");
            return;
        }
        editor.SetLink(choice.Text, choice.Address);
        var where = Hyperlinks.IsInternal(choice.Address) ? $"the heading “{Hyperlinks.HeadingName(choice.Address)}”" : choice.Address;
        SetStatus(link == null ? $"Hyperlink to {where}" : $"Hyperlink now goes to {where}");
    }

    private async void OnInsertCrossRef(object? sender, RoutedEventArgs e) => await InsertCrossRefAsync();

    /// <summary>The Cross-reference dialog, and the reference chosen put in at the caret.</summary>
    private async Task InsertCrossRefAsync()
    {
        var editor = Editor;
        var at = editor.Selection.Start;
        var choice = await CrossRefWindow.ShowAsync(this, Hyperlinks.Places(editor.Document), r => editor.ShownCrossRef(at, r));
        editor.Focus();
        if (choice == null) return;
        editor.InsertCrossRef(choice);
        SetStatus($"Cross-reference to {CrossReferences.Describe(choice)}");
    }

    /// <summary>Follows a link: web and mail addresses only, anything else said and left.</summary>
    private async Task FollowLinkAsync(string address)
    {
        // A place in the document: its heading, here.
        if (Hyperlinks.IsInternal(address))
        {
            if (Hyperlinks.Target(Editor.Document, address) is { } paragraph)
            {
                Editor.GoToParagraph(paragraph);
                Editor.Focus();
                SetStatus($"Went to “{Hyperlinks.HeadingName(address)}”");
            }
            else SetStatus($"No heading called “{Hyperlinks.HeadingName(address)}”: it may have been renamed or deleted");
            return;
        }
        if (!Hyperlinks.CanFollow(address))
        {
            await MessageBox.ShowInfoAsync(this, "#Writer", "#Writer follows web and e-mail addresses only.",
                                           $"This link goes to: {address}");
            return;
        }
        SetStatus(OpenAddress(address) ? $"Opening {address}" : $"Could not open {address}");
    }

    /// <summary>Where the link under the pointer goes, in the status bar.</summary>
    private void ShowLinkHover(string? address)
    {
        if (address == null) return;
        SetStatus(Hyperlinks.IsInternal(address)
            ? $"The heading “{Hyperlinks.HeadingName(address)}”, in this document (Ctrl+click to go there)"
            : $"{address} (Ctrl+click to follow)");
    }
}

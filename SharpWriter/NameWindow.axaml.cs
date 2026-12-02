using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>A name asked for, with a line saying what it is for: Save as Template's, say.</summary>
public partial class NameWindow : DialogWindowBase
{
    public NameWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The name given, trimmed; null when cancelled or left empty.</summary>
    public static Task<string?> ShowAsync(Window owner, string title, string prompt, string initial, string note)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, title, prompt, initial, note);

        var dialog = new NameWindow { Title = title };
        dialog.TitleText.Text = title;
        dialog.PromptText.Text = prompt;
        dialog.NameBox.Text = initial;
        dialog.NoteText.Text = note;
        dialog.Opened += (_, _) =>
        {
            dialog.NameBox.Focus();
            Dispatcher.UIThread.Post(() => dialog.NameBox.SelectAll(), DispatcherPriority.Input);
        };
        return dialog.ShowDialog<string?>(owner);
    }

    private static async Task<string?> ShowTextAsync(ITextScreenHost host, string title, string prompt, string initial, string note)
    {
        var lines = TextDialog.Wrap(note, 52);
        var box = new TextDialog(title, 58, 8 + lines.Count);
        box.Add(new TextLabel("_" + prompt) { Column = 2, Row = 1 });
        var name = box.Add(new TextField(initial) { Column = 4 + prompt.Length, Row = 1, Width = 50 - prompt.Length });
        for (var i = 0; i < lines.Count; i++) box.Add(TextLabel.Literal(lines[i], 2, 3 + i));
        box.Focus(name);
        box.Buttons(("_OK", "ok", true, false), ("Cancel", "cancel", false, true));
        return await host.ShowTextDialogAsync(box) == "ok" && name.Text.Trim().Length > 0 ? name.Text.Trim() : null;
    }

    private void OnNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        OnOk(sender, e);
        e.Handled = true;
    }

    private void OnOk(object? sender, RoutedEventArgs e) =>
        Close(string.IsNullOrWhiteSpace(NameBox.Text) ? null : NameBox.Text.Trim());
}

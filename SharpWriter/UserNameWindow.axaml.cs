using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Tools > User Name: the name tracked changes and comments are marked with.
/// Left empty, it is the Windows account's name.
/// </summary>
public partial class UserNameWindow : DialogWindowBase
{
    public UserNameWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The name chosen ("" for the account's own), or null when cancelled.</summary>
    public static Task<string?> ShowAsync(Window owner, string current)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, current);

        var dialog = new UserNameWindow();
        dialog.NameBox.Text = current;
        dialog.DefaultText.Text = $"Left empty, it is your Windows name, {Environment.UserName}.";
        dialog.Opened += (_, _) =>
        {
            dialog.NameBox.Focus();
            Dispatcher.UIThread.Post(() => dialog.NameBox.SelectAll(), DispatcherPriority.Input);
        };
        return dialog.ShowDialog<string?>(owner);
    }

    private static async Task<string?> ShowTextAsync(ITextScreenHost host, string current)
    {
        var box = new TextDialog("User Name", 56, 10);
        box.Add(TextLabel.Literal("The name your changes and comments are marked with.", 2, 1));
        box.Add(new TextLabel("_Name:") { Column = 2, Row = 3 });
        var name = box.Add(new TextField(current) { Column = 9, Row = 3, Width = 40 });
        box.Add(TextLabel.Literal($"Left empty: your Windows name, {Environment.UserName}.", 2, 5));
        box.Focus(name);
        box.Buttons(("_OK", "ok", true, false), ("Cancel", "cancel", false, true));
        return await host.ShowTextDialogAsync(box) == "ok" ? name.Text.Trim() : null;
    }

    private void OnNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        OnOk(sender, e);
        e.Handled = true;
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(NameBox.Text?.Trim() ?? "");
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using SharpWriter.TextMode;

namespace SharpWriter;

public enum MessageBoxResult
{
    Cancel,
    Ok,
    Save,
    DontSave,
    KeepFormat,
    NativeFormat,
}

/// <summary>
/// A small themed modal message box. Avalonia ships no equivalent, and the
/// unsaved-changes prompt needs three distinct answers, so the button set is
/// supplied by the caller.
/// </summary>
public partial class MessageBox : DialogWindowBase
{
    private MessageBoxResult _result = MessageBoxResult.Cancel;

    public MessageBox()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(MessageBoxResult.Cancel);

    public static Task<MessageBoxResult> ShowAsync(
        Window owner,
        string title,
        string heading,
        string? detail,
        params (string Label, MessageBoxResult Result, bool IsDefault)[] buttons)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, title, heading, detail, buttons);

        var box = new MessageBox();
        box.Title = title;
        box.TitleText.Text = title;
        box.HeadingText.Text = heading;
        box.DetailText.Text = detail ?? "";
        box.DetailText.IsVisible = !string.IsNullOrEmpty(detail);

        foreach (var (label, result, isDefault) in buttons)
        {
            var button = new Button { Content = label };
            if (isDefault)
            {
                button.Classes.Add("default");
                button.IsDefault = true;
            }
            button.Click += (_, _) =>
            {
                box._result = result;
                box.Close(box._result);
            };
            box.ButtonPanel.Children.Add(button);
        }

        return box.ShowDialog<MessageBoxResult>(owner);
    }

    /// <summary>
    /// The same box on the text screen: heading in bright, the detail wrapped
    /// beneath, and the buttons along the bottom with their first letters as
    /// access keys. A Cancel button answers Esc.
    /// </summary>
    private static async Task<MessageBoxResult> ShowTextAsync(
        ITextScreenHost host, string title, string heading, string? detail,
        (string Label, MessageBoxResult Result, bool IsDefault)[] buttons)
    {
        var lines = new List<string>(TextDialog.Wrap(heading, 60));
        var headingLines = lines.Count;
        if (!string.IsNullOrEmpty(detail))
        {
            lines.Add("");
            lines.AddRange(TextDialog.Wrap(detail, 60));
        }

        var buttonsWidth = buttons.Sum(b => b.Label.Length + 6);
        var width = Math.Clamp(Math.Max(lines.Max(l => l.Length) + 6, buttonsWidth + 4), 30, 76);
        var dialog = new TextDialog(title, width, lines.Count + 6);

        // The message is the caller's text, so underscores in it are just underscores.
        for (var i = 0; i < lines.Count; i++)
            dialog.Add(TextLabel.Literal(lines[i], column: 2, row: 1 + i, bright: i < headingLines));

        dialog.Buttons(buttons.Select((b, i) =>
        {
            var cancel = b.Result == MessageBoxResult.Cancel;
            return (cancel ? b.Label : "_" + b.Label, i.ToString(CultureInfo.InvariantCulture), b.IsDefault, cancel);
        }).ToArray());

        var chosen = await host.ShowTextDialogAsync(dialog);
        return int.TryParse(chosen, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
               index >= 0 && index < buttons.Length
            ? buttons[index].Result
            : MessageBoxResult.Cancel;
    }

    /// <summary>Informational dialog with a single OK button.</summary>
    public static Task<MessageBoxResult> ShowInfoAsync(
        Window owner, string title, string heading, string? detail = null)
        => ShowAsync(owner, title, heading, detail,
            ("OK", MessageBoxResult.Ok, true));

    /// <summary>Save / Don't Save / Cancel prompt for a modified document.</summary>
    public static Task<MessageBoxResult> ShowUnsavedAsync(Window owner, string documentName)
        => ShowAsync(owner, "#Writer",
            $"Save changes to “{documentName}”?",
            "Your changes will be lost if you don't save them.",
            ("Save", MessageBoxResult.Save, true),
            ("Don't Save", MessageBoxResult.DontSave, false),
            ("Cancel", MessageBoxResult.Cancel, false));

    /// <summary>Asked before saving over a file in a format that cannot hold everything.</summary>
    public static Task<MessageBoxResult> ShowKeepFormatAsync(Window owner, string documentName, string format)
        => ShowAsync(owner, "#Writer",
            $"Keep “{documentName}” as {format}?",
            format == "Markdown"
                ? "Markdown keeps headings, lists, bold and italic, tables, pictures and notes, but not fonts, colours, " +
                  "alignment, spacing or the page. A #Writer document keeps all of #Writer's formatting."
                : $"Anything #Writer could not read from the original — comments, footnotes, drawings — " +
                  $"will not be in the saved file, and floating pictures are saved in line. " +
                  $"A #Writer document keeps all of #Writer's formatting.",
            ($"Keep {format}", MessageBoxResult.KeepFormat, true),
            ("Save as #Writer", MessageBoxResult.NativeFormat, false),
            ("Cancel", MessageBoxResult.Cancel, false));
}

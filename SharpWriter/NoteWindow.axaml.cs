using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Writes or edits a footnote or endnote. The note's text is edited in a
/// #Writer editor of its own, so it can carry formatting; on a text screen it
/// is a line of text, kept as it was when it is not changed.
/// </summary>
public partial class NoteWindow : DialogWindowBase
{
    private NoteKind _kind;

    public NoteWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// The note written, or null if cancelled. <paramref name="existing"/> to
    /// edit one; <paramref name="marker"/> is its number, for the title;
    /// <paramref name="look"/> is the main editor, whose colours and zoom the
    /// note's editor takes; <paramref name="format"/> is what a new note's text starts in.
    /// </summary>
    public static Task<NoteContent?> ShowAsync(
        Window owner, NoteKind kind, NoteContent? existing, string? marker, DocumentEditor look, CharacterFormat format)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, kind, existing, marker, format);

        var dialog = new NoteWindow();
        dialog.Load(kind, existing, marker, look, format);
        return dialog.ShowDialog<NoteContent?>(owner);
    }

    /// <summary>The dialog's title: "Footnote 3", or "Insert Endnote" for a new one.</summary>
    internal static string TitleFor(NoteKind kind, NoteContent? existing, string? marker)
    {
        var name = kind == NoteKind.Footnote ? "Footnote" : "Endnote";
        return existing == null ? "Insert " + name : marker == null ? name : $"{name} {marker}";
    }

    /// <summary>
    /// A note on the text screen: its text as one line. Formatting is kept
    /// when the text is left as it was, and given up for the new text's own
    /// when it is changed — a text screen cannot show it to edit.
    /// </summary>
    private static async Task<NoteContent?> ShowTextAsync(
        ITextScreenHost host, NoteKind kind, NoteContent? existing, string? marker, CharacterFormat format)
    {
        var box = new TextDialog(TitleFor(kind, existing, marker), 72, 9);
        box.Add(new TextLabel("_Text:") { Column = 2, Row = 1 });
        var original = existing?.Text.Replace('\n', ' ') ?? "";
        var text = box.Add(new TextField(original) { Column = 9, Row = 1, Width = 59 });
        box.Add(TextLabel.Literal(existing != null && existing.Paragraphs.SelectMany(p => p.Runs).Select(r => r.Format).Distinct().Count() > 1
            ? "Its formatting is kept unless the text is changed." : "", 9, 3));
        var buttons = box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));

        void Check() => buttons[0].Enabled = text.Text.Trim().Length > 0;
        text.TextChanged += _ => Check();
        Check();

        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        if (existing != null && text.Text == original) return existing;

        var startFormat = existing?.Paragraphs.SelectMany(p => p.Runs).FirstOrDefault()?.Format ?? format;
        return NoteContent.FromText(kind, text.Text.Trim(), startFormat);
    }

    private void Load(NoteKind kind, NoteContent? existing, string? marker, DocumentEditor look, CharacterFormat format)
    {
        _kind = kind;
        TitleText.Text = TitleFor(kind, existing, marker);
        Title = TitleText.Text;

        // The note's own editor, in the main editor's colours.
        NoteEditor.Background = look.PageBackground ?? look.Background;
        NoteEditor.Foreground = look.Foreground;
        NoteEditor.CaretBrush = look.CaretBrush;
        NoteEditor.SelectionBrush = look.SelectionBrush;
        NoteEditor.SelectionForeground = look.SelectionForeground;
        NoteEditor.DisplayColours = look.DisplayColours;
        NoteEditor.ScreenColours = look.ScreenColours;
        NoteScroller.Background = NoteEditor.Background;
        NoteEditor.ViewMode = EditorViewMode.Draft;
        NoteEditor.ShowMarginGuides = false;

        NoteEditor.Document = existing != null
            ? new TextDocument(existing.Paragraphs)
            : new TextDocument(new[] { new Paragraph("", format) });
        NoteEditor.SetSelection(NoteEditor.Document.Length, NoteEditor.Document.Length);
        NoteEditor.TextChanged += (_, _) => Check();
        Check();

        Opened += (_, _) => NoteEditor.Focus();
    }

    private void Check() => OkButton.IsEnabled = NoteEditor.Document.GetText().Trim().Length > 0;

    /// <summary>The note as written: its paragraphs as the editor holds them.</summary>
    internal NoteContent Current => new() { Kind = _kind, Paragraphs = NoteEditor.Document.Paragraphs.ToList() };

    private void Toggle(Func<CharacterFormat, bool> isOn, Func<CharacterFormat, bool, CharacterFormat> set)
    {
        var on = isOn(NoteEditor.Document.CharacterFormatAt(NoteEditor.Selection.Start + (NoteEditor.Selection.Length > 0 ? 1 : 0)));
        NoteEditor.ApplyCharacterFormat(f => set(f, !on));
        NoteEditor.Focus();
    }

    private void OnBold(object? sender, RoutedEventArgs e) => Toggle(f => f.Bold, (f, on) => f.WithBold(on));
    private void OnItalic(object? sender, RoutedEventArgs e) => Toggle(f => f.Italic, (f, on) => f.WithItalic(on));
    private void OnUnderline(object? sender, RoutedEventArgs e) => Toggle(f => f.Underline, (f, on) => f.WithUnderline(on));

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        switch (e.Key)
        {
            case Key.B: OnBold(this, e); e.Handled = true; break;
            case Key.I: OnItalic(this, e); e.Handled = true; break;
            case Key.U: OnUnderline(this, e); e.Handled = true; break;
            case Key.Enter: OnOk(this, e); e.Handled = true; break;
        }
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        if (!OkButton.IsEnabled) return;
        Close(Current);
    }
}

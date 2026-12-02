using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Format ▸ Paragraph (Phase 33; "Line and Page Breaks" until Phase 40): Word's "Keep with next" and "Keep
// lines together", turned on or off for the paragraphs the selection touches.
// The headings have both from their styles, as Word's do. Widow/orphan
// control (Phase 36) is on everywhere unless turned off, as in Word.
public partial class MainWindow
{
    private void OnWidowControl(object? sender, RoutedEventArgs e)
    {
        var on = !Editor.CurrentParagraphFormat.WidowControl;
        Editor.ApplyParagraphFormat(f => f with { WidowControl = on });
        SetStatus(on ? "Widow/orphan control: on — no line of the paragraph is left alone at a page's foot or head"
                     : "Widow/orphan control: off — the paragraph breaks wherever the page ends");
        SyncToolbarToCaret();
        Editor.Focus();
    }

    private void OnKeepWithNext(object? sender, RoutedEventArgs e)
    {
        var on = !Editor.CurrentParagraphFormat.KeepWithNext;
        Editor.ApplyParagraphFormat(f => f with { KeepWithNext = on });
        SetStatus(on ? "Keep with next: on — the paragraph goes on the page the next one starts on" : "Keep with next: off");
        SyncToolbarToCaret();
        Editor.Focus();
    }

    /// <summary>Format ▸ Paragraph ▸ Suppress Line Numbers (Phase 54): the paragraph's lines neither numbered nor counted.</summary>
    private void OnSuppressLines(object? sender, RoutedEventArgs e)
    {
        var on = !Editor.CurrentParagraphFormat.SuppressLineNumbers;
        Editor.ApplyParagraphFormat(f => f with { SuppressLineNumbers = on });
        SetStatus(on ? "Line numbers suppressed for this paragraph: its lines are not counted" : "Line numbers: this paragraph's lines counted again");
        SyncToolbarToCaret();
        Editor.Focus();
    }

    /// <summary>Format ▸ Paragraph ▸ Line Numbers (Phase 54): numbers down the left of the text, as Word's.</summary>
    private async void OnLineNumbers(object? sender, RoutedEventArgs e)
    {
        var choice = await LineNumbersWindow.ShowAsync(this, Editor.CurrentLineNumbers, Editor.Sections.Count > 1);
        if (choice == null) return;
        Editor.SetLineNumbers(choice.Numbering, choice.WholeDocument);
        if (choice.Numbering != null && Editor.ViewMode != EditorViewMode.Page) SetViewMode(EditorViewMode.Page, announce: false);
        SetStatus(choice.Numbering is not { } n ? "Line numbers off"
            : $"Line numbers from {n.Start}{(n.CountBy > 1 ? $", every {n.CountBy}th shown" : "")}, " +
              n.Restart switch { LineNumberRestart.EachSection => "restarting each section", LineNumberRestart.Continuous => "continuous", _ => "restarting each page" });
        Editor.Focus();
    }

    /// <summary>Tools > Hyphenation (Phase 55): automatic hyphenation for the document, as Word's.</summary>
    private async void OnHyphenation(object? sender, RoutedEventArgs e)
    {
        var chosen = await HyphenationWindow.ShowAsync(this, Editor.Document.Hyphenation);
        if (chosen == null) return;
        Editor.SetHyphenation(chosen);
        SetStatus(chosen.Automatic ? "Automatic hyphenation on: words are broken at the ends of lines" : "Automatic hyphenation off");
        Editor.Focus();
    }

    /// <summary>Ctrl+- and Ctrl+Shift+- (Phase 55): an optional hyphen, or a hyphen a line never ends at, as in Word.</summary>
    private void InsertHyphen(char hyphen)
    {
        Editor.InsertText(hyphen.ToString());
        SetStatus(hyphen == DocumentEditor.OptionalHyphen ? "Optional hyphen: the word may break here, and shows a hyphen only if it does" : "Non-breaking hyphen: a line never ends here");
    }

    private void OnKeepTogether(object? sender, RoutedEventArgs e)
    {
        var on = !Editor.CurrentParagraphFormat.KeepTogether;
        Editor.ApplyParagraphFormat(f => f with { KeepTogether = on });
        SetStatus(on ? "Keep lines together: on — the paragraph is not split across pages" : "Keep lines together: off");
        SyncToolbarToCaret();
        Editor.Focus();
    }
}

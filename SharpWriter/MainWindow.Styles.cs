using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Styles of your own (Phase 42): Format ▸ Style ▸ Styles, New Style from
// Selection, and Update Style to Match Selection. Every change to a style is
// one undo step, the style sheet and its paragraphs together.
public partial class MainWindow : IStyleHost
{
    public StyleSheet DocumentStyles => Editor.Document.Styles;

    public int ParagraphsIn(string style) =>
        Editor.Document.Paragraphs.Count(p => string.Equals(p.Format.StyleName, style, StringComparison.OrdinalIgnoreCase));

    public void ApplyStyleByName(string name) => ApplyStyle(name);

    /// <summary>The sheet and paragraphs as they are to be, as one undo step.</summary>
    private void Restyle(StyleSheet sheet, System.Collections.Generic.IReadOnlyList<Paragraph> paragraphs, string said)
    {
        var document = Editor.Document;
        var caret = Editor.Selection;
        Editor.RestyleDocument(paragraphs, new DocumentState(sheet, document.Adventure, document.Comments, document.FinalSection));
        Editor.SetSelection(Math.Min(caret.Start, Editor.Document.Length), Math.Min(caret.Start + caret.Length, Editor.Document.Length));
        SyncToolbarToCaret();
        SetStatus(said);
    }

    /// <summary>A name no style has yet: "Style 1", "Style 2"…</summary>
    private string FreshStyleName()
    {
        for (var n = 1; ; n++)
            if (!DocumentStyles.Contains($"Style {n}")) return $"Style {n}";
    }

    /// <summary>A style made from the caret's paragraph, named and adjusted in the style dialog, then applied to the selection.</summary>
    public async Task<string?> NewStyleAsync(Window owner)
    {
        var paragraph = Editor.CurrentParagraphFormat;
        var basis = DocumentStyles.Get(paragraph.StyleName);
        var start = StyleSheet.FromFormatting(FreshStyleName(), Editor.CurrentFormat, paragraph,
                                              new ParagraphStyle { OutlineLevel = basis.OutlineLevel, NextStyle = basis.NextStyle });
        var made = await StyleWindow.ShowAsync(owner, start, DocumentStyles, null, Editor, PickerFor);
        if (made == null) return null;

        // The paragraphs it was made from take it at once, as in Word, in the same undo step; their look is its own, so nothing moves.
        var (at, length) = Editor.Selection;
        var from = Editor.Document.Locate(at).Index;
        var to = Editor.Document.Locate(at + length).Index;
        var paragraphs = Editor.Document.Paragraphs.Select((p, i) =>
        {
            if (i < from || i > to) return p;
            var previous = DocumentStyles.Get(p.Format.StyleName).Character;
            var runs = p.Runs.Select(r => r.WithFormat(StyleSheet.Restamp(r.Format, previous, made.Character))).ToList();
            return new Paragraph(runs, StyleSheet.ApplyTo(p.Format, made) with
            {
                SectionEnd = p.Format.SectionEnd, BreakBefore = p.Format.BreakBefore, Table = p.Format.Table, Cell = p.Format.Cell, Nested = p.Format.Nested,
            });
        }).ToList();
        Restyle(DocumentStyles.With(made), paragraphs, $"Style \"{made.Name}\" made, and applied");
        return made.Name;
    }

    public async Task<bool> ModifyStyleAsync(Window owner, string name)
    {
        var style = DocumentStyles.Get(name);
        var changed = await StyleWindow.ShowAsync(owner, style, DocumentStyles, style.Name, Editor, PickerFor);
        if (changed == null || changed == style) return false;

        var (sheet, paragraphs) = StyleSheet.Redefine(DocumentStyles, Editor.Document.Paragraphs, style.Name, changed);
        Restyle(sheet, paragraphs, changed.Name == style.Name ? $"Style \"{changed.Name}\" changed" : $"Style \"{style.Name}\" is now \"{changed.Name}\"");
        return true;
    }

    public void DeleteStyleByName(string name)
    {
        if (StyleSheet.IsBuiltIn(name) || !DocumentStyles.Contains(name)) return;
        var used = ParagraphsIn(name);
        var (sheet, paragraphs) = StyleSheet.Delete(DocumentStyles, Editor.Document.Paragraphs, name);
        Restyle(sheet, paragraphs, $"Style \"{name}\" deleted" + (used > 0 ? $"; its {used} paragraph{(used == 1 ? " is" : "s are")} Normal" : ""));
    }

    /// <summary>The style redefined as the caret's paragraph looks: its lettering and paragraph formatting.</summary>
    public void UpdateStyleToMatch(string name)
    {
        var style = DocumentStyles.Get(name);
        var updated = StyleSheet.FromFormatting(style.Name, Editor.CurrentFormat, Editor.CurrentParagraphFormat, style);
        var (sheet, paragraphs) = StyleSheet.Redefine(DocumentStyles, Editor.Document.Paragraphs, style.Name, updated);
        Restyle(sheet, paragraphs, $"Style \"{style.Name}\" updated to match");
    }

    private void OnStylesDialog(object? sender, RoutedEventArgs e) =>
        _ = StylesWindow.ShowAsync(this, this, Editor.CurrentStyleName);

    private async void OnNewStyle(object? sender, RoutedEventArgs e) => await NewStyleAsync(this);

    private void OnUpdateStyle(object? sender, RoutedEventArgs e) => UpdateStyleToMatch(Editor.CurrentStyleName);
}

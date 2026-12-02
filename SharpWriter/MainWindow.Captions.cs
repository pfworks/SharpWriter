using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Insert ▸ Caption and Insert ▸ Table of Figures (Phase 44).
public partial class MainWindow
{
    /// <summary>The label the last caption was given: offered first next time, as Word does.</summary>
    private string _captionLabel = Captions.Labels[0];

    private async void OnInsertCaption(object? sender, RoutedEventArgs e)
    {
        var document = Editor.Document;
        var caret = Editor.CaretParagraph;

        // In a table, the caption goes outside it: above its first row or below its last.
        var (first, last) = (caret, caret);
        if (document.Paragraphs[caret].Format.InTable)
        {
            while (first > 0 && document.Paragraphs[first - 1].Format.InTable) first--;
            while (last + 1 < document.Paragraphs.Count && document.Paragraphs[last + 1].Format.InTable) last++;
        }
        var inTable = first != last || document.Paragraphs[caret].Format.InTable;

        int Before(string label, int index) =>
            document.Paragraphs.Take(index).SelectMany(p => p.Runs)
                .Count(r => r.Sequence is { } s && string.Equals(Captions.FieldLabel(s.Label), Captions.FieldLabel(label), StringComparison.OrdinalIgnoreCase));

        var labels = Captions.LabelsIn(document.Paragraphs).ToList();
        if (!labels.Contains(_captionLabel, StringComparer.OrdinalIgnoreCase)) labels.Add(_captionLabel);
        var choice = await CaptionWindow.ShowAsync(this, labels, _captionLabel, (label, above) => Before(label, above ? first : last + 1), inTable);
        if (choice == null) return;
        _captionLabel = choice.Label;

        // The Caption style, added to an older document that has none, in the same undo step.
        var sheet = document.Styles.Contains(Captions.CaptionStyle) ? document.Styles
            : document.Styles.With(StyleSheet.CreateDefault(document.Styles.Get(StyleSheet.NormalStyle).Character).Get(Captions.CaptionStyle));
        var caption = Captions.Make(choice.Label, choice.Format, choice.Words, sheet.Get(Captions.CaptionStyle));
        var at = choice.Above ? first : last + 1;
        var paragraphs = document.Paragraphs.ToList();
        paragraphs.Insert(at, caption);
        Editor.RestyleDocument(paragraphs, new DocumentState(sheet, document.Adventure, document.Comments, document.FinalSection));

        // The caret at the caption's end, to go on typing its words.
        var end = Editor.Document.StartOfParagraph(at) + caption.Length;
        Editor.SetSelection(end, end);
        var number = PageNumbering.Format(Before(choice.Label, at) + 1, choice.Format);
        SetStatus($"Caption \"{choice.Label} {number}\" inserted {(choice.Above ? "above" : "below")}: its number counts itself");
        Editor.Focus();
    }

    /// <summary>Insert ▸ Table of Figures ▸ a label: a list of its captions, with their pages, live.</summary>
    private async void OnInsertFigures(object? sender, RoutedEventArgs e)
    {
        if (Editor.Document.Paragraphs[Editor.CaretParagraph].Format.InTable)
        {
            SetStatus("A table of figures goes in the body of the document, not in a table");
            return;
        }
        var label = sender is MenuItem { Tag: string tagged } ? tagged : null;
        if (label == null)
        {
            label = await NameWindow.ShowAsync(this, "Table of Figures", "Caption label:", _captionLabel,
                                               "The label whose captions it lists: Figure, Table, Equation, or one of your own.");
            if (string.IsNullOrWhiteSpace(label)) return;
            label = label.Trim();
        }

        var title = label switch { "Figure" => "Figures", "Table" => "Tables", "Equation" => "Equations", _ => label + "s" };
        Editor.InsertContents(new TocContent { Title = title, Caption = label, Levels = 1 });
        var count = Captions.Of(Editor.Document.Paragraphs, label).Count;
        SetStatus(count == 0 ? $"Table of {title.ToLowerInvariant()} inserted: Insert ▸ Caption adds to it"
                             : $"Table of {title.ToLowerInvariant()} inserted, listing {count}: Ctrl+click an entry to go to it");
        Editor.Focus();
    }
}

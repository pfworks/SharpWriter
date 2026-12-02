using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Controls;
using SharpWriter.TextMode;

namespace SharpWriter;

public partial class WordCountWindow : DialogWindowBase
{
    public WordCountWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Shows counts for <paramref name="selection"/> when something is selected,
    /// otherwise for the whole document — the behaviour Word has.
    /// </summary>
    public static Task ShowAsync(Window owner, string documentText, string? selection)
    {
        var hasSelection = !string.IsNullOrEmpty(selection);
        var stats = DocumentStats.Compute(hasSelection ? selection : documentText);

        if (owner is ITextScreenHost { InTextScreen: true } host)
        {
            var box = new TextDialog("Word Count", 36, 12);
            box.Add(TextLabel.Literal(hasSelection ? "Selected text" : "Whole document", 2, 1, bright: true));

            var rows = new (string Label, int Value)[]
            {
                ("Words", stats.Words),
                ("Characters", stats.Characters),
                ("Characters (no spaces)", stats.CharactersNoSpaces),
                ("Paragraphs", stats.Paragraphs),
                ("Lines", stats.Lines),
                ("Pages", stats.Pages),
            };
            for (var i = 0; i < rows.Length; i++)
            {
                var value = Format(rows[i].Value);
                box.Add(TextLabel.Literal(rows[i].Label, 2, 3 + i));
                box.Add(TextLabel.Literal(value, 32 - value.Length, 3 + i, bright: true));
            }

            box.Buttons(("OK", "ok", true, true));
            return host.ShowTextDialogAsync(box);
        }

        var dialog = new WordCountWindow();
        dialog.ScopeText.Text = hasSelection ? "Selected text" : "Whole document";
        dialog.WordsValue.Text = Format(stats.Words);
        dialog.CharsValue.Text = Format(stats.Characters);
        dialog.CharsNoSpaceValue.Text = Format(stats.CharactersNoSpaces);
        dialog.ParagraphsValue.Text = Format(stats.Paragraphs);
        dialog.LinesValue.Text = Format(stats.Lines);
        dialog.PagesValue.Text = Format(stats.Pages);

        return dialog.ShowDialog(owner);
    }

    private static string Format(int value) =>
        value.ToString("N0", CultureInfo.CurrentCulture);
}

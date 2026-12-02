using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Insert ▸ Index: how the index is set, Word's look to begin with (two
/// columns, the pages after a comma, no letter headings). With the caret on
/// an index, it shows that one's, to change it.
/// </summary>
public partial class IndexWindow : DialogWindowBase
{
    public IndexWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The index chosen, or null for Cancel. <paramref name="entries"/> is how many entries the marks make, for the note under the choices.</summary>
    public static Task<IndexContent?> ShowAsync(Window owner, IndexContent current, int entries, bool changing)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, current, entries, changing);

        var dialog = new IndexWindow();
        dialog.ColumnsBox.ItemsSource = new[] { "1", "2", "3", "4" };
        dialog.ColumnsBox.SelectedIndex = System.Math.Clamp(current.Columns, 1, 4) - 1;
        dialog.LettersCheck.IsChecked = current.LetterHeadings;
        dialog.RightAlignCheck.IsChecked = current.RightAlign;
        dialog.CountText.Text = Note(entries, changing);
        if (changing) dialog.TitleText.Text = "Index (changing the one at the caret)";
        return dialog.ShowDialog<IndexContent?>(owner);
    }

    private static string Note(int entries, bool changing) =>
        (entries == 0 ? "Nothing is marked yet: Insert ▸ Mark Index Entry (Alt+Shift+X) marks an entry, and the index lists it."
                      : $"The marks make {entries} entr{(entries == 1 ? "y" : "ies")}.") +
        " The index is always up to date" + (changing ? "." : ", and opening this with the caret on it changes it.");

    internal IndexContent Chosen => new()
    {
        Columns = System.Math.Max(0, ColumnsBox.SelectedIndex) + 1,
        LetterHeadings = LettersCheck.IsChecked == true,
        RightAlign = RightAlignCheck.IsChecked == true,
    };

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<IndexContent?> ShowTextAsync(ITextScreenHost host, IndexContent current, int entries, bool changing)
    {
        var box = new TextDialog("Index", 56, 12);
        box.Add(TextLabel.Literal("Columns", 2, 1, bright: true));
        var columns = box.Add(new TextRadioGroup(new[] { "_1", "_2", "_3", "_4" }, System.Math.Clamp(current.Columns, 1, 4) - 1) { Column = 2, Row = 2 });
        var letters = box.Add(new TextCheck("_Letter headings", current.LetterHeadings) { Column = 18, Row = 2 });
        var right = box.Add(new TextCheck("_Right align page numbers", current.RightAlign) { Column = 18, Row = 4 });
        box.Add(TextLabel.Literal(entries == 0 ? "Nothing is marked yet: Alt+Shift+X marks." : $"{entries} entries.", 2, 7));
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        return new IndexContent { Columns = columns.Selected + 1, LetterHeadings = letters.IsChecked, RightAlign = right.IsChecked };
    }
}

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SharpWriter.Keyboard;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// What every function key does on every layer, and the active keymap's
/// bindings. Built from the same tables that drive the keys, so the reference
/// cannot fall out of date with them.
/// </summary>
public partial class KeyboardHelpWindow : DialogWindowBase
{
    public KeyboardHelpWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close();

    public static Task ShowAsync(Window owner, KeyboardMode mode)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
        {
            // The same reference as lines of text, scrolled with the arrow keys.
            var box = new TextDialog("Keyboard Reference", 72, 22);
            box.Add(new TextPane(ReferenceLines(mode)) { Column = 2, Row = 1, Width = 66, Height = 16 });
            box.Buttons(("Close", "close", true, true));
            return host.ShowTextDialogAsync(box);
        }

        var dialog = new KeyboardHelpWindow();
        dialog.Load(mode);
        return dialog.ShowDialog(owner);
    }

    private void Load(KeyboardMode mode)
    {
        Heading("Function keys");
        Note("Hold Shift, Ctrl or Alt and the bar along the bottom shows that layer.");

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,*,*,*"),
            Margin = new Avalonia.Thickness(0, 2, 0, 8),
        };

        string[] headers = { "", "Key", "Shift", "Ctrl", "Alt" };
        for (var c = 0; c < headers.Length; c++) Cell(grid, 0, c, headers[c], bold: true);

        for (var n = 1; n <= 10; n++)
        {
            Cell(grid, n, 0, $"F{n}", bold: true);
            var layers = new[] { FunctionKeyLayer.Plain, FunctionKeyLayer.Shift, FunctionKeyLayer.Ctrl, FunctionKeyLayer.Alt };
            for (var l = 0; l < layers.Length; l++)
                Cell(grid, n, l + 1, FunctionKeyMap.Find(n, layers[l])?.Label ?? "");
        }

        Body.Children.Add(grid);

        Heading("Menus");
        Note("Alt and the underlined letter opens a menu; the underlined letter alone then picks an item. " +
             "F10 gives the menu bar focus without Alt — the way in when emacs keys have Alt.");

        switch (mode)
        {
            case KeyboardMode.WordStar:
                Heading("WordStar keys (active)");
                Note("^ means Ctrl. After ^K, ^Q, ^O or ^P the second key works with or without Ctrl; Esc cancels.");
                foreach (var (keys, what) in WordStarKeys.Reference().OrderBy(r => r.Keys.Length > 2).ThenBy(r => r.Keys))
                    Row(keys, what);
                break;

            case KeyboardMode.Emacs:
                Heading("Emacs keys (active)");
                foreach (var (keys, what) in EmacsReference) Row(keys, what);
                break;

            default:
                Note("Tools > Keyboard switches to emacs or WordStar keys; Ctrl+F7 cycles through them.");
                break;
        }
    }

    /// <summary>
    /// The reference as plain lines, for the text screen: the same tables, a
    /// heading marked with '#'. Function keys as one row per key, its four
    /// layers in columns.
    /// </summary>
    private static IReadOnlyList<string> ReferenceLines(KeyboardMode mode)
    {
        var lines = new List<string>
        {
            "#Function keys",
            "Hold Shift, Ctrl or Alt: the bottom line shows that layer.",
            "",
            $"{"",-5}{"Key",-11}{"Shift",-11}{"Ctrl",-11}{"Alt",-11}",
        };

        var layers = new[] { FunctionKeyLayer.Plain, FunctionKeyLayer.Shift, FunctionKeyLayer.Ctrl, FunctionKeyLayer.Alt };
        for (var n = 1; n <= 10; n++)
            lines.Add($"{"F" + n,-5}" + string.Concat(layers.Select(l => $"{FunctionKeyMap.Find(n, l)?.Label ?? "",-11}")));

        lines.Add("");
        lines.Add("#Menus");
        lines.Add("Alt and a letter, or F10 or Alt alone and then a letter. Arrows,");
        lines.Add("Enter and Esc move about; a letter picks from the menu that is open.");

        switch (mode)
        {
            case KeyboardMode.WordStar:
                lines.Add("");
                lines.Add("#WordStar keys (active)");
                lines.Add("^ is Ctrl. After ^K ^Q ^O ^P the second key needs no Ctrl.");
                foreach (var (keys, what) in WordStarKeys.Reference().OrderBy(r => r.Keys.Length > 2).ThenBy(r => r.Keys))
                    lines.Add($"{keys,-8}{what}");
                break;

            case KeyboardMode.Emacs:
                lines.Add("");
                lines.Add("#Emacs keys (active)");
                foreach (var (keys, what) in EmacsReference) lines.Add($"{keys,-12}{what}");
                break;
        }

        return lines;
    }

    /// <summary>The emacs keys, as the reference and the user manual list them.</summary>
    public static readonly (string Keys, string What)[] EmacsReference =
    {
        ("C-f / C-b", "Forward / back a character"),
        ("C-n / C-p", "Next / previous line"),
        ("C-a / C-e", "Start / end of line"),
        ("M-f / M-b", "Forward / back a word"),
        ("C-d / M-d", "Delete character / word"),
        ("C-k", "Kill to end of line"),
        ("C-Space", "Set mark"),
        ("C-w / M-w", "Kill / copy region"),
        ("C-y", "Yank"),
        ("C-g", "Quit"),
        ("Esc", "Meta prefix"),
    };

    private void Heading(string text) =>
        Body.Children.Add(new TextBlock
        {
            Text = text,
            FontWeight = FontWeight.Bold,
            FontSize = 13,
            Margin = new Avalonia.Thickness(0, 6, 0, 0),
        });

    private void Note(string text) =>
        Body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Classes = { "dim" } });

    private void Row(string keys, string what)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*") };
        var key = new TextBlock { Text = keys, FontFamily = new FontFamily("Consolas"), FontWeight = FontWeight.Bold };
        var description = new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(description, 1);
        row.Children.Add(key);
        row.Children.Add(description);
        Body.Children.Add(row);
    }

    private static void Cell(Grid grid, int row, int column, string text, bool bold = false)
    {
        while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        var block = new TextBlock
        {
            Text = text,
            FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
            Margin = new Avalonia.Thickness(0, 1, 12, 1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(block, row);
        Grid.SetColumn(block, column);
        grid.Children.Add(block);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Insert ▸ Symbol ▸ More Symbols: every character Unicode names, by block
/// or found by name, code or the character itself, in any font; the recently
/// used along the bottom. Insert puts the selected one in and leaves the
/// dialog open for the next, as Word's does. On the text screen it is a box
/// of DOS code page 437, with a field for any code.
/// </summary>
public partial class SymbolWindow : DialogWindowBase
{
    /// <summary>Fonts made of symbols, offered after the document fonts.</summary>
    public static readonly IReadOnlyList<string> SymbolFonts = new[] { "Segoe UI Symbol", "Segoe UI Emoji", "Wingdings", "Webdings", "Symbol" };

    private UnicodeCatalog? _catalog;
    private string _caretFont = "";
    private List<string> _recent = new();
    private Action<string, string?>? _insert;
    private List<UnicodeBlock> _blocks = new();

    public SymbolWindow()
    {
        InitializeComponent();
        SymbolsGrid.SelectionChanged += Show;
        SymbolsGrid.Chosen += _ => Insert();
        RecentGrid.SelectionChanged += code =>
        {
            if (code < 0 || !RecentGrid.IsFocused && !RecentGrid.IsPointerOver) return;
            GoTo(code);
        };
        RecentGrid.Chosen += _ => Insert();
    }

    protected override void CancelDialog() => Close();

    /// <summary>
    /// Opens the picker. <paramref name="insert"/> puts a symbol in at the
    /// caret, in the font named (null: the caret's own).
    /// </summary>
    public static Task ShowAsync(Window owner, string caretFont, IEnumerable<string> fonts, IReadOnlyList<string> recent, Action<string, string?> insert)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, insert);

        var dialog = new SymbolWindow();
        dialog.Open(SymbolData.Catalog, caretFont, fonts, recent, insert);
        dialog.Opened += (_, _) => dialog.SearchBox.Focus();
        return dialog.ShowDialog(owner);
    }

    /// <summary>Fills the dialog: the caret's font, the blocks, and the last symbol used, selected.</summary>
    public void Open(UnicodeCatalog? catalog, string caretFont, IEnumerable<string> fonts, IReadOnlyList<string> recent, Action<string, string?> insert)
    {
        _catalog = catalog;
        _caretFont = caretFont;
        _recent = recent.ToList();
        _insert = insert;

        var offered = new[] { caretFont }.Concat(fonts).Concat(SymbolFonts).Distinct().ToList();
        FontBox.ItemsSource = offered.Select((f, i) => i == 0 ? f + " (the text's)" : f).ToList();
        FontBox.SelectedIndex = 0;
        RecentGrid.GlyphFont = caretFont;   // the recent keep no font: shown, and inserted, in the text's

        _blocks = catalog?.Blocks.Where(b => catalog.CharactersIn(b).Count > 0).ToList() ?? new List<UnicodeBlock>();
        BlockBox.ItemsSource = _blocks.Select(b => b.Name).ToList();
        ShowRecent();

        var first = _recent.Select(UnicodeCatalog.SingleCodePoint).FirstOrDefault(c => c != null) ?? 0x2192;
        GoTo(first);
        if (catalog == null) NoteText.Text = "The character names could not be read: only the recently used are shown.";
    }

    /// <summary>The font chosen in the box.</summary>
    public string ChosenFont
    {
        get
        {
            var fonts = (IReadOnlyList<string>)FontBox.ItemsSource!;
            var text = FontBox.SelectedIndex <= 0 ? _caretFont : fonts[FontBox.SelectedIndex];
            return text;
        }
    }

    /// <summary>Shows a character's block with it selected (a search is cleared).</summary>
    public void GoTo(int codePoint)
    {
        if (_catalog?.BlockOf(codePoint) is not { } block) return;
        SearchBox.Text = "";
        var index = _blocks.IndexOf(block);
        if (BlockBox.SelectedIndex != index) BlockBox.SelectedIndex = index;   // fills the grid
        else SymbolsGrid.Characters = _catalog.CharactersIn(block);
        SymbolsGrid.Select(codePoint);
    }

    private void OnBlockChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_catalog == null || BlockBox.SelectedIndex < 0) return;
        SymbolsGrid.Characters = _catalog.CharactersIn(_blocks[BlockBox.SelectedIndex]);
    }

    private void OnFontChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (FontBox.ItemsSource == null) return;
        SymbolsGrid.GlyphFont = ChosenFont;
        Preview.FontFamily = new FontFamily(ChosenFont);
        Show(SymbolsGrid.SelectedCharacter);
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text ?? "";
        if (_catalog == null || query.Trim().Length == 0)
        {
            if (BlockBox.SelectedIndex < 0 && _blocks.Count > 0) BlockBox.SelectedIndex = 0;
            return;
        }
        var found = _catalog.Search(query, 512);
        BlockBox.SelectedIndex = -1;
        SymbolsGrid.Characters = found;
        if (found.Count == 0) { Preview.Text = ""; NameText.Text = "Nothing found"; CodeText.Text = ""; NoteText.Text = "Try fewer words, or the start of one."; }
    }

    /// <summary>Enter in the search box inserts what it found first; Down goes into the grid.</summary>
    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SymbolsGrid.SelectedCharacter >= 0) { Insert(); e.Handled = true; }
        else if (e.Key == Key.Down) { SymbolsGrid.Focus(); e.Handled = true; }
    }

    /// <summary>The selected character's preview, name, code and block.</summary>
    private void Show(int codePoint)
    {
        InsertButton.IsEnabled = codePoint >= 0;
        if (codePoint < 0) return;
        var name = _catalog?.NameOf(codePoint);
        Preview.Text = char.ConvertFromUtf32(codePoint);
        NameText.Text = name == null ? "(no name)" : UnicodeCatalog.TitleCase(name);
        var block = _catalog?.BlockOf(codePoint)?.Name;
        CodeText.Text = $"{AltX.ToCode(codePoint)}{(block == null ? "" : " · " + block)}   (type {codePoint:X4} then Alt+X)";
        NoteText.Text = HasGlyph(ChosenFont, codePoint) ? "" : $"Not in {ChosenFont}: shown, and printed, from another font that has it.";
    }

    private static bool HasGlyph(string font, int codePoint) =>
        !FontManager.Current.TryGetGlyphTypeface(new Typeface(font), out var glyphs) ||
        glyphs.TryGetGlyph((uint)codePoint, out var glyph) && glyph != 0;

    private void ShowRecent() =>
        RecentGrid.Characters = _recent.Select(UnicodeCatalog.SingleCodePoint).Where(c => c != null).Select(c => c!.Value).ToList();

    private void OnInsert(object? sender, RoutedEventArgs e) => Insert();

    /// <summary>Puts the selected character in, and keeps the dialog open for the next.</summary>
    private void Insert()
    {
        var fromRecent = RecentGrid.IsFocused;
        var code = fromRecent ? RecentGrid.SelectedCharacter : SymbolsGrid.SelectedCharacter;
        if (code < 0) return;
        var symbol = char.ConvertFromUtf32(code);
        _insert?.Invoke(symbol, fromRecent || FontBox.SelectedIndex <= 0 ? null : ChosenFont);
        _recent = RecentSymbols.Use(_recent, symbol);
        ShowRecent();
        Show(code);
    }

    // ========================================
    // THE TEXT SCREEN: CODE PAGE 437
    // ========================================

    /// <summary>The 256 DOS characters in a box, and a field for any code; Insert puts one in and closes.</summary>
    private static async Task ShowTextAsync(ITextScreenHost host, Action<string, string?> insert)
    {
        var box = new TextDialog("Symbol", 54, 23);
        var grid = box.Add(new TextCharGrid(0x10) { Column = 3, Row = 1 });
        var info = box.Add(TextLabel.Literal("", 3, 18));
        box.Add(new TextLabel("Or a _code:") { Column = 3, Row = 19 });
        var code = box.Add(new TextField("") { Column = 15, Row = 19, Width = 12 });
        box.Add(TextLabel.Literal("(2192, U+2192)", 29, 19));

        void Describe(int index)
        {
            var c = Cp437.At(index);
            var name = c == '\0' ? null : SymbolData.Catalog?.NameOf(c);
            info.Text = c == '\0' ? "(nothing: byte 00)" : $"{index:X2} = {AltX.ToCode(c)} {(name == null ? "" : UnicodeCatalog.TitleCase(name))}".TrimEnd();
        }
        grid.SelectionChanged += Describe;
        grid.Chosen += _ => box.Close("insert");
        Describe(grid.Selected);
        box.Focus(grid);
        box.Buttons(("_Insert", "insert", true, false), ("Close", "close", false, true));
        box.OnButton = id => id != "insert" || code.Text.Trim().Length == 0 || AltX.FromCode(code.Text.Trim()) != null;

        if (await host.ShowTextDialogAsync(box) != "insert") return;
        var typed = code.Text.Trim();
        var symbol = typed.Length > 0 ? AltX.FromCode(typed) : Cp437.At(grid.Selected) is var c && c != '\0' ? c.ToString() : null;
        if (symbol != null) insert(symbol, null);
    }
}

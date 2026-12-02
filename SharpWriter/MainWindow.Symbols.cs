using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SharpWriter.Model;

namespace SharpWriter;

// Insert ▸ Symbol: the recently used, then More Symbols (SymbolWindow); and
// Word's Alt+X, which turns a hex code before the caret into its character
// and back (DocumentEditor.Symbols.cs, Model/Cp437.cs's AltX).
public partial class MainWindow
{
    private void SetUpSymbols()
    {
        BuildSymbolMenu();

        // The names are read in the background, then the menu is named with them.
        Task.Run(() => SymbolData.Catalog).ContinueWith(_ => Dispatcher.UIThread.Post(BuildSymbolMenu));
    }

    /// <summary>
    /// The submenu: each recent symbol with its code and name (1-9, 0, then
    /// A-J for access keys), then More Symbols. Rebuilt when one is used, so
    /// the text screen, which draws the real menus, shows the same.
    /// </summary>
    private void BuildSymbolMenu()
    {
        var catalog = SymbolData.IsLoaded ? SymbolData.Catalog : null;
        const string keys = "1234567890ABCDEFGHIJ";
        var items = _prefs.RecentSymbols.Take(RecentSymbols.Most).Select((symbol, i) =>
        {
            var code = UnicodeCatalog.SingleCodePoint(symbol);
            var name = code is { } c ? catalog?.NameOf(c) : null;
            var item = new MenuItem
            {
                Header = $"_{keys[i]}  {symbol}   {(name == null ? (code is { } cp ? AltX.ToCode(cp) : "") : UnicodeCatalog.TitleCase(name))}",
                Tag = symbol,
            };
            item.Click += (_, _) => { InsertSymbol(symbol, null); Editor.Focus(); };
            return (object)item;
        }).ToList();

        items.Add(new Separator());
        var more = new MenuItem { Header = "_More Symbols...", Name = "MenuMoreSymbols" };
        more.Click += OnMoreSymbols;
        items.Add(more);
        MenuSymbol.ItemsSource = items;
    }

    private async void OnMoreSymbols(object? sender, RoutedEventArgs e)
    {
        await SymbolWindow.ShowAsync(this, Editor.CurrentFormat.FontFamily, FontFamilies, _prefs.RecentSymbols, InsertSymbol);
        Editor.Focus();
    }

    /// <summary>Puts a symbol in at the caret, in the font named (null: the caret's), and makes it the most recent.</summary>
    private void InsertSymbol(string symbol, string? fontFamily)
    {
        Editor.InsertSymbol(symbol, fontFamily);
        _prefs.RecentSymbols = RecentSymbols.Use(_prefs.RecentSymbols, symbol);
        BuildSymbolMenu();
    }

    /// <summary>Alt+X: a code before the caret to its character, or a character to its code.</summary>
    private void ConvertCodeAtCaret()
    {
        if (!Editor.ConvertCode()) SetStatus("Alt+X: type a character's code (2192, U+2192) and press Alt+X, or press it after a character for its code");
    }
}

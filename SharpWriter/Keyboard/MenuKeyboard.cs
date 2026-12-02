using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace SharpWriter.Keyboard;

/// <summary>
/// Makes the menus fully keyboard-driven, filling two gaps in Avalonia 11.1.
///
/// <list type="bullet">
/// <item><b>Letters inside an open menu.</b> Avalonia matches a letter
/// against the first access key registered anywhere under the menu bar, and
/// the top-level headers register first — so with View open, H opened Help
/// rather than View's own T_heme. Here a letter is resolved against the
/// items of the menu actually open, the way every Windows program behaves.</item>
/// <item><b>F10.</b> Avalonia has no handling for it at all. Here it opens the
/// menu bar for the keyboard, and pressing it again closes it.</item>
/// </list>
///
/// Found by the input harness, driving the real window with real key events —
/// which is also how this is checked.
/// </summary>
public sealed class MenuKeyboard
{
    private readonly Menu _menu;
    private IInputElement? _restoreFocus;

    public MenuKeyboard(Window window, Menu menu)
    {
        _menu = menu;

        // Tunnelling from the window: events from inside a menu's popup route
        // out through its logical parent, so this sees them first.
        window.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>The menu bar open for the keyboard, as F10 or the F-key bar's Menu key.</summary>
    public void Toggle()
    {
        // Text mode puts the menu bar away and draws its own.
        if (!_menu.IsEffectivelyVisible) return;

        if (_menu.IsOpen)
        {
            Close();
            return;
        }

        _restoreFocus = TopLevel.GetTopLevel(_menu)?.FocusManager?.GetFocusedElement();
        _menu.Open();
    }

    private void Close()
    {
        _menu.Close();
        _restoreFocus?.Focus();
        _restoreFocus = null;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (!_menu.IsEffectivelyVisible) return;

        if (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.None)
        {
            Toggle();
            e.Handled = true;
            return;
        }

        if (!_menu.IsOpen) return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        if (e.Key is < Key.A or > Key.Z && e.Key is < Key.D0 or > Key.D9) return;

        // The innermost open menu: the one whose own items are on show.
        var open = Innermost(_menu.Items.OfType<MenuItem>());
        if (open == null) return;   // only the bar is active: Avalonia's top-level matching is right

        var letter = e.Key is >= Key.A and <= Key.Z
            ? (char)('A' + (e.Key - Key.A))
            : (char)('0' + (e.Key - Key.D0));

        var target = open.Items.OfType<MenuItem>()
            .FirstOrDefault(item => item.IsEffectivelyEnabled && AccessKeyOf(item) == letter);

        // A letter this menu does not use does nothing, rather than wandering
        // off to whichever other menu happens to own it.
        e.Handled = true;
        if (target == null) return;

        if (target.Items.Count > 0)
        {
            target.Open();
            target.Focus();
            return;
        }

        target.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Close();
    }

    private static MenuItem? Innermost(System.Collections.Generic.IEnumerable<MenuItem> items)
    {
        foreach (var item in items)
        {
            if (!item.IsSubMenuOpen) continue;
            return Innermost(item.Items.OfType<MenuItem>()) ?? item;
        }
        return null;
    }

    /// <summary>The character after the underscore in a header, upper-cased; '\0' when there is none.</summary>
    public static char AccessKeyOf(MenuItem item)
    {
        var header = item.Header?.ToString() ?? "";
        var at = header.IndexOf('_');
        return at >= 0 && at + 1 < header.Length ? char.ToUpperInvariant(header[at + 1]) : '\0';
    }
}

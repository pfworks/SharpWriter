using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;

namespace SharpWriter;

/// <summary>
/// Common behaviour for SharpWriter's dialogs: the themed client-area title bar
/// (so dialogs follow the DOS/phosphor palettes instead of showing OS chrome),
/// drag-to-move, and Escape-to-cancel.
/// </summary>
public abstract class DialogWindowBase : Window
{
    protected DialogWindowBase()
    {
        Classes.Add("dialog");
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.NoChrome;
        ExtendClientAreaTitleBarHeightHint = -1;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
    }

    protected void OnDialogTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.ClickCount == 1 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    protected void OnDialogCloseClick(object? sender, RoutedEventArgs e) => CancelDialog();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CancelDialog();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    /// <summary>
    /// What the title-bar X and the Escape key do. Modal dialogs override this
    /// to close with a meaningful result instead of a bare <c>Close()</c>.
    /// </summary>
    protected virtual void CancelDialog() => Close();
}

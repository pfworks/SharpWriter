using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Dice (Phase 32): Tools ▸ Dice Roller, and a roll written in the text rolled
// where it is (Ctrl+click, or the right-click menu's Roll), said in the
// status bar and kept with the roller's history.
public partial class MainWindow
{
    private async void OnDiceRoller(object? sender, RoutedEventArgs e)
    {
        await DiceWindow.ShowAsync(this, text => Editor.InsertText(text));
        Editor.Focus();
    }

    /// <summary>A roll written in the text, rolled: what came up, in the status bar.</summary>
    private void RollFromText(string expression)
    {
        var (result, error) = Dice.Roll(expression);
        if (result == null)
        {
            SetStatus(error ?? $"{expression} is not a roll");
            return;
        }
        DiceWindow.Remember(result);
        SetStatus($"Rolled {result.Described}{(result.Natural is { } natural ? "  " + natural : "")}");
    }
}

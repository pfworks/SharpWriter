using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Input;
using SharpWriter.Model;

namespace SharpWriter;

// Dice in the text (Phase 32): a roll written in a line — "7 (2d6)", "1d8 + 2",
// "d20" — can be rolled where it is: Ctrl+click it, or right-click it for
// "Roll 2d6". The window rolls it and says what came up.
public partial class DocumentEditor
{
    /// <summary>Raised when a roll in the text is asked for, with the roll written.</summary>
    public event Action<string>? DiceRollRequested;

    /// <summary>The roll written at an offset in the text, and where it is; null for none.</summary>
    public (int Start, int Length, string Expression)? DiceAt(int offset)
    {
        if (offset < 0 || offset > _document.Length) return null;
        var (index, inner) = _document.Locate(offset);
        var paragraph = _document.Paragraphs[index];
        if (Dice.ExpressionAt(paragraph.Text, inner) is not { } found) return null;
        return (_document.StartOfParagraph(index) + found.Start, found.Length, found.Expression);
    }

    /// <summary>The roll under a point, if the point is over one's characters.</summary>
    private string? DiceAtPoint(Point point)
    {
        if (_lines.Count == 0) return null;
        var offset = OffsetFromPoint(point);
        return DiceAt(offset) is { } found && offset < found.Start + found.Length ? found.Expression : null;
    }

    /// <summary>Ctrl+click on a roll in the text: asks for it rolled and returns true.</summary>
    private bool ClickDice(Point point, KeyModifiers modifiers)
    {
        if (!modifiers.HasFlag(KeyModifiers.Control) || DiceAtPoint(point) is not { } expression) return false;
        DiceRollRequested?.Invoke(expression);
        return true;
    }

    /// <summary>The right-click menu's item for a roll in the text.</summary>
    private void AddDiceItems(List<Avalonia.Controls.Control> items, string expression)
    {
        var roll = new Avalonia.Controls.MenuItem { Header = $"Roll {expression}" };
        roll.Click += (_, _) => DiceRollRequested?.Invoke(expression);
        items.Add(roll);
    }
}

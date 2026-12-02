using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Keyboard;

/// <summary>Which modifier is held, and so which row of the F-key legend applies.</summary>
public enum FunctionKeyLayer
{
    Plain,
    Shift,
    Ctrl,
    Alt,
}

/// <summary>One function key on one layer: what the legend says, and what it does.</summary>
public sealed record FunctionKeyBinding(int Number, FunctionKeyLayer Layer, string Label, AppCommand Command);

/// <summary>
/// F1–F10, on four layers.
///
/// Each key keeps a theme down its column — F2 is files, F3 is searching, F5
/// is output — so the Shift, Ctrl and Alt variants of a key are related, the
/// way WordPerfect's keyboard template arranged them. The conventions every
/// Windows program shares are kept where they are: F1 is Help, F3 and
/// Shift+F3 find next and previous, F10 is the menu bar and Alt+F4 exits.
///
/// UI-free, so the table itself can be tested: no key bound twice, no label
/// too long for its cell. Keys are numbers; the window maps F1–F10 onto them.
/// </summary>
public static class FunctionKeyMap
{
    /// <summary>Longest label a cell of the legend can show without truncating.</summary>
    public const int MaxLabel = 7;

    public static IReadOnlyList<FunctionKeyBinding> All { get; } = new FunctionKeyBinding[]
    {
        new(1, FunctionKeyLayer.Plain, "Help", AppCommand.Help),
        new(2, FunctionKeyLayer.Plain, "Save", AppCommand.Save),
        new(3, FunctionKeyLayer.Plain, "Next", AppCommand.FindNext),
        new(4, FunctionKeyLayer.Plain, "Go To", AppCommand.GoTo),
        new(5, FunctionKeyLayer.Plain, "Preview", AppCommand.PrintPreview),
        new(6, FunctionKeyLayer.Plain, "View", AppCommand.CycleView),
        new(7, FunctionKeyLayer.Plain, "Spell", AppCommand.ToggleSpelling),
        new(8, FunctionKeyLayer.Plain, "Words", AppCommand.WordCount),
        new(9, FunctionKeyLayer.Plain, "Table", AppCommand.InsertTable),
        new(10, FunctionKeyLayer.Plain, "Menu", AppCommand.Menu),

        new(2, FunctionKeyLayer.Shift, "Save As", AppCommand.SaveAs),
        new(3, FunctionKeyLayer.Shift, "Prev", AppCommand.FindPrevious),
        new(4, FunctionKeyLayer.Shift, "Setup", AppCommand.PageSetup),
        new(5, FunctionKeyLayer.Shift, "Print", AppCommand.Print),
        new(6, FunctionKeyLayer.Shift, "Theme", AppCommand.CycleTheme),
        new(7, FunctionKeyLayer.Shift, "Synonym", AppCommand.Thesaurus),
        new(9, FunctionKeyLayer.Shift, "Picture", AppCommand.InsertPicture),

        new(2, FunctionKeyLayer.Ctrl, "Open", AppCommand.Open),
        new(3, FunctionKeyLayer.Ctrl, "Find", AppCommand.Find),
        new(4, FunctionKeyLayer.Ctrl, "Headers", AppCommand.HeaderFooter),
        new(5, FunctionKeyLayer.Ctrl, "Fit Pg", AppCommand.FitPage),
        new(6, FunctionKeyLayer.Ctrl, "Toolbar", AppCommand.ToggleToolbar),
        new(7, FunctionKeyLayer.Ctrl, "Keys", AppCommand.CycleKeyboard),
        new(9, FunctionKeyLayer.Ctrl, "Merge", AppCommand.MergeCells),

        new(2, FunctionKeyLayer.Alt, "New", AppCommand.New),
        new(3, FunctionKeyLayer.Alt, "Replace", AppCommand.Replace),
        new(4, FunctionKeyLayer.Alt, "Exit", AppCommand.Exit),
        new(5, FunctionKeyLayer.Alt, "Fit Wd", AppCommand.FitWidth),
        new(6, FunctionKeyLayer.Alt, "100%", AppCommand.ZoomReset),
        new(9, FunctionKeyLayer.Alt, "Split", AppCommand.SplitCells),
    };

    /// <summary>The binding for a key on a layer, or null where the key is free.</summary>
    public static FunctionKeyBinding? Find(int number, FunctionKeyLayer layer) =>
        All.FirstOrDefault(b => b.Number == number && b.Layer == layer);

    /// <summary>The ten cells of one layer's legend, free keys included as null.</summary>
    public static IReadOnlyList<FunctionKeyBinding?> Layer(FunctionKeyLayer layer) =>
        Enumerable.Range(1, 10).Select(n => Find(n, layer)).ToList();

    /// <summary>The layer a set of held modifiers selects; Ctrl wins over Shift, as on the template.</summary>
    public static FunctionKeyLayer LayerFor(bool shift, bool ctrl, bool alt) =>
        alt ? FunctionKeyLayer.Alt :
        ctrl ? FunctionKeyLayer.Ctrl :
        shift ? FunctionKeyLayer.Shift :
        FunctionKeyLayer.Plain;

}

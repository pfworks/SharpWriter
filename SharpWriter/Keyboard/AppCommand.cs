namespace SharpWriter.Keyboard;

/// <summary>
/// The application-level commands that something other than a menu can ask
/// for — the function-key bar, WordStar's ^K and ^Q commands. One vocabulary,
/// executed in one place (<c>MainWindow.Execute</c>), so a key on the F-key bar
/// and the same command reached through WordStar cannot behave differently.
/// </summary>
public enum AppCommand
{
    None,

    Help,
    New,
    Open,
    Save,
    SaveAs,
    Exit,

    // The window's documents (12.2).
    NextDocument,
    PreviousDocument,
    CloseDocument,

    Find,
    FindNext,
    FindPrevious,
    Replace,
    GoTo,

    PageSetup,
    HeaderFooter,
    PrintPreview,
    Print,

    CycleView,
    CycleTheme,
    CycleKeyboard,
    Thesaurus,
    ToggleToolbar,
    ZoomReset,
    FitPage,
    FitWidth,

    ToggleSpelling,
    WordCount,

    InsertTable,
    InsertPicture,
    MergeCells,
    SplitCells,

    /// <summary>Gives the menu bar keyboard focus, as F10 does in every Windows program.</summary>
    Menu,

    // Formatting, routed through the window so the toolbar stays in step and
    // an armed format applies to the next character typed — exactly as when
    // the toolbar's own buttons are used.
    Bold,
    Italic,
    Underline,
    Strikethrough,
    AlignCenter,
    ToggleJustify,
}

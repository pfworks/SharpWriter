using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using SharpWriter;
using SharpWriter.Keyboard;
using SharpWriter.Model;

// Drives the real MainWindow with real key events, on Avalonia's headless
// platform. There is no OS window: nothing can take focus from the user or
// swallow keystrokes meant for another program, which is the whole reason
// this harness exists rather than input automation against the live app.
//
// Settings, autosave and the dictionary go to a throwaway directory, never
// the user's own profile.

var sandbox = Path.Combine(Path.GetTempPath(), "sharpwriter-input-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(sandbox);
Environment.SetEnvironmentVariable(AppPaths.OverrideVariable, sandbox);

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var shots = Path.Combine(AppContext.BaseDirectory, "shots");
Directory.CreateDirectory(shots);

var failures = 0;
void Check(string what, bool ok, string detail = "")
{
    Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
    if (!ok) failures++;
}

var window = new MainWindow { Width = 1000, Height = 700 };
window.Show();
Pump();

var menu = window.FindControl<Menu>("MainMenu")!;
var editor = window.CurrentEditor;
var bar = window.FindControl<FunctionKeyBar>("FunctionKeys")!;

const BindingFlags Priv = BindingFlags.NonPublic | BindingFlags.Instance;
T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, Priv)!.GetValue(window)!;

// ---- input helpers -------------------------------------------------------

// After each pump, `editor` is the front document's: opening a file can bring a new tab forward.
void Pump()
{
    Dispatcher.UIThread.RunJobs();
    editor = window.CurrentEditor;
}

void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
{
    window.KeyPressQwerty(key, modifiers);
    window.KeyReleaseQwerty(key, modifiers);
    Pump();
}

/// <summary>Ctrl+letter, as WordStar's keys are typed.</summary>
void Ctrl(PhysicalKey key) => Press(key, RawInputModifiers.Control);

void Type(string text)
{
    window.KeyTextInput(text);
    Pump();
}

/// <summary>
/// A letter typed plainly: its key goes down, then its text arrives — the
/// order a real keyboard produces, and the case WordStar must swallow after
/// a prefix.
/// </summary>
void Letter(PhysicalKey key, string text)
{
    window.KeyPressQwerty(key, RawInputModifiers.None);
    window.KeyTextInput(text);
    window.KeyReleaseQwerty(key, RawInputModifiers.None);
    Pump();
}

void CloseMenus()
{
    foreach (var item in menu.Items.OfType<MenuItem>()) item.Close();
    menu.Close();   // the bar itself, not only its dropdowns
    Pump();
}

void CloseDialogs()
{
    foreach (var owned in window.OwnedWindows.ToList()) owned.Close();
    Pump();
}

void Fresh(string text)
{
    window.CurrentTab.FilePath = null;      // a new document: not the file the last check saved
    editor.Document = TextDocument.FromText(text);
    editor.SetSelection(0, 0);
    editor.Focus();
    Pump();
}

void Shot(TopLevel what, string name)
{
    // A layout change is only on screen once a frame has been rendered after it.
    Pump();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    using var frame = what.CaptureRenderedFrame();
    frame?.Save(Path.Combine(shots, name + ".png"));
}

// =========================================================================
Console.WriteLine("Menus: every command has its own key");
// =========================================================================

var problems = new List<string>();
void Audit(string path, IEnumerable<object?> items)
{
    var seen = new Dictionary<char, string>();
    foreach (var item in items.OfType<MenuItem>())
    {
        var header = item.Header?.ToString() ?? "";
        var name = $"{path} > {header.Replace("_", "").Trim('●', '✓', ' ')}";
        var at = header.IndexOf('_');

        // The recent-files placeholder is a disabled label, not a command.
        if (item.IsEnabled && (at < 0 || at + 1 >= header.Length)) problems.Add($"no key: {name}");
        else if (at >= 0)
        {
            var key = char.ToUpperInvariant(header[at + 1]);
            if (seen.TryGetValue(key, out var other)) problems.Add($"{key} twice: {name} / {other}");
            else seen[key] = name;
        }
        if (item.Items.Count > 0) Audit(name, item.Items);
    }
}
Audit("", menu.Items);
Check("no menu has two items on one key, and every item has one",
      problems.Count == 0, string.Join("; ", problems));

// Every menu shown: the Adventure menu only appears for an adventure.
var tops = menu.Items.OfType<MenuItem>().Where(m => m.IsVisible).ToList();
var unreachable = new List<string>();
foreach (var top in tops)
{
    var header = top.Header!.ToString()!;
    var letter = char.ToUpperInvariant(header[header.IndexOf('_') + 1]);
    Press(PhysicalKey.A + (letter - 'A'), RawInputModifiers.Alt);
    if (!top.IsSubMenuOpen) unreachable.Add(header.Replace("_", ""));
    CloseMenus();
}
Check("Alt+letter opens every top-level menu", unreachable.Count == 0,
      unreachable.Count == 0 ? $"{tops.Count} menus" : "not: " + string.Join(", ", unreachable));

// A command three levels down, by keys alone: View > Theme > Amber.
Press(PhysicalKey.V, RawInputModifiers.Alt);
Letter(PhysicalKey.H, "h");
Letter(PhysicalKey.A, "a");
Check("Alt+V, H, A reaches View > Theme > Amber", Field<string>("_currentTheme") == "amber",
      Field<string>("_currentTheme"));
CloseMenus();

// Letters resolve against the open menu, not the whole bar: with View open,
// H is View's own T_heme, not the top-level _Help.
Press(PhysicalKey.V, RawInputModifiers.Alt);
Letter(PhysicalKey.H, "h");
var themeMenu = tops.First(t => t.Header!.ToString() == "_View").Items.OfType<MenuItem>()
    .First(i => i.Header!.ToString() == "T_heme");
Check("a letter inside an open menu picks that menu's item",
      themeMenu.IsSubMenuOpen && !tops.Last().IsSubMenuOpen);
CloseMenus();

// A letter the open menu does not use goes nowhere.
Press(PhysicalKey.V, RawInputModifiers.Alt);
Letter(PhysicalKey.Q, "q");
Check("a letter the open menu does not use is ignored",
      tops.Count(t => t.IsSubMenuOpen) == 1 && tops.First(t => t.Header!.ToString() == "_View").IsSubMenuOpen);
CloseMenus();

Fresh("one two three");
Press(PhysicalKey.F10);
var barOpen = menu.IsOpen;
Letter(PhysicalKey.E, "e");
Check("F10 then a letter opens a menu without Alt", barOpen && tops[1].IsSubMenuOpen,
      $"bar {barOpen}, Edit open {tops[1].IsSubMenuOpen}");
Check("and the letter is not typed into the document", editor.Text == "one two three", editor.Text);
CloseMenus();

Press(PhysicalKey.F10);
Press(PhysicalKey.F10);
Check("F10 twice opens and closes the bar", !menu.IsOpen);

// The whole route by keys alone: F10, T (Tools), K (Keyboard), W (WordStar), then back.
Press(PhysicalKey.F10);
Letter(PhysicalKey.T, "t");
Letter(PhysicalKey.K, "k");
Letter(PhysicalKey.W, "w");
Check("F10, T, K, W switches to WordStar keys",
      Field<KeyboardMode>("_keyboardMode") == KeyboardMode.WordStar && !menu.IsOpen);
Press(PhysicalKey.F10);
Letter(PhysicalKey.T, "t");
Letter(PhysicalKey.K, "k");
Letter(PhysicalKey.S, "s");
Check("and F10, T, K, S back to standard", Field<KeyboardMode>("_keyboardMode") == KeyboardMode.Standard);

// =========================================================================
Console.WriteLine("Function keys");
// =========================================================================

Fresh("one two three");
window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.Control);
Pump();
var held = bar.Layer;
window.KeyReleaseQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
Pump();
Check("holding Ctrl shows the Ctrl layer, letting go the plain one",
      held == FunctionKeyLayer.Ctrl && bar.Layer == FunctionKeyLayer.Plain, $"{held} then {bar.Layer}");

window.KeyPressQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.Shift);
Pump();
Shot(window, "fkeys-shift");
window.KeyReleaseQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.None);
Pump();
Shot(window, "fkeys-plain");

var view = editor.ViewMode;
var seen = new List<EditorViewMode> { view };
for (var i = 0; i < 3; i++)
{
    Press(PhysicalKey.F6);
    seen.Add(editor.ViewMode);
}
Check("F6 steps through draft, page layout and text mode, and back",
      seen.Take(3).Distinct().Count() == 3 && editor.ViewMode == view, string.Join(" -> ", seen));

var theme = Field<string>("_currentTheme");
Press(PhysicalKey.F6, RawInputModifiers.Shift);
Check("Shift+F6 moves to the next theme", Field<string>("_currentTheme") != theme,
      $"{theme} -> {Field<string>("_currentTheme")}");

var toolbar = window.FindControl<Control>("ToolbarBorder")!;
var shown = toolbar.IsVisible;
Press(PhysicalKey.F6, RawInputModifiers.Control);
Check("Ctrl+F6 toggles the toolbar", toolbar.IsVisible != shown);
Press(PhysicalKey.F6, RawInputModifiers.Control);

editor.Zoom = 1.5;
Press(PhysicalKey.F6, RawInputModifiers.Alt);
Check("Alt+F6 returns to 100%", Math.Abs(editor.Zoom - 1.0) < 0.001, $"{editor.Zoom:F2}");

Press(PhysicalKey.F1);
var help = window.OwnedWindows.OfType<KeyboardHelpWindow>().FirstOrDefault();
Check("F1 opens the keyboard reference", help != null);
if (help != null) Shot(help, "help-standard");
CloseDialogs();

// Clicking a cell is the same as pressing its key.
var before = editor.ViewMode;
var cellCentre = bar.TranslatePoint(new Point(bar.Bounds.Width * 5.5 / 10, bar.Bounds.Height / 2), window)!.Value;
window.MouseDown(cellCentre, MouseButton.Left);
window.MouseUp(cellCentre, MouseButton.Left);
Pump();
Check("clicking the F6 cell changes the view", editor.ViewMode != before);
window.Execute(AppCommand.CycleView);
window.Execute(AppCommand.CycleView);

// =========================================================================
Console.WriteLine("Keyboard modes");
// =========================================================================

Fresh("one two three");
Press(PhysicalKey.F7, RawInputModifiers.Control);
Check("Ctrl+F7 cycles to emacs", Field<KeyboardMode>("_keyboardMode") == KeyboardMode.Emacs);

Press(PhysicalKey.F, RawInputModifiers.Alt);
Check("in emacs mode Alt+F is forward-word, not the File menu",
      editor.CaretIndex == 4 && !tops[0].IsSubMenuOpen, $"caret {editor.CaretIndex}");

Press(PhysicalKey.F10);
Letter(PhysicalKey.F, "f");
Check("but F10 still reaches the menus", tops[0].IsSubMenuOpen);
CloseMenus();

Press(PhysicalKey.F7, RawInputModifiers.Control);
Check("Ctrl+F7 again: WordStar", Field<KeyboardMode>("_keyboardMode") == KeyboardMode.WordStar);

// =========================================================================
Console.WriteLine("WordStar");
// =========================================================================

var wordStar = window.CurrentTab.WordStar;

Fresh("The quick brown fox\njumps over the lazy dog\nand runs away");
Ctrl(PhysicalKey.D); Ctrl(PhysicalKey.D);
Check("^D moves right", editor.CaretIndex == 2, $"{editor.CaretIndex}");
Ctrl(PhysicalKey.S);
Check("^S moves left — and does not save", editor.CaretIndex == 1 &&
      !window.OwnedWindows.Any(), $"{editor.CaretIndex}");
Ctrl(PhysicalKey.F);
Check("^F moves a word right", editor.CaretIndex == 4, $"{editor.CaretIndex}");
Ctrl(PhysicalKey.X);
Check("^X moves down a line", editor.CaretIndex > 20 && editor.CaretIndex < 44, $"{editor.CaretIndex}");
Ctrl(PhysicalKey.E);
Check("^E moves back up", editor.CaretIndex < 20, $"{editor.CaretIndex}");
Ctrl(PhysicalKey.Q); Letter(PhysicalKey.D, "d");
Check("^QD goes to the end of the line", editor.CaretIndex == 19, $"{editor.CaretIndex}");
Ctrl(PhysicalKey.Q); Letter(PhysicalKey.C, "c");
Check("^QC goes to the end of the document", editor.CaretIndex == editor.Text.Length);
Ctrl(PhysicalKey.Q); Letter(PhysicalKey.R, "r");
Check("^QR goes to the start", editor.CaretIndex == 0);
Check("a prefix's second key is never typed", editor.Text.StartsWith("The quick"), editor.Text[..9]);

// Ctrl pressed again between the two keys leaves the prefix waiting.
Ctrl(PhysicalKey.Q);
window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.Control);
Pump();
Ctrl(PhysicalKey.C);
window.KeyReleaseQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
Pump();
Check("^Q, Ctrl again, ^C still means ^QC", editor.CaretIndex == editor.Text.Length);

// Blocks: mark "quick ", copy it to the end, move it, delete it.
Fresh("The quick brown fox");
editor.SetSelection(4, 4);
Ctrl(PhysicalKey.K); Letter(PhysicalKey.B, "b");
editor.SetSelection(10, 10);
Ctrl(PhysicalKey.K); Letter(PhysicalKey.K, "k");
Check("^KB ^KK marks a block", wordStar.Block == (4, 10) && editor.MarkedBlock == (4, 6),
      $"{wordStar.Block}");

editor.SetSelection(19, 19);
Ctrl(PhysicalKey.K); Letter(PhysicalKey.C, "c");
Check("^KC copies it to the cursor", editor.Text == "The quick brown foxquick ", editor.Text);
Check("and the copy becomes the block", wordStar.Block == (19, 25), $"{wordStar.Block}");

Ctrl(PhysicalKey.U);
Check("^U undoes the copy", editor.Text == "The quick brown fox", editor.Text);

editor.SetSelection(4, 4);
Ctrl(PhysicalKey.K); Letter(PhysicalKey.B, "b");
editor.SetSelection(10, 10);
Ctrl(PhysicalKey.K); Letter(PhysicalKey.K, "k");
editor.SetSelection(19, 19);
Ctrl(PhysicalKey.K); Letter(PhysicalKey.V, "v");
Check("^KV moves the block", editor.Text == "The brown foxquick ", editor.Text);
Ctrl(PhysicalKey.U);
Check("and one ^U puts it all back", editor.Text == "The quick brown fox", editor.Text);

editor.SetSelection(4, 4);
Ctrl(PhysicalKey.K); Letter(PhysicalKey.B, "b");
editor.SetSelection(10, 10);
Ctrl(PhysicalKey.K); Letter(PhysicalKey.K, "k");
editor.SetSelection(0, 0);
Type("Oh, ");
Check("typing before a block carries its markers with it", wordStar.Block == (8, 14), $"{wordStar.Block}");
Ctrl(PhysicalKey.K); Letter(PhysicalKey.Y, "y");
Check("^KY deletes the block", editor.Text == "Oh, The brown fox", editor.Text);

// Place markers survive edits too.
Fresh("alpha beta gamma");
editor.SetSelection(11, 11);
Ctrl(PhysicalKey.K); Letter(PhysicalKey.Digit3, "3");
editor.SetSelection(0, 0);
Type("NEW ");
editor.SetSelection(0, 0);
Ctrl(PhysicalKey.Q); Letter(PhysicalKey.Digit3, "3");
Check("^K3 / ^Q3 returns to the marked word after text moves it", editor.CaretIndex == 15,
      $"{editor.CaretIndex}");

// Deleting.
Fresh("alpha beta gamma");
Ctrl(PhysicalKey.G);
Check("^G deletes a character", editor.Text == "lpha beta gamma", editor.Text);
Ctrl(PhysicalKey.T);
Check("^T deletes a word", editor.Text == "beta gamma", editor.Text);

Fresh("first line\nsecond line\nthird");
Ctrl(PhysicalKey.X);
Ctrl(PhysicalKey.Y);
Check("^Y deletes the whole line", editor.Text == "first line\nthird", editor.Text.Replace("\n", "|"));

Fresh("hello");
editor.SetSelection(0, 5);
Ctrl(PhysicalKey.P); Letter(PhysicalKey.B, "b");
Check("^PB bolds the selection", editor.Document.CharacterFormatAt(1).Bold);

Fresh("abc");
editor.SetSelection(3, 3);
Type("def");
Check("ordinary typing still types", editor.Text == "abcdef", editor.Text);

Ctrl(PhysicalKey.K); Press(PhysicalKey.Escape);
Letter(PhysicalKey.G, "g");
Check("Esc cancels a prefix and the next key types", editor.Text == "abcdefg", editor.Text);

Press(PhysicalKey.F1);
help = window.OwnedWindows.OfType<KeyboardHelpWindow>().FirstOrDefault();
if (help != null) Shot(help, "help-wordstar");
CloseDialogs();

// =========================================================================
Console.WriteLine("Editing in text mode");
// =========================================================================

window.Execute(AppCommand.CycleKeyboard);   // WordStar -> Standard
while (editor.ViewMode != EditorViewMode.Text) window.Execute(AppCommand.CycleView);

Fresh("First line of text.\nSecond line.");
editor.SetSelection(5, 5);
Type("XYZ ");
Check("typing in text mode edits the real document",
      editor.Document.GetText() == "FirstXYZ  line of text.\nSecond line.", editor.Document.GetText());

Press(PhysicalKey.ArrowDown);
Check("arrows move between lines", editor.CaretIndex > 25, $"{editor.CaretIndex}");

Press(PhysicalKey.Z, RawInputModifiers.Control);
Check("and undo works as anywhere else", editor.Document.GetText() == "First line of text.\nSecond line.");

editor.SetSelection(0, 5);
Pump();
Shot(window, "text-mode-window");

while (editor.ViewMode != EditorViewMode.Draft) window.Execute(AppCommand.CycleView);

// =========================================================================
Console.WriteLine("The 80x25 screen");
// =========================================================================

var menuBar = window.FindControl<Control>("MenuBarBorder")!;
var statusBar = window.FindControl<Control>("StatusBarBorder")!;
var screen = window.FindControl<Control>("Screen")!;
var scroller = window.CurrentTab.Scroller;
var overlay = window.FindControl<SharpWriter.TextMode.CellCanvas>("TextOverlay")!;
var textMenu = Field<SharpWriter.TextMode.TextMenu>("_textMenu");
var statusCells = Field<SharpWriter.TextMode.CellBuffer>("_statusCells");
var overlayCells = Field<SharpWriter.TextMode.CellBuffer>("_overlayCells");

// A real Ctrl tap: earlier checks pressed Ctrl+keys without ever letting go
// of Ctrl itself, which only the key-up of Ctrl resets.
window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.Control);
window.KeyReleaseQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
Pump();

var zoomBefore = editor.Zoom;
var toolbarBefore = toolbar.IsVisible;
Fresh("The quick brown fox jumps over the lazy dog.\nSecond paragraph.");
window.Execute(AppCommand.CycleView);
window.Execute(AppCommand.CycleView);
Pump();

var cellSize = editor.TextCell;
Check("text mode puts the graphical chrome away",
      !menuBar.IsVisible && !toolbar.IsVisible && !statusBar.IsVisible);
Check("the screen is exactly 80 x 25 cells",
      Math.Abs(screen.Bounds.Width / cellSize.Width - 80) < 0.1 && Math.Abs(screen.Bounds.Height / cellSize.Height - 25) < 0.1,
      $"{screen.Bounds.Width / cellSize.Width:F2} x {screen.Bounds.Height / cellSize.Height:F2}");
// Layout rounds to whole pixels, so compare in cells.
Check("with 22 rows of document", Math.Abs(scroller.Bounds.Height / cellSize.Height - 22) < 0.1,
      $"{scroller.Bounds.Height / cellSize.Height:F2}");
Check("the status line shows where the cursor is", statusCells.RowText(0).Contains("Ln 1, Col 1"),
      statusCells.RowText(0).Trim());
Check("and the legend the function keys", statusCells.RowText(1).StartsWith("1Help"),
      statusCells.RowText(1).TrimEnd());
Shot(window, "screen");

Press(PhysicalKey.F10);
Check("F10 activates the text menu bar", textMenu.Active && textMenu.Depth == 0);
Press(PhysicalKey.ArrowDown);
Check("Down opens File", textMenu.Depth == 1 && overlayCells.RowText(2).Contains("New"),
      overlayCells.RowText(2).Trim());
Shot(window, "screen-file-menu");
Press(PhysicalKey.Escape);
Press(PhysicalKey.Escape);
Check("Esc twice leaves the menus", !textMenu.Active);

Press(PhysicalKey.V, RawInputModifiers.Alt);
Letter(PhysicalKey.H, "h");
Check("Alt+V then H opens View > Theme", textMenu.Depth == 2);
Shot(window, "screen-submenu");
Letter(PhysicalKey.G, "g");
Check("and G chooses Green Phosphor", Field<string>("_currentTheme") == "green" && !textMenu.Active,
      Field<string>("_currentTheme"));
Check("no menu letter was typed into the document",
      editor.Text == "The quick brown fox jumps over the lazy dog.\nSecond paragraph.", editor.Text);

window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
Pump();
Check("Alt alone activates the bar", textMenu.Active);
Press(PhysicalKey.Escape);

// The mouse: a click on a title opens it, a click on an item runs it.
var cellPoint = (int column, int row) => overlay.TranslatePoint(
    new Point((column + 0.5) * cellSize.Width, (row + 0.5) * cellSize.Height), window)!.Value;
var viewSlot = textMenu.BarSlots()[2];
window.MouseDown(cellPoint(viewSlot.Column + 1, 0), MouseButton.Left);
window.MouseUp(cellPoint(viewSlot.Column + 1, 0), MouseButton.Left);
Pump();
Check("clicking a title on the bar opens it", textMenu.Active && textMenu.Top == 2 && textMenu.Depth == 1);
window.MouseDown(cellPoint(70, 20), MouseButton.Left);
window.MouseUp(cellPoint(70, 20), MouseButton.Left);
Pump();
Check("clicking away closes it", !textMenu.Active);

// Chrome toggled in text mode applies on the way out, not in the screen.
Press(PhysicalKey.F6, RawInputModifiers.Control);
Check("Ctrl+F6 does not put a toolbar into the screen", !toolbar.IsVisible);
Press(PhysicalKey.F6, RawInputModifiers.Control);

// Emacs keeps Alt in text mode too, with the bar closed.
window.Execute(AppCommand.CycleKeyboard);   // Standard -> Emacs
editor.SetSelection(0, 0);
Press(PhysicalKey.F, RawInputModifiers.Alt);
Check("in emacs mode Alt+F is still forward-word", editor.CaretIndex == 4 && !textMenu.Active,
      $"caret {editor.CaretIndex}");
window.Execute(AppCommand.CycleKeyboard);   // -> WordStar
window.Execute(AppCommand.CycleKeyboard);   // -> Standard

// =========================================================================
Console.WriteLine("Dialogs on the text screen");
// =========================================================================

var dialogs = Field<List<SharpWriter.TextMode.TextDialog>>("_dialogs");
SharpWriter.TextMode.TextDialog? Top() => dialogs.Count == 0 ? null : dialogs[^1];

Fresh("line one\nline two\nline three");
Press(PhysicalKey.G, RawInputModifiers.Control);
Check("Go To opens as a text dialog, not a window",
      Top()?.Title == "Go To" && !window.OwnedWindows.Any(), Top()?.Title ?? "none");
Shot(window, "dialog-goto");
Letter(PhysicalKey.Digit3, "3");
Press(PhysicalKey.Enter);
Check("typing a number and Enter goes there", Top() == null && editor.CaretIndex == 18, $"caret {editor.CaretIndex}");

Press(PhysicalKey.F8);
Check("F8 shows the word count as a text dialog", Top()?.Title == "Word Count");
Shot(window, "dialog-wordcount");
Press(PhysicalKey.Escape);
Check("and Esc closes it", Top() == null);

Fresh("before");
editor.SetSelection(6, 6);
Press(PhysicalKey.F9);
Check("F9 asks for the table's size", Top()?.Title == "Insert Table");
Letter(PhysicalKey.Digit2, "2");          // columns, replacing the default
Press(PhysicalKey.Tab);
Letter(PhysicalKey.Digit4, "4");          // rows
Press(PhysicalKey.Enter);
var inserted = editor.Document.Tables().FirstOrDefault();
Check("and inserts a table that size", inserted is { ColumnCount: 2, RowCount: 4 },
      inserted == null ? "none" : $"{inserted.RowCount}x{inserted.ColumnCount}");

// A modified document asks before it is closed: the prompt is a text dialog too.
Type("x");
Press(PhysicalKey.W, RawInputModifiers.Control);
Check("the unsaved-changes prompt is a text dialog", Top()?.Controls.OfType<SharpWriter.TextMode.TextButton>().Count() == 3,
      Top()?.Title ?? "none");
Shot(window, "dialog-unsaved");
Press(PhysicalKey.Escape);
Check("and Esc is Cancel: the document stays", Top() == null && editor.Document.Tables().Any() && window.Tabs.Count == 1);

// Find: at the bottom of the screen, and F3 repeats it with the dialog gone.
Fresh("alpha beta alpha gamma alpha");
Press(PhysicalKey.F, RawInputModifiers.Control);
Check("Find opens as a text dialog", Top()?.Title == "Find");
Check("at the bottom of the screen, clear of the text",
      Top()?.Origin(80, 25).Row >= 10, $"row {Top()?.Origin(80, 25).Row}");
foreach (var ch in "alpha") Letter(PhysicalKey.A + (char.ToUpper(ch) - 'A'), ch.ToString());
Press(PhysicalKey.Enter);
Check("Enter finds the first match", editor.Selection == (0, 5), $"{editor.Selection}");
Shot(window, "dialog-find");
Press(PhysicalKey.Escape);
Press(PhysicalKey.F3);
Check("F3 then finds the next with no dialog", Top() == null && editor.Selection == (11, 5), $"{editor.Selection}");

// Regular expressions (12.1): a whole match selected, and a broken pattern said as it is typed.
Fresh("call 555-1234 or 555-98765");
Press(PhysicalKey.F, RawInputModifiers.Control);
var regexCheck = Top()!.Controls.OfType<SharpWriter.TextMode.TextCheck>().ElementAt(3);   // Match case, Whole word, Wrap around, Regex
if (!regexCheck.IsChecked) regexCheck.Activate();
var findField = Top()!.Controls.OfType<SharpWriter.TextMode.TextField>().First();
Top()!.Focus(findField);
findField.Text = "";
Type(@"\d{3}-\d+");
string FindSays() => string.Join(" ", Top()!.Controls.OfType<SharpWriter.TextMode.TextLabel>().Select(l => l.Text)).Trim();
Check("the text screen's Find has a Regex box, and counts a pattern's matches", regexCheck.IsChecked && FindSays().Contains("2 matches."), FindSays());
Press(PhysicalKey.Enter);
Check("Enter selects the whole first match", editor.Selection == (5, 8), $"{editor.Selection}");
Type("(");
Check("a broken pattern is said as it is typed", FindSays().Contains("Pattern error: Not enough )'s"), FindSays());
Shot(window, "dialog-find-regex");
regexCheck.Activate();                     // off again, for what follows
Press(PhysicalKey.Escape);

// Save As and Open through the text file dialog.
var savePath = Path.Combine(sandbox, "textmode-test.swdoc");
Fresh("Saved from text mode.");
Press(PhysicalKey.S, RawInputModifiers.Control | RawInputModifiers.Shift);
Check("Save As opens the text file dialog", Top()?.Title == "Save File", Top()?.Title ?? "none");
Shot(window, "dialog-save");
Type(savePath);
Press(PhysicalKey.Enter);
Check("typing a path saves there", Top() == null && File.Exists(savePath), savePath);

Fresh("something else");
Press(PhysicalKey.O, RawInputModifiers.Control);
if (Top()?.Title == "#Writer") Letter(PhysicalKey.D, "d");   // don't save the scratch text
Check("Open lists the directory it saved to", Top()?.Title == "Open File" &&
      Top()!.Controls.OfType<SharpWriter.TextMode.TextList>().Single().Items.Contains("textmode-test.swdoc"));
Shot(window, "dialog-open");
Type("textmode-test.swdoc");
Press(PhysicalKey.Enter);
Check("and opens the file", Top() == null && editor.Text == "Saved from text mode.", editor.Text);

// Page Setup: margins change the line length on the grid.
Press(PhysicalKey.F4, RawInputModifiers.Shift);
Check("Page Setup is a text dialog", Top()?.Title == "Page Setup");
Shot(window, "dialog-pagesetup");
var leftMargin = Top()!.Controls.OfType<SharpWriter.TextMode.TextField>().ElementAt(2);
Top()!.Focus(leftMargin);
Type("2");
Press(PhysicalKey.Enter);
Check("a 2-inch left margin shortens the line to 55 columns", editor.TextColumns == 55, $"{editor.TextColumns}");
Press(PhysicalKey.F4, RawInputModifiers.Shift);
Top()!.Focus(Top()!.Controls.OfType<SharpWriter.TextMode.TextField>().ElementAt(2));
Type("1");
Press(PhysicalKey.Enter);

// Header and footer.
Press(PhysicalKey.F4, RawInputModifiers.Control);
Check("Header and Footer is a text dialog", Top()?.Title == "Header and Footer");
Type("Page {page}");
Press(PhysicalKey.Enter);
Check("and sets the header", editor.Document.Header.Center == "Page {page}", editor.Document.Header.Center);

// Colour: the sixteen swatches.
Fresh("colour me");
editor.SetSelection(0, 6);
typeof(MainWindow).GetMethod("OnTextColorClick", BindingFlags.NonPublic | BindingFlags.Instance)!
    .Invoke(window, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
Pump();
Check("Text Colour shows swatches", Top()?.Controls.OfType<SharpWriter.TextMode.TextSwatches>().Any() == true);
Shot(window, "dialog-colour");
Press(PhysicalKey.ArrowRight);   // light grey -> dark grey
Press(PhysicalKey.Enter);
Check("and applies the CGA colour chosen", editor.Document.CharacterFormatAt(1).Foreground == "#555555",
      editor.Document.CharacterFormatAt(1).Foreground);

// The right-click menu, as a popup on the screen.
Fresh("right click here");
var spot = editor.TranslatePoint(new Point(editor.TextCell.Width * 12, editor.TextCell.Height / 2), window)!.Value;
window.MouseDown(spot, MouseButton.Right);
window.MouseUp(spot, MouseButton.Right);
Pump();
Check("right-click opens a text popup, not a graphical menu", textMenu.Active && textMenu.IsPopup);
Shot(window, "popup-context");
Press(PhysicalKey.Escape);
Check("and Esc closes it", !textMenu.Active);

// Print: listed and cancelled — never actually printed.
Press(PhysicalKey.F5, RawInputModifiers.Shift);
Check("Print is a text dialog", Top()?.Title == "Print");
Shot(window, "dialog-print");
Press(PhysicalKey.Escape);

Press(PhysicalKey.F1);
Check("the keyboard reference is a text dialog", Top()?.Title == "Keyboard Reference");
Press(PhysicalKey.PageDown);
Shot(window, "dialog-help");
Press(PhysicalKey.Escape);

void Invoke(string handler) =>
    typeof(MainWindow).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Instance)!
        .Invoke(window, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });

// Picture Size: a picture is one character; select it and ask.
byte[] png =
{
    0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
    0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02, 0x08, 0x02, 0x00, 0x00, 0x00, 0xFD, 0xD4, 0x9A,
    0x73, 0x00, 0x00, 0x00, 0x16, 0x49, 0x44, 0x41, 0x54, 0x78, 0x9C, 0x63, 0xFC, 0xCF, 0xC0, 0xF0,
    0x9F, 0x81, 0xE1, 0x3F, 0x00, 0x15, 0xC6, 0x03, 0xFA, 0x5E, 0x5E, 0x3A, 0x1B, 0x00, 0x00, 0x00,
    0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
};
var picture = new ImageContent
{
    Data = Convert.ToBase64String(png), Format = "png", PixelWidth = 2, PixelHeight = 2, Width = 144, Height = 144,
};
editor.Document = new TextDocument(new[] { new Paragraph(new[] { Run.ForImage(picture), new Run(" after") }, new ParagraphFormat()) });
editor.SelectRange(0, 1);
Pump();
Invoke("OnImageSize");
Check("Picture Size is a text dialog", Top()?.Title == "Picture");
Shot(window, "dialog-picture");
Top()!.Focus(Top()!.Controls.OfType<SharpWriter.TextMode.TextField>().First());
Type("1");
Press(PhysicalKey.Enter);
Check("and resizes the picture, keeping its shape",
      editor.Document.ImageAt(0) is { Width: 72, Height: 72 },
      editor.Document.ImageAt(0) is { } img ? $"{img.Width}x{img.Height}" : "none");

// Floated, and tight, from the same dialog, as one undo step.
editor.SelectRange(0, 1);
Pump();
Invoke("OnImageSize");
Press(PhysicalKey.R, RawInputModifiers.Alt);    // Left, text wraps _right
Press(PhysicalKey.T, RawInputModifiers.Alt);    // _Tight
Press(PhysicalKey.Enter);
Check("the picture dialog floats a picture and wraps it tight",
      editor.Document.ImageAt(0) is { Wrap: ImageWrap.Left, WrapStyle: ImageWrapStyle.Tight, Width: 72 },
      editor.Document.ImageAt(0) is { } floated ? $"{floated.Wrap} {floated.WrapStyle} {floated.Width}" : "none");
editor.PerformUndo();
Check("and one undo takes back both", editor.Document.ImageAt(0) is { Wrap: ImageWrap.None, WrapStyle: ImageWrapStyle.Square, Width: 72 });

// Split Cells refuses what cannot be done, and says why.
Fresh("x");
editor.SetSelection(1, 1);
editor.InsertTable(2, 2);
Pump();
Invoke("OnSplitCells");
Check("Split Cells is a text dialog", Top()?.Title == "Split Cells");
var split = Top()!.Controls.OfType<SharpWriter.TextMode.TextButton>().First();
Type("1");   // columns: 1 x 1 is no split at all
Check("an impossible split disables Split and explains",
      !split.Enabled && Top()!.Controls.OfType<SharpWriter.TextMode.TextLabel>().Any(l => l.Text.Contains("leave the cell")));
Press(PhysicalKey.Escape);

Invoke("OnAbout");
Check("About is a text dialog", Top()?.Title == "About #Writer");
Shot(window, "dialog-about");
Press(PhysicalKey.Enter);

Check("no graphical window opened along the way", !window.OwnedWindows.Any(),
      string.Join(",", window.OwnedWindows.Select(w => w.GetType().Name)));

// =========================================================================
Console.WriteLine("Palette fidelity and the CRT");
// =========================================================================

var crt = window.FindControl<SharpWriter.TextMode.CrtOverlay>("Crt")!;

void Theme(string id)
{
    for (var i = 0; i < 5 && Field<string>("_currentTheme") != id; i++) window.Execute(AppCommand.CycleTheme);
    Pump();
}

void View(EditorViewMode mode)
{
    for (var i = 0; i < 3 && editor.ViewMode != mode; i++) window.Execute(AppCommand.CycleView);
    Pump();
}

/// <summary>The rendered window as RGBA bytes, after a real frame.</summary>
(byte[] Pixels, int Width, int Height) Frame()
{
    Pump();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    using var bitmap = window.CaptureRenderedFrame()!;
    using var buffer = bitmap.Lock();
    var w = buffer.Size.Width;
    var h = buffer.Size.Height;
    var raw = new byte[buffer.RowBytes * h];
    System.Runtime.InteropServices.Marshal.Copy(buffer.Address, raw, 0, raw.Length);

    // Repack as tight RGBA whatever the format, so checks can read it plainly.
    var bgra = buffer.Format == Avalonia.Platform.PixelFormat.Bgra8888;
    var rgba = new byte[w * h * 4];
    for (var y = 0; y < h; y++)
    for (var x = 0; x < w; x++)
    {
        var s = y * buffer.RowBytes + x * 4;
        var d = (y * w + x) * 4;
        rgba[d] = raw[s + (bgra ? 2 : 0)];
        rgba[d + 1] = raw[s + 1];
        rgba[d + 2] = raw[s + (bgra ? 0 : 2)];
        rgba[d + 3] = raw[s + 3];
    }
    return (rgba, w, h);
}

(int R, int G, int B) At((byte[] Pixels, int Width, int Height) f, int x, int y)
{
    var i = (y * f.Width + x) * 4;
    return (f.Pixels[i], f.Pixels[i + 1], f.Pixels[i + 2]);
}

/// <summary>Pixels within a control's area close to a colour.</summary>
int Count((byte[] Pixels, int Width, int Height) f, Control area, Func<int, int, int, bool> match)
{
    var origin = area.TranslatePoint(new Point(0, 0), window)!.Value;
    var count = 0;
    for (var y = (int)origin.Y; y < Math.Min(f.Height, origin.Y + area.Bounds.Height); y++)
    for (var x = (int)origin.X; x < Math.Min(f.Width, origin.X + area.Bounds.Width); x++)
    {
        var (r, g, b) = At(f, x, y);
        if (match(r, g, b)) count++;
    }
    return count;
}

static bool Near(int r, int g, int b, int tr, int tg, int tb, int tolerance = 24) =>
    Math.Abs(r - tr) <= tolerance && Math.Abs(g - tg) <= tolerance && Math.Abs(b - tb) <= tolerance;

var redDocument = new TextDocument(new[]
{
    new Paragraph(new[]
    {
        new Run("RED RED RED RED RED RED", CharacterFormat.Default with { Foreground = "#D02020", FontSize = 28, Bold = true }),
    }, new ParagraphFormat()),
});

View(EditorViewMode.Draft);
Theme("modern");
Check("the modern theme has no tube", !crt.IsVisible);

// Colours first, with the tube off so glow and scanlines do not shift them.
Theme("dos");
Invoke("OnToggleCrt");
editor.Document = redDocument;
editor.SetSelection(0, 0);
var dosFrame = Frame();
Check("DOS Blue draws a document red as CGA red",
      Count(dosFrame, editor, (r, g, b) => Near(r, g, b, 0xAA, 0, 0, 12)) > 200 &&
      Count(dosFrame, editor, (r, g, b) => Near(r, g, b, 0xD0, 0x20, 0x20, 12)) == 0,
      $"CGA red {Count(dosFrame, editor, (r, g, b) => Near(r, g, b, 0xAA, 0, 0, 12))}px, document red {Count(dosFrame, editor, (r, g, b) => Near(r, g, b, 0xD0, 0x20, 0x20, 12))}px");
Check("but the document keeps its own red", editor.Document.CharacterFormatAt(1).Foreground == "#D02020");

Theme("amber");
var amberFrame = Frame();
// The document's red, anywhere at all. (Not "anything reddish": anti-aliased
// amber glyph edges drift towards red, but keep amber's zero blue; the
// document's red has blue in it.)
var documentRed = Count(amberFrame, editor, (r, g, b) => Near(r, g, b, 0xD0, 0x20, 0x20, 20));
var ambers = Count(amberFrame, editor, (r, g, b) => r > 80 && g > r * 0.55 && g < r * 0.8 && b < 40);
Check("an amber monitor shows that red as amber, never as red", documentRed == 0 && ambers > 200,
      $"document red {documentRed}px, amber {ambers}px");
Invoke("OnToggleCrt");   // the tube back on

// Modern Dark: a dark page, with the document's colours turned for it as drawn
// and never changed in the document.
Theme("modern-dark");
editor.Document = new TextDocument(new[]
{
    new Paragraph(new[] { new Run("NAVY NAVY NAVY NAVY", CharacterFormat.Default with { Foreground = "#1F3864", FontSize = 28, Bold = true }) }, new ParagraphFormat()),
    new Paragraph(new[] { new Run("HIGHLIGHTED TEXT", CharacterFormat.Default with { Highlight = "#FFFF00", FontSize = 28, Bold = true }) }, new ParagraphFormat()),
});
editor.SetSelection(0, 0);
var lightened = SharpWriter.TextMode.DisplayColourMap.Foreground("#1F3864", SharpWriter.TextMode.DisplayColours.Dark, "#000000");
var (tr, tg, tb) = (Convert.ToInt32(lightened[1..3], 16), Convert.ToInt32(lightened[3..5], 16), Convert.ToInt32(lightened[5..7], 16));
var darkFrame = Frame();
var darkPage = Count(darkFrame, editor, (r, g, b) => Near(r, g, b, 0x1F, 0x1F, 0x1F, 6));
var lightNavy = Count(darkFrame, editor, (r, g, b) => Near(r, g, b, tr, tg, tb, 16));
var paperNavy = Count(darkFrame, editor, (r, g, b) => Near(r, g, b, 0x1F, 0x38, 0x64, 10));
Check("Modern Dark draws the page dark, and navy text as a light blue", darkPage > 20000 && lightNavy > 200 && paperNavy == 0,
      $"dark page {darkPage}px, light blue {lightNavy}px, navy {paperNavy}px");
var yellow = Count(darkFrame, editor, (r, g, b) => Near(r, g, b, 0xFF, 0xFF, 0x00, 10));
var blackOnYellow = Count(darkFrame, editor, (r, g, b) => Near(r, g, b, 0, 0, 0, 10));
Check("a yellow highlight stays yellow, with dark text on it", yellow > 500 && blackOnYellow > 100,
      $"yellow {yellow}px, black {blackOnYellow}px");
Check("the document keeps its navy", editor.Document.CharacterFormatAt(1).Foreground == "#1F3864");
Check("and the white-page option is offered", window.FindControl<MenuItem>("MenuWhitePage")!.IsEnabled);
View(EditorViewMode.Page);
Shot(window, "theme-modern-dark-page");
View(EditorViewMode.Draft);

Invoke("OnToggleWhitePage");
var whiteFrame = Frame();
var whitePage = Count(whiteFrame, editor, (r, g, b) => Near(r, g, b, 0xFF, 0xFF, 0xFF, 4));
var navyOnWhite = Count(whiteFrame, editor, (r, g, b) => Near(r, g, b, 0x1F, 0x38, 0x64, 10));
Check("White Page in Dark Mode shows the page white, in the document's own navy", whitePage > 20000 && navyOnWhite > 200,
      $"white {whitePage}px, navy {navyOnWhite}px");
Check("with the chrome still dark", ((Avalonia.Media.ISolidColorBrush)Application.Current!.Resources["SwChromeBackground"]!).Color.R < 0x50);
View(EditorViewMode.Page);
Shot(window, "theme-modern-dark-white-page");
View(EditorViewMode.Draft);
Invoke("OnToggleWhitePage");

Invoke("OnThemeSystem");
Check("Match Windows is remembered as the choice and resolves to Modern or Modern Dark",
      Field<string>("_themeChoice") == "system" && Field<string>("_currentTheme") is "modern" or "modern-dark",
      $"{Field<string>("_themeChoice")} -> {Field<string>("_currentTheme")}");
Invoke("OnThemeModern");
Check("and another theme replaces the choice", Field<string>("_themeChoice") == "modern");
Check("the white-page option is only for the dark page", !window.FindControl<MenuItem>("MenuWhitePage")!.IsEnabled);
// The experimental themes: each machine's few colours, and document colours held to them.
Invoke("OnToggleCrt");   // the tube off, so scanlines do not shift the colours counted
editor.Document = new TextDocument(new[]
{
    new Paragraph(new[] { new Run("RED RED RED RED", CharacterFormat.Default with { Foreground = "#D02020", FontSize = 28, Bold = true }) }, new ParagraphFormat()),
    new Paragraph(new[] { new Run("HIGHLIGHTED TEXT", CharacterFormat.Default with { Highlight = "#FFFF00", FontSize = 28, Bold = true }) }, new ParagraphFormat()),
});
editor.SetSelection(0, 0);
foreach (var (item, id, shownRed) in new[]
         {
             ("MenuThemeMac", "mac", "#000000"), ("MenuThemeNext", "next", "#555555"),
             ("MenuThemeAtari", "atari", "#EE0000"), ("MenuThemeAmiga", "amiga", "#FF8800"),
         })
{
    typeof(MainWindow).GetMethod("OnThemeTagged", Priv)!
        .Invoke(window, new object?[] { window.FindControl<MenuItem>(item), new Avalonia.Interactivity.RoutedEventArgs() });
    Pump();
    var palette = ThemeCatalog.Get(id);
    var page = palette.EditorBg;
    var frame = Frame();
    int Px(string hex, int tolerance = 6) =>
        Count(frame, editor, (r, g, b) => Near(r, g, b, Convert.ToInt32(hex[1..3], 16), Convert.ToInt32(hex[3..5], 16), Convert.ToInt32(hex[5..7], 16), tolerance));
    var red = Px("#D02020", 12);
    var paperYellow = Px("#FFFF00", 12);
    var shownHighlight = SharpWriter.TextMode.DisplayColourMap.NearestOf("#FFFF00", palette.ScreenColours!, avoid: page);
    Check($"{palette.Label}: the yellow highlight shows as {shownHighlight}, never the page's own colour",
          shownHighlight != page && Px(shownHighlight) > 3000, $"{Px(shownHighlight)}px");
    Check($"{palette.Label}: chosen, its page drawn, the document's red as {shownRed} and no yellow",
          Field<string>("_currentTheme") == id && Px(page) > 20000 && Px(shownRed) > 300 && red == 0 && paperYellow == 0,
          $"page {Px(page)}px, {shownRed} {Px(shownRed)}px, red {red}px, yellow {paperYellow}px");
    View(EditorViewMode.Page);
    Shot(window, $"theme-{id}-page");
    View(EditorViewMode.Text);
    Shot(window, $"theme-{id}-text");
    View(EditorViewMode.Draft);
}
Check("the Experimental menu is marked while one of its themes is on",
      window.FindControl<MenuItem>("MenuThemeExperimental")!.Header?.ToString()?.StartsWith("●") == true);
window.Execute(AppCommand.CycleTheme);
Check("Shift+F6 from an experimental theme goes back to the main cycle", Field<string>("_currentTheme") == "modern",
      Field<string>("_currentTheme"));
Invoke("OnToggleCrt");

Theme("amber");   // the tube checks below are on amber

// The tube itself.
Fresh("");
var flat = Frame();
Check("on a retro theme the tube is on, and takes the glow path", crt.IsVisible && crt.LastPath == "glow", crt.LastPath);

var region = editor.TranslatePoint(new Point(editor.Bounds.Width * 0.6, 40), window)!.Value;
var rows = Enumerable.Range((int)region.Y, 24)
    .Select(y => Enumerable.Range((int)region.X, 60).Average(x => At(flat, x, y).R + At(flat, x, y).G))
    .ToList();
Check("scanlines: a flat screen is striped, darker every few rows",
      rows.Min() < rows.Max() * 0.85, $"rows {rows.Min():F0}..{rows.Max():F0}");
Shot(window, "crt-amber-draft");

View(EditorViewMode.Text);
Fresh("A curved screen.");
var curved = Frame();
var screenOrigin = screen.TranslatePoint(new Point(0, 0), window)!.Value;
var corner = At(curved, (int)screenOrigin.X + 1, (int)screenOrigin.Y + 1);
var barMiddle = At(curved, (int)(screenOrigin.X + screen.Bounds.Width / 2), (int)(screenOrigin.Y + editor.TextCell.Height / 2));
Check("the text screen is curved: the warp path", crt.LastPath == "warp", crt.LastPath);
Check("its corner falls away to black while the bar's middle stays lit",
      corner.R + corner.G + corner.B < 30 && barMiddle.R + barMiddle.G + barMiddle.B > 200,
      $"corner {corner}, bar {barMiddle}");
Check("the tube covers exactly the 80 x 25 screen",
      Math.Abs(crt.Bounds.Width - screen.Bounds.Width) < 1 && Math.Abs(crt.Bounds.Height - screen.Bounds.Height) < 1);
Shot(window, "crt-text-amber");

Theme("dos");
Press(PhysicalKey.F, RawInputModifiers.Alt);
Shot(window, "crt-text-dos-menu");
Press(PhysicalKey.Escape);
Press(PhysicalKey.Escape);

Invoke("OnToggleCrt");
var plain = Frame();
var plainCorner = At(plain, (int)screenOrigin.X + 1, (int)screenOrigin.Y + 1);
Check("View > CRT Effects off puts the screen back flat",
      !crt.IsVisible && plainCorner.R + plainCorner.G + plainCorner.B > 200, $"corner {plainCorner}");
Invoke("OnToggleCrt");

// The same screen in DOS Blue, with a menu down, to look at.
Theme("dos");
Fresh("Chapter One\nIt was a dark and stormy night; the rain fell in torrents.");
Press(PhysicalKey.O, RawInputModifiers.Alt);
Shot(window, "screen-dos-format-menu");
Press(PhysicalKey.Escape);
Press(PhysicalKey.Escape);

window.Execute(AppCommand.CycleView);       // Text -> Draft
Pump();
Check("leaving text mode brings the chrome back", menuBar.IsVisible && toolbar.IsVisible == toolbarBefore && statusBar.IsVisible);
Check("and the zoom it had", Math.Abs(editor.Zoom - zoomBefore) < 0.001, $"{editor.Zoom:F2}");

// =========================================================================
Console.WriteLine("Typewriter sounds");
// =========================================================================

var heard = new RecordingSound();
window.SoundOutput = heard;
string Heard() { var s = string.Join(" ", heard.Played); heard.Played.Clear(); return s; }

Theme("modern");
View(EditorViewMode.Draft);
Fresh("");
Letter(PhysicalKey.A, "a");
Check("sounds are off by default: typing is silent", Heard() == "" && !Field<bool>("_typewriterSounds"));

Invoke("OnToggleTypewriter");
Check("Tools > Typewriter Sounds turns them on, and the menu says so",
      Field<bool>("_typewriterSounds") && window.FindControl<MenuItem>("MenuTypewriter")!.Header!.ToString()!.StartsWith("✓"));

Fresh("");
Letter(PhysicalKey.H, "h");
Letter(PhysicalKey.I, "i");
Letter(PhysicalKey.Space, " ");
Press(PhysicalKey.Backspace);
Press(PhysicalKey.Enter);
Check("a letter strikes a key, the space bar thumps, Backspace and Return have their own",
      Heard() == "Key Key Space Backspace Return", editor.Text);

Press(PhysicalKey.ArrowLeft);
Press(PhysicalKey.Home);
Ctrl(PhysicalKey.B);
Check("moving about and Ctrl commands make no sound", Heard() == "");

editor.SelectAll();
window.Execute(AppCommand.FindNext);
Ctrl(PhysicalKey.Z);
Check("nor do edits that were not typed", Heard() == "");

// The margin bell: type a long line in text mode, where a line is a known
// number of columns, and listen for where it rings.
View(EditorViewMode.Text);
Fresh("");
var bellAt = new List<int>();
for (var i = 0; i < editor.TextColumns + 12; i++)
{
    Type("x");
    if (heard.Played.Contains(SharpWriter.Sound.TypewriterSound.Bell)) bellAt.Add(i + 1);
    heard.Played.Clear();
}
Check($"the margin bell rings once, {SharpWriter.Sound.MarginBell.WarningCharacters} characters before the end of a line",
      bellAt.Count == 1 && bellAt[0] == editor.TextColumns - SharpWriter.Sound.MarginBell.WarningCharacters + 1,
      $"rang at column(s) {string.Join(",", bellAt)} of {editor.TextColumns}");

Fresh("");
foreach (var word in "now is the time for all good men to come to the aid of the party and then some more words".Split(' '))
{
    Type(word);
    Type(" ");
}
var bells = heard.Played.Count(s => s == SharpWriter.Sound.TypewriterSound.Bell);
var lines = editor.Text.Length / editor.TextColumns + 1;
Check("and once on each line of wrapping prose", bells >= 1 && bells <= lines, $"{bells} bells over about {lines} lines");
heard.Played.Clear();
View(EditorViewMode.Draft);

window.Execute(AppCommand.CycleKeyboard);   // Standard -> Emacs
window.Execute(AppCommand.CycleKeyboard);   // -> WordStar
Fresh("abc");
editor.SetSelection(3, 3);
Ctrl(PhysicalKey.H);
Ctrl(PhysicalKey.S);
Ctrl(PhysicalKey.M);
Check("WordStar's ^H and ^M sound as Backspace and Return; ^S moves silently",
      Heard() == "Backspace Return", editor.Text.Replace("\n", "|"));
window.Execute(AppCommand.CycleKeyboard);   // -> Standard

Invoke("OnToggleTypewriter");
Fresh("");
Letter(PhysicalKey.A, "a");
Check("and off again, silent again", Heard() == "");

// =========================================================================
Console.WriteLine("Opening and saving RTF");
// =========================================================================

// Through the text file dialog, which takes a typed path.
View(EditorViewMode.Text);
var rtfPath = Path.Combine(sandbox, "imported.rtf");
var rtfOriginal = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}{\colortbl;\red208\green32\blue32;}" +
                  @"\pard\qc\b\cf1 Bold red title\par\pard\b0\cf0 Body text\par}";
File.WriteAllText(rtfPath, rtfOriginal);

void OpenTyped(string path)
{
    Press(PhysicalKey.O, RawInputModifiers.Control);
    if (Top()?.Title == "#Writer") Letter(PhysicalKey.D, "d");   // don't save what was there
    Type(path);
    Press(PhysicalKey.Enter);
}

Fresh("scratch");
OpenTyped(rtfPath);
Check("an .rtf opens with its formatting, not its control words",
      editor.Text == "Bold red title\nBody text" &&
      editor.Document.CharacterFormatAt(1) is { Bold: true, Foreground: "#D02020", FontFamily: "Arial" } &&
      editor.Document.Paragraphs[0].Format.Alignment == ParagraphAlignment.Center,
      editor.Text.Replace("\n", "|"));

editor.SetSelection(0, 0);
Type("New ");
Press(PhysicalKey.S, RawInputModifiers.Control);
Check("saving it asks whether to keep RTF", Top()?.Title == "#Writer" &&
      Top()!.Controls.OfType<SharpWriter.TextMode.TextButton>().Count() == 3, Top()?.Title ?? "no prompt");
Shot(window, "dialog-keep-format");
Press(PhysicalKey.Escape);
Check("Cancel leaves the file as it was", Top() == null && File.ReadAllText(rtfPath) == rtfOriginal);

Press(PhysicalKey.S, RawInputModifiers.Control);
Letter(PhysicalKey.K, "k");
var resaved = SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtfPath));
Check("Keep RTF writes RTF, with the edit and the formatting",
      Top() == null && resaved.Paragraphs[0].Text == "New Bold red title" &&
      resaved.CharacterFormatAt(5) is { Bold: true, Foreground: "#D02020" },
      resaved.Paragraphs[0].Text);

editor.SetSelection(editor.Text.Length, editor.Text.Length);
Type(" more");
Press(PhysicalKey.S, RawInputModifiers.Control);
Check("and is not asked again for this document",
      Top() == null && SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtfPath)).Paragraphs[1].Text == "Body text more");

Type("!");
Press(PhysicalKey.S, RawInputModifiers.Control);
Check("until it is closed and opened again", Top() == null);
Press(PhysicalKey.W, RawInputModifiers.Control);    // saved, so it closes without asking
OpenTyped(rtfPath);
Type("?");
Press(PhysicalKey.S, RawInputModifiers.Control);
Check("which asks afresh", Top()?.Title == "#Writer");
Letter(PhysicalKey.S, "s");
Check("Save as #Writer goes to Save As, offering the same name as .swdoc",
      Top()?.Title == "Save File" &&
      Top()!.Controls.OfType<SharpWriter.TextMode.TextField>().Any(f => f.Text == "imported.swdoc"),
      string.Join(",", Top()?.Controls.OfType<SharpWriter.TextMode.TextField>().Select(f => f.Text) ?? Array.Empty<string>()));
Press(PhysicalKey.Escape);

// What is inside the file decides, not its name: Word has long saved RTF as .doc.
var docPath = Path.Combine(sandbox, "letter.doc");
File.WriteAllText(docPath, @"{\rtf1\ansi\pard\i Italic letter\par}");
OpenTyped(docPath);
if (Top()?.Title == "#Writer") Letter(PhysicalKey.D, "d");
Check("RTF in a file not called .rtf is still read as RTF",
      editor.Text == "Italic letter" && editor.Document.CharacterFormatAt(1).Italic, editor.Text);

// A Word document: opened formatted, saved back as DOCX after the same question.
var docxPath = Path.Combine(sandbox, "report.docx");
ExportHelper.ExportToDocx(new TextDocument(new[]
{
    new Paragraph("Bold heading", CharacterFormat.Default with { Bold = true, FontFamily = "Georgia" },
                  new ParagraphFormat { Alignment = ParagraphAlignment.Center }),
    new Paragraph("Body of the report", CharacterFormat.Default),
}), docxPath);
OpenTyped(docxPath);
if (Top()?.Title == "#Writer") Letter(PhysicalKey.D, "d");
Check("a .docx opens with its formatting",
      editor.Text == "Bold heading\nBody of the report" &&
      editor.Document.CharacterFormatAt(1) is { Bold: true, FontFamily: "Georgia" } &&
      editor.Document.Paragraphs[0].Format.Alignment == ParagraphAlignment.Center,
      editor.Text.Replace("\n", "|"));

editor.SetSelection(editor.Text.Length, editor.Text.Length);
Type(", revised");
Press(PhysicalKey.S, RawInputModifiers.Control);
var askedDocx = Top()?.Controls.OfType<SharpWriter.TextMode.TextLabel>().Any(l => l.Text.Contains("as DOCX?")) == true;
Letter(PhysicalKey.K, "k");
var docxBack = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docxPath));
Check("saving asks to keep DOCX, then writes a Word document with the edit",
      askedDocx && Top() == null && docxBack.Paragraphs[1].Text == "Body of the report, revised" &&
      docxBack.CharacterFormatAt(1).Bold,
      docxBack.Paragraphs.Count > 1 ? docxBack.Paragraphs[1].Text : "");

// A Word 97-2003 file is refused with a reason, not shown as binary noise.
var oldDoc = Path.Combine(sandbox, "ancient.doc");
File.WriteAllBytes(oldDoc, new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0 });
var before97 = editor.Text;
OpenTyped(oldDoc);
var refusal = Top();
Check("a Word 97-2003 .doc is refused with a reason",
      refusal?.Title == "#Writer" && editor.Text == before97 &&
      refusal.Controls.OfType<SharpWriter.TextMode.TextLabel>().Any(l => l.Text.Contains("97-2003")),
      refusal?.Title ?? "no message");
Press(PhysicalKey.Escape);

View(EditorViewMode.Draft);

// =========================================================================
Console.WriteLine("Sections");
// =========================================================================

View(EditorViewMode.Text);
Fresh("first section\nsecond section");
editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1));
Invoke("OnSectionBreak");
var pageText = window.FindControl<TextBlock>("PageText")!;
Check("Insert > Section Break ends a section at the caret, and the status line counts sections",
      editor.Sections.Count == 2 && editor.CurrentSection.Index == 1 && pageText.Text?.Contains("Sec 2/2") == true,
      $"{editor.Sections.Count} sections; status \"{pageText.Text}\"");

// Page Setup for the caret's section only, then for all of them.
Press(PhysicalKey.F4, RawInputModifiers.Shift);
Check("with two sections, Page Setup asks what to apply to",
      // Paper, orientation, column widths, and apply-to.
      Top()?.Title == "Page Setup" && Top()!.Controls.OfType<SharpWriter.TextMode.TextRadioGroup>().Count() == 4);
Shot(window, "dialog-pagesetup-sections");
Letter(PhysicalKey.N, "n");                     // La_ndscape
Press(PhysicalKey.Enter);
Check("this section's page changes, the other's does not",
      editor.Sections[1].Setup.Orientation == PageOrientation.Landscape &&
      editor.Sections[0].Setup.Orientation == PageOrientation.Portrait,
      string.Join(", ", editor.Sections.Select(s => s.Setup.Orientation)));

Press(PhysicalKey.F4, RawInputModifiers.Shift);
Letter(PhysicalKey.W, "w");                     // _Whole document
Letter(PhysicalKey.P, "p");                     // _Portrait
Press(PhysicalKey.Enter);
Check("and Whole document changes every section",
      editor.Sections.All(s => s.Setup.Orientation == PageOrientation.Portrait));

Press(PhysicalKey.F4, RawInputModifiers.Shift);
Letter(PhysicalKey.A, "a");                     // _A4
Letter(PhysicalKey.D, "d");                     // Make this the _default
Press(PhysicalKey.Enter);
var prefs = Field<Preferences>("_prefs");
Check("Make this the default sets the page for new documents, not only this one",
      prefs.PaperSize == "A4" && editor.PageSetup.Paper.Name == "A4" && editor.Sections[0].Setup.Paper.Name == "Letter",
      $"preference {prefs.PaperSize}, this section {editor.PageSetup.Paper.Name}, first {editor.Sections[0].Setup.Paper.Name}");

// Newspaper columns for this section, typed into Page Setup.
Press(PhysicalKey.F4, RawInputModifiers.Shift);
Press(PhysicalKey.M, RawInputModifiers.Alt);    // Colu_mns
Letter(PhysicalKey.Digit2, "2");                // a real key: down, then its text
Press(PhysicalKey.C, RawInputModifiers.Alt);    // Line between _columns
Press(PhysicalKey.Enter);
Check("Page Setup sets this section's columns, and only this section's",
      editor.Sections[1].Setup.Columns == 2 && editor.Sections[0].Setup.Columns == 1,
      string.Join(", ", editor.Sections.Select(s => s.Setup.Columns)));
Check("with a line between them", editor.Sections[1].Setup.LineBetween && !editor.Sections[0].Setup.LineBetween);

// The second section's header, the same as the first's.
Press(PhysicalKey.F4, RawInputModifiers.Control);
Check("Header and Footer says which section, and offers the previous one's",
      Top()?.Title == "Header and Footer: Section 2 of 2" &&
      Top()!.Controls.OfType<SharpWriter.TextMode.TextCheck>().Count() == 4, Top()?.Title ?? "none");   // two links, different first page, odd and even (47)
// Alt+S: the dialog opens in a slot, where a bare letter is typed.
Press(PhysicalKey.S, RawInputModifiers.Alt);    // _Same as previous section
Press(PhysicalKey.A, RawInputModifiers.Alt);    // page numbers: Start _at (1)
Press(PhysicalKey.Enter);
Check("ticking it links this section's header to the previous one's",
      editor.Sections[1].Format.HeaderLinked && !editor.Sections[1].Format.FooterLinked);
Check("and Start at restarts this section's page numbers, and only this section's",
      editor.Sections[1].Format.PageNumberStart == 1 && editor.Sections[0].Format.PageNumberStart == null,
      string.Join(", ", editor.Sections.Select(s => s.Format.PageNumberStart?.ToString() ?? "continue")));

// Saved and opened again, every section as it was.
var sectionsPath = Path.Combine(sandbox, "sections.swdoc");
Press(PhysicalKey.S, RawInputModifiers.Control | RawInputModifiers.Shift);
Type(sectionsPath);
Press(PhysicalKey.Enter);
// Saving is asynchronous: wait for the file before reading it back.
PumpUntil(() => { try { return File.ReadAllText(sectionsPath).Contains("SectionEnd"); } catch { return false; } });
Fresh("something else");
OpenTyped(sectionsPath);
if (Top()?.Title == "#Writer") Letter(PhysicalKey.D, "d");
Check("a document saved with sections opens with them, page by page",
      editor.Sections.Count == 2 && editor.Sections[0].Setup.Paper.Name == "Letter" &&
      editor.Sections[1].Setup.Paper.Name == "A4" && editor.Sections[1].Format.HeaderLinked &&
      editor.Sections[1].Setup.Columns == 2 && editor.Sections[1].Format.PageNumberStart == 1 &&
      editor.Sections[1].Setup.LineBetween,
      string.Join(" | ", editor.Sections.Select(s => $"{s.Setup.Paper.Name} linked={s.Format.HeaderLinked} from={s.Format.PageNumberStart}")));

// Page and column breaks from the keyboard, and Backspace taking one away.
Fresh("before after");
editor.SetSelection(7, 7);
Press(PhysicalKey.Enter, RawInputModifiers.Control);
Check("Ctrl+Enter breaks to a new page there",
      editor.Document.Paragraphs.Count == 2 && editor.Document.Paragraphs[1].Format.BreakBefore == BreakKind.Page &&
      editor.Document.Paragraphs[1].Text == "after" && editor.PageCount == 2,
      $"{editor.Document.GetText().Replace("\n", "|")}, {editor.PageCount} pages");
Press(PhysicalKey.Backspace);
Check("Backspace straight after it takes the break away, and only the break",
      editor.Document.Paragraphs.Count == 2 && editor.Document.Paragraphs.All(p => p.Format.BreakBefore == BreakKind.None) &&
      editor.PageCount == 1, editor.Document.GetText().Replace("\n", "|"));
Press(PhysicalKey.Enter, RawInputModifiers.Control | RawInputModifiers.Shift);
Check("Ctrl+Shift+Enter makes a column break",
      editor.Document.Paragraphs.Count == 3 && editor.Document.Paragraphs[2].Format.BreakBefore == BreakKind.Column,
      string.Join(",", editor.Document.Paragraphs.Select(p => p.Format.BreakBefore)));

// Shift+Enter: a line break inside the paragraph; Backspace takes it out like any character.
Fresh("first second");
editor.SetSelection(6, 6);
Press(PhysicalKey.Enter, RawInputModifiers.Shift);
Check("Shift+Enter breaks the line, not the paragraph",
      editor.Document.Paragraphs.Count == 1 && editor.Document.GetText() == "first " + TextDocument.LineBreak + "second" &&
      editor.Selection.Start == 7, editor.Document.GetText().Replace(TextDocument.LineBreak, '|'));
Press(PhysicalKey.Backspace);
Check("and Backspace removes it", editor.Document.GetText() == "first second");

// Page setup is undoable like typing: change it in the dialog, then Ctrl+Z.
Fresh("a page to turn");
var portrait = editor.PageSetup.Orientation;
Press(PhysicalKey.F4, RawInputModifiers.Shift);
Press(PhysicalKey.N, RawInputModifiers.Alt);    // La_ndscape
Press(PhysicalKey.Enter);
var turned = editor.PageSetup.Orientation;
Press(PhysicalKey.Z, RawInputModifiers.Control);
Check("Ctrl+Z takes back a Page Setup change",
      portrait == PageOrientation.Portrait && turned == PageOrientation.Landscape && editor.PageSetup.Orientation == PageOrientation.Portrait,
      $"{portrait} -> {turned} -> {editor.PageSetup.Orientation}");
Press(PhysicalKey.Y, RawInputModifiers.Control);
Check("and Ctrl+Y puts it back", editor.PageSetup.Orientation == PageOrientation.Landscape);

// Unequal columns: two, the left one narrow, from the text-screen Page Setup.
Fresh("columns of two widths");
Press(PhysicalKey.F4, RawInputModifiers.Shift);
Press(PhysicalKey.M, RawInputModifiers.Alt);    // Colu_mns
Letter(PhysicalKey.Digit2, "2");
Press(PhysicalKey.H, RawInputModifiers.Alt);    // Widt_hs
Press(PhysicalKey.ArrowRight);                  // Equal -> Narrow left
Press(PhysicalKey.Enter);
Check("Page Setup sets two columns, the left narrow",
      editor.PageSetup.Columns == 2 && editor.PageSetup.ColumnShares == PageSetup.NarrowLeft,
      $"{editor.PageSetup.Columns} columns, shares {(editor.PageSetup.ColumnShares == null ? "equal" : string.Join(":", editor.PageSetup.ColumnShares.Values))}");

// A long document draws only what is near the screen (9.6): after a scroll,
// what has come into view must be drawn — a missed repaint shows as blank.
{
    var longText = string.Join("\n", Enumerable.Range(0, 2000).Select(i =>
        $"Paragraph {i} of a long document, with words enough to fill a good part of the line."));
    editor.Document = TextDocument.FromText(longText);
    editor.SetSelection(0, 0);
    Pump();
    var longScroller = Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ScrollViewer>(editor)!;

    // The share of the scroller's area not in its most common colour: text, rules, pages.
    double Inked()
    {
        var f = Frame();
        var origin = longScroller.TranslatePoint(new Point(0, 0), window)!.Value;
        var counts = new Dictionary<(int, int, int), int>();
        var total = 0;
        for (var y = (int)origin.Y; y < Math.Min(f.Height, origin.Y + longScroller.Bounds.Height); y += 2)
        for (var x = (int)origin.X; x < Math.Min(f.Width, origin.X + longScroller.Bounds.Width - 20); x += 2)
        {
            var c = At(f, x, y);
            counts[c] = counts.TryGetValue(c, out var n) ? n + 1 : 1;
            total++;
        }
        return total == 0 ? 0 : 1 - counts.Values.Max() / (double)total;
    }

    var startView = editor.ViewMode;
    foreach (var mode in new[] { EditorViewMode.Page, EditorViewMode.Draft, EditorViewMode.Text })
    {
        View(mode);
        if (editor.ViewMode != mode) continue;   // a view this screen does not offer

        var shares = new List<double>();
        var times = new List<double>();
        foreach (var fraction in new[] { 0.5, 0.52, 0.9 })
        {
            longScroller.Offset = new Vector(0, longScroller.Extent.Height * fraction);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            shares.Add(Inked());
            times.Add(clock.Elapsed.TotalMilliseconds);
        }
        Check($"{mode}: a long document scrolled half way, a little further, and near the end still shows its text",
              shares.All(s => s > 0.01), string.Join(", ", shares.Select(s => s.ToString("P1"))) +
              $"; frames {string.Join(", ", times.Select(t => t.ToString("F0")))} ms");
        Shot(window, $"long-document-{mode.ToString().ToLowerInvariant()}");
    }
    // A keystroke in the middle of it, as the window handles one: layout,
    // status bar, word count, spell check — reported, not judged.
    foreach (var mode in new[] { EditorViewMode.Page, EditorViewMode.Draft, EditorViewMode.Text })
    {
        View(mode);
        if (editor.ViewMode != mode) continue;
        var middle = editor.Document.StartOfParagraph(1000) + 3;
        editor.SetSelection(middle, middle);
        Frame();
        var keys = new List<double>();
        for (var n = 0; n < 5; n++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Letter(PhysicalKey.X, "x");
            Frame();
            keys.Add(clock.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine($"  {mode}: a keystroke mid-way through 2000 paragraphs, with its frame: " +
                          $"{string.Join(", ", keys.Select(k => k.ToString("F0")))} ms");
    }
    View(startView);
}

// Nested tables (9.7): Insert Table with the caret in a cell nests the new
// table there; Tab moves through its cells; undo takes it back out.
{
    Fresh("host");
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    editor.InsertTable(2, 2);
    var outerCell = editor.Document.StartOfParagraph(editor.Document.Tables()[0].Cell(0, 1)[0]);
    editor.SetSelection(outerCell, outerCell);
    Invoke("OnInsertTable");
    Press(PhysicalKey.Enter);                       // the dialog's defaults
    var depth = editor.CurrentTable?.Depth;
    var tables = editor.Document.AllTables().Count;
    Letter(PhysicalKey.A, "a");
    Press(PhysicalKey.Tab);
    Letter(PhysicalKey.B, "b");
    var inner = editor.Document.AllTables().FirstOrDefault(t => t.Depth == 1);
    Check("Insert Table in a cell nests the new table there, and Tab moves through its cells",
          depth == 1 && tables == 2 && inner != null &&
          editor.Document.Paragraphs[inner.Cell(0, 0)[0]].Text == "a" && editor.Document.Paragraphs[inner.Cell(0, 1)[0]].Text == "b",
          $"depth {depth}, {tables} tables");
    for (var n = 0; n < 4; n++) Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("and undo takes the nested table back out, leaving the outer one",
          editor.Document.AllTables().Count == 1 && editor.Document.Tables().Count == 1,
          $"{editor.Document.AllTables().Count} tables");
}

// Header Rows marks the rows down to the caret's, and the same rows again turn it off.
Fresh("before");
editor.SetSelection(editor.Document.Length, editor.Document.Length);
editor.InsertTable(4, 2);
var secondRow = editor.Document.StartOfParagraph(editor.Document.Tables()[0].Cell(1, 0)[0]);
editor.SetSelection(secondRow, secondRow);
Invoke("OnToggleHeaderRow");
var marked = editor.CurrentTable?.Format.HeaderRows;
Invoke("OnToggleHeaderRow");
Check("Table > Header Rows with the caret in row 2 makes two header rows, and again none",
      marked == 2 && editor.CurrentTable?.Format.HeaderRows == 0, $"{marked} then {editor.CurrentTable?.Format.HeaderRows}");

// Page numbers written I, II, III: chosen in the Header and Footer dialog with the arrow keys.
Press(PhysicalKey.F4, RawInputModifiers.Control);
var formats = Top()!.Controls.OfType<SharpWriter.TextMode.TextRadioGroup>().Last();
Top()!.Focus(formats);
Press(PhysicalKey.ArrowRight);
Press(PhysicalKey.ArrowRight);
Press(PhysicalKey.Enter);
Check("the Header and Footer dialog sets how page numbers are written",
      editor.CurrentSection.Format.PageNumberFormat == PageNumberFormat.UpperRoman,
      editor.CurrentSection.Format.PageNumberFormat.ToString());

// A new document starts on the default page, in a tab of its own.
var sectioned = window.CurrentTab;
Press(PhysicalKey.N, RawInputModifiers.Control);
editor = window.CurrentEditor;
Check("and a new document starts on the default page", editor.Sections.Count == 1 && editor.PageSetup.Paper.Name == "A4",
      editor.PageSetup.Paper.Name);
sectioned.Modified = false;                 // done with it: closed without asking
window.Execute(SharpWriter.Keyboard.AppCommand.PreviousDocument);
window.Execute(SharpWriter.Keyboard.AppCommand.CloseDocument);
Pump();
editor = window.CurrentEditor;

View(EditorViewMode.Draft);

// =========================================================================
Console.WriteLine("Starting with a document");
// =========================================================================

// As Windows starts it for a double-clicked file: a window of its own.
bool PumpUntil(Func<bool> done)
{
    var clock = System.Diagnostics.Stopwatch.StartNew();
    while (!done() && clock.ElapsedMilliseconds < 3000) { Pump(); Thread.Sleep(10); }
    return done();
}

var startFile = Path.Combine(sandbox, "started.rtf");
File.WriteAllText(startFile, @"{\rtf1\ansi\pard\b Started bold\par}");
var started = new MainWindow { Width = 800, Height = 600, StartupPath = startFile };
started.Show();
var startedEditor = started.CurrentEditor;
Check("a window started with a file opens it, formatted",
      PumpUntil(() => startedEditor.Text == "Started bold") && startedEditor.Document.CharacterFormatAt(1).Bold,
      string.Join(" | ", started.Tabs.Select(t => $"{t.Name} modified={t.Modified} length={t.Editor.Document.Length} undo={t.Editor.Undo.CanUndo} \"{t.Editor.Text}\"")));
Check("and it is not marked as changed, nor beside an empty document", !started.CurrentTab.Modified && started.Tabs.Count == 1);
started.Close();
Pump();

var missingStart = new MainWindow { Width = 800, Height = 600, StartupPath = Path.Combine(sandbox, "nowhere.swdoc") };
missingStart.Show();
Check("a startup file that is not there says so, over an empty document",
      PumpUntil(() => missingStart.OwnedWindows.OfType<MessageBox>().Any()) &&
      missingStart.CurrentEditor.Text == "");
foreach (var owned in missingStart.OwnedWindows.ToList()) owned.Close();
missingStart.Close();
Pump();

// Everything the synthesiser makes, written out to be listened to.
var sounds = Path.Combine(AppContext.BaseDirectory, "sounds");
Directory.CreateDirectory(sounds);
foreach (var sound in Enum.GetValues<SharpWriter.Sound.TypewriterSound>())
    Wav.Write(Path.Combine(sounds, $"{sound.ToString().ToLowerInvariant()}.wav"),
              SharpWriter.Sound.TypewriterSynth.Render(sound, 0));
Wav.Write(Path.Combine(sounds, "typing.wav"), Wav.Typing("the quick brown fox jumps over the lazy dog. "));
Console.WriteLine($"  sounds in {sounds}");

// Whether this machine's waveOut opens: reported, not checked, since a
// machine with no audio device is a fair place to run the harness. Nothing is
// played — the devices are opened and closed again.
if (OperatingSystem.IsWindows())
{
    using var output = new SharpWriter.Sound.WaveOutSoundOutput();
    var waited = System.Diagnostics.Stopwatch.StartNew();
    while (!output.Ready && waited.ElapsedMilliseconds < 3000) Thread.Sleep(20);
    Console.WriteLine(output.Ready
        ? $"  (waveOut opened in {waited.ElapsedMilliseconds} ms; nothing played)"
        : "  (waveOut did not open: no audio device here?)");
}

// =========================================================================
Console.WriteLine("Equations");
// =========================================================================

// On the text screen: Alt+= asks for the LaTeX, and Enter puts it in.
{
    var viewBefore = editor.ViewMode;
    View(EditorViewMode.Draft);
    Fresh("Area: ");
    editor.SetSelection(6, 6);
    View(EditorViewMode.Text);
    Press(PhysicalKey.Equal, RawInputModifiers.Alt);
    var equationBox = Top();
    Check("Alt+= asks for an equation, as a text dialog on the text screen", equationBox?.Title == "Insert Equation",
          equationBox?.Title ?? "none");
    Type(@"\pi r^2");
    var status = equationBox?.Controls.OfType<SharpWriter.TextMode.TextLabel>().Select(l => l.Text).FirstOrDefault(t => t.StartsWith("Typesets"));
    Check("it says the LaTeX typesets", status != null);
    Shot(window, "dialog-equation");
    Press(PhysicalKey.Enter);
    Check("and Enter inserts it at the caret", Top() == null && editor.Document.EquationAt(6)?.Latex == @"\pi r^2",
          editor.Document.EquationAt(6)?.Latex ?? "none");
    Shot(window, "screen-equation");

    // LaTeX that will not typeset cannot be put in.
    Press(PhysicalKey.Equal, RawInputModifiers.Alt);
    Type(@"\frac{1}{");
    var ok = Top()?.Controls.OfType<SharpWriter.TextMode.TextButton>().FirstOrDefault(b => b.Id == "ok");
    Check("broken LaTeX says why, and OK is off", ok is { Enabled: false } &&
          Top()!.Controls.OfType<SharpWriter.TextMode.TextLabel>().Any(l => l.Text.Contains("brace", StringComparison.OrdinalIgnoreCase)));
    Press(PhysicalKey.Escape);
    Check("and Esc leaves the document as it was", Top() == null && editor.Document.Equations().Count() == 1);

    // In the window: a double-click on the equation opens it for editing.
    View(EditorViewMode.Draft);
    editor.SetSelection(6, 6);
    Pump();
    var caret = (Rect)typeof(DocumentEditor).GetMethod("CaretRect", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!;
    var onEquation = editor.TranslatePoint(new Point(caret.X + 6, caret.Y + caret.Height / 2), window)!.Value;
    window.MouseDown(onEquation, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(onEquation, MouseButton.Left, RawInputModifiers.None);
    window.MouseDown(onEquation, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(onEquation, MouseButton.Left, RawInputModifiers.None);
    Pump();
    var editing = window.OwnedWindows.OfType<EquationWindow>().FirstOrDefault();
    Check("double-clicking an equation selects it and opens it for editing, with its LaTeX",
          editing != null && editor.Selection == (6, 1) && editing.FindControl<TextBox>("LatexBox")?.Text == @"\pi r^2",
          $"window {(editing == null ? "none" : "open")}, selection {editor.Selection}");
    if (editing != null)
    {
        editing.FindControl<TextBox>("LatexBox")!.Text = @"\pi r^{2}\,\mathrm{m}^2";
        Pump();
        typeof(EquationWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(editing, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        Check("and OK puts the edited one in its place", editor.Document.EquationAt(6)?.Latex == @"\pi r^{2}\,\mathrm{m}^2",
              editor.Document.EquationAt(6)?.Latex ?? "none");
        Press(PhysicalKey.Z, RawInputModifiers.Control);
        Check("which one undo takes back", editor.Document.EquationAt(6)?.Latex == @"\pi r^2");
    }
    View(viewBefore);
}

// =========================================================================
Console.WriteLine("Footnotes and endnotes");
// =========================================================================

{
    var viewBefore = editor.ViewMode;
    View(EditorViewMode.Draft);
    Fresh("A claim.");
    editor.SetSelection(7, 7);   // after "claim"
    View(EditorViewMode.Text);

    // On the text screen: Ctrl+Alt+F asks for the note's text, and Enter puts its reference in.
    Press(PhysicalKey.F, RawInputModifiers.Control | RawInputModifiers.Alt);
    Check("Ctrl+Alt+F asks for a footnote, as a text dialog", Top()?.Title == "Insert Footnote", Top()?.Title ?? "none");
    Type("Smith, 2019.");
    Shot(window, "dialog-footnote");
    Press(PhysicalKey.Enter);
    var placed = editor.Document.NoteAt(7);
    Check("and Enter puts its reference at the caret, with the note's text, smaller",
          Top() == null && placed is { Kind: NoteKind.Footnote } && placed.Text == "Smith, 2019." &&
          placed.Paragraphs[0].Runs[0].Format.FontSize < editor.Document.CharacterFormatAt(1).FontSize,
          placed?.Text ?? "none");
    Shot(window, "screen-footnote");

    Press(PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Alt);
    Check("Ctrl+Alt+D asks for an endnote", Top()?.Title == "Insert Endnote", Top()?.Title ?? "none");
    Press(PhysicalKey.Escape);
    Check("and Esc leaves the document as it was", Top() == null && editor.Document.Notes().Count() == 1);

    // In the window: a double-click on the reference opens the note in its own editor.
    View(EditorViewMode.Draft);
    editor.SetSelection(7, 7);
    Pump();
    var caretAt = (Rect)typeof(DocumentEditor).GetMethod("CaretRect", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!;
    var onReference = editor.TranslatePoint(new Point(caretAt.X + 3, caretAt.Y + caretAt.Height / 2), window)!.Value;
    window.MouseDown(onReference, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(onReference, MouseButton.Left, RawInputModifiers.None);
    window.MouseDown(onReference, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(onReference, MouseButton.Left, RawInputModifiers.None);
    Pump();
    var noteWindow = window.OwnedWindows.OfType<NoteWindow>().FirstOrDefault();
    var noteEditor = noteWindow?.FindControl<DocumentEditor>("NoteEditor");
    Check("double-clicking a reference opens its note, titled with its number, in an editor of its own",
          noteWindow != null && noteWindow.Title == "Footnote 1" && noteEditor?.Document.GetText() == "Smith, 2019.",
          $"{noteWindow?.Title ?? "no window"}: {noteEditor?.Document.GetText()}");
    if (noteWindow != null && noteEditor != null)
    {
        noteEditor.SetSelection(0, 5);
        noteEditor.ApplyCharacterFormat(f => f with { Italic = true });
        typeof(NoteWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(noteWindow, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        var edited = editor.Document.NoteAt(7);
        Check("and OK keeps the formatting given there", edited != null && edited.Paragraphs[0].Runs[0].Format.Italic && edited.Text == "Smith, 2019.");
        Press(PhysicalKey.Z, RawInputModifiers.Control);
        Check("which one undo takes back", editor.Document.NoteAt(7) is { } back && !back.Paragraphs[0].Runs[0].Format.Italic);
    }
    View(viewBefore);
}

// =========================================================================
Console.WriteLine("Find and Replace with regular expressions");
// =========================================================================

// The window's dialog: the box, a live error, Replace All with groups, and the choice remembered.
{
    var viewBefore = editor.ViewMode;
    View(EditorViewMode.Draft);
    Fresh("Due 2026-10-16, paid 2025-01-02.");
    editor.SetSelection(0, 0);
    Press(PhysicalKey.F, RawInputModifiers.Control);
    Pump();
    var findWindow = window.OwnedWindows.OfType<FindReplaceWindow>().FirstOrDefault();
    Check("Ctrl+F opens Find and Replace", findWindow != null);
    if (findWindow != null)
    {
        var regexBox = findWindow.FindControl<CheckBox>("RegexBox")!;
        var findBox = findWindow.FindControl<TextBox>("FindBox")!;
        var replaceBox = findWindow.FindControl<TextBox>("ReplaceBox")!;
        var result = findWindow.FindControl<TextBlock>("ResultText")!;
        Check("it has a Use regular expressions box", regexBox.Content?.ToString() == "Use regular e_xpressions");

        regexBox.IsChecked = true;
        findBox.Text = @"(\d{4})-(\d\d)-(\d\d";
        Pump();
        Check("a broken pattern is said as it is typed", result.Text?.StartsWith("Pattern error: Not enough )'s") == true, result.Text ?? "");

        findBox.Text = @"(\d{4})-(\d\d)-(\d\d)";
        replaceBox.Text = "$3/$2/$1";
        Pump();
        Check("a pattern's matches are counted", result.Text == "2 matches.", result.Text ?? "");
        typeof(FindReplaceWindow).GetMethod("OnReplaceAll", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(findWindow, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        Check("Replace All turns each date round with its own groups", editor.Text == "Due 16/10/2026, paid 02/01/2025." && result.Text == "Replaced 2 occurrences.",
              $"{editor.Text} / {result.Text}");
        Shot(findWindow, "find-regex");
        editor.PerformUndo();        // Ctrl+Z here would go to the dialog's own text box, as in Word
        Check("and one undo takes it back", editor.Text == "Due 2026-10-16, paid 2025-01-02.", editor.Text);

        var prefsOf = (Preferences)typeof(MainWindow).GetField("_prefs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        Check("the choice is remembered for next time", prefsOf.FindUseRegex);
        regexBox.IsChecked = false;
        findWindow.Close();
        Pump();
    }
    View(viewBefore);
}

// =========================================================================
Console.WriteLine("Several documents, in tabs");
// =========================================================================

{
    var viewBefore = editor.ViewMode;
    View(EditorViewMode.Draft);

    // Earlier sections opened files beside what was there: start from one document.
    foreach (var tab in window.Tabs.ToList()) tab.Modified = false;
    while (window.Tabs.Count > 1) { window.Execute(AppCommand.CloseDocument); Pump(); }

    Fresh("The first document.");
    var first = window.CurrentTab;
    first.Modified = false;
    var strip = window.FindControl<StackPanel>("TabStrip")!;
    var stripBorder = window.FindControl<Border>("TabStripBorder")!;
    Check("one document: no tab strip", window.Tabs.Count == 1 && !stripBorder.IsVisible);

    // Ctrl+N: a new document beside the first, which keeps its text.
    Press(PhysicalKey.N, RawInputModifiers.Control);
    var second = window.CurrentTab;
    Check("Ctrl+N opens a new document in a tab of its own, and the strip appears",
          window.Tabs.Count == 2 && second != first && second.Editor.Text == "" && first.Editor.Text == "The first document." &&
          stripBorder.IsVisible && strip.Children.Count == 2,
          $"{window.Tabs.Count} tabs, strip {(stripBorder.IsVisible ? "shown" : "hidden")} with {strip.Children.Count}");
    Check("it is named the next Document, and is in front", window.Title?.EndsWith(second.Name) == true && second.Name.StartsWith("Document"),
          window.Title ?? "");
    Check("it looks as the first did: same view and zoom",
          second.Editor.ViewMode == first.Editor.ViewMode && Math.Abs(second.Editor.Zoom - first.Editor.Zoom) < 1e-9);

    Type("Second's text.");
    Check("typing changes only the document in front, and marks it unsaved",
          second.Editor.Text == "Second's text." && first.Editor.Text == "The first document." && second.Modified && !first.Modified &&
          window.Title?.Contains("*") == true);
    Shot(window, "tabs");

    // Ctrl+Tab and Ctrl+Shift+Tab step through them.
    Press(PhysicalKey.Tab, RawInputModifiers.Control);
    Check("Ctrl+Tab brings the next one forward (round the end)", window.CurrentTab == first && window.CurrentEditor.Text == "The first document.");
    Press(PhysicalKey.Tab, RawInputModifiers.Control | RawInputModifiers.Shift);
    Check("and Ctrl+Shift+Tab the previous", window.CurrentTab == second);

    // Each keeps its own undo.
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("undo undoes only the document in front", second.Editor.Text == "" && first.Editor.Text == "The first document.",
          $"\"{second.Editor.Text}\"");
    Press(PhysicalKey.Y, RawInputModifiers.Control);

    // Find and Replace works on the one in front.
    var session = new FindSession(window) { Term = "text", Replacement = "words" };
    session.ReplaceAll();
    Check("Replace All changes only the document in front", second.Editor.Text == "Second's words." && first.Editor.Text == "The first document.",
          second.Editor.Text);

    // The Window menu lists them, the front one ticked.
    var windowMenu = window.FindControl<MenuItem>("MenuWindow")!;
    var listed = windowMenu.Items.OfType<MenuItem>().Select(i => i.Header?.ToString() ?? "").ToList();
    Check("the Window menu lists each document by number, the front one ticked",
          listed.Any(h => h.StartsWith("✓ _2 " + second.Name)) && listed.Any(h => h.StartsWith("  _1 " + first.Name)),
          string.Join(" | ", listed));
    windowMenu.Items.OfType<MenuItem>().First(i => i.Header?.ToString()?.Contains("_1 ") == true)
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("and choosing one brings it forward", window.CurrentTab == first);

    // A theme chosen with one in front holds for the other when it comes forward.
    window.Execute(AppCommand.CycleTheme);
    var themedPage = first.Editor.PageBackground;
    Press(PhysicalKey.Tab, RawInputModifiers.Control);
    Check("a theme chosen with one document in front holds for the next", ReferenceEquals(second.Editor.PageBackground, themedPage) ||
          second.Editor.PageBackground?.ToString() == themedPage?.ToString());
    for (var i = 0; i < 4; i++) window.Execute(AppCommand.CycleTheme);   // round to where it was

    // Opening: into an untouched empty tab, else a new one; a file already open comes forward.
    var openMe = Path.Combine(sandbox, "tabs-open.swdoc");
    File.WriteAllText(openMe, SharpWriter.Model.DocumentFile.Serialize(TextDocument.FromText("Opened from a file.")));
    Task<bool> OpenPath(string path) => (Task<bool>)typeof(MainWindow).GetMethod("OpenPathAsync", Priv)!.Invoke(window, new object?[] { path })!;
    { var opening = OpenPath(openMe); PumpUntil(() => opening.IsCompleted); }
    var opened = window.CurrentTab;
    Check("opening a file with a document in front puts it in a new tab", window.Tabs.Count == 3 && opened.Editor.Text == "Opened from a file." &&
          opened.Name == "tabs-open.swdoc", $"{window.Tabs.Count} tabs, \"{opened.Name}\"");
    Press(PhysicalKey.Tab, RawInputModifiers.Control);
    { var opening = OpenPath(openMe); PumpUntil(() => opening.IsCompleted); }
    Check("opening it again brings that tab forward instead of a second copy", window.Tabs.Count == 3 && window.CurrentTab == opened);

    Press(PhysicalKey.N, RawInputModifiers.Control);
    var blank = window.CurrentTab;
    var blankWas = $"blank: path={blank.FilePath ?? "none"} modified={blank.Modified} loading={blank.Loading} length={blank.Editor.Document.Length} pristine={blank.IsPristine}";
    var other = Path.Combine(sandbox, "tabs-other.swdoc");
    File.WriteAllText(other, SharpWriter.Model.DocumentFile.Serialize(TextDocument.FromText("Another.")));
    { var opening = OpenPath(other); PumpUntil(() => opening.IsCompleted); }
    Check("but a new, untouched document is used for the file, not left empty beside it",
          window.Tabs.Count == 4 && window.CurrentTab == blank && blank.Editor.Text == "Another.", $"{window.Tabs.Count} tabs; {blankWas}");

    // Closing: a saved one goes at once, and the next comes forward.
    var countBefore = window.Tabs.Count;
    Press(PhysicalKey.W, RawInputModifiers.Control);
    Check("Ctrl+W closes a saved document, and a neighbour comes forward",
          window.Tabs.Count == countBefore - 1 && !window.Tabs.Contains(blank) && window.CurrentTab != blank);

    // An unsaved one asks; Don't Save closes it.
    window.Execute(AppCommand.CloseDocument);
    Pump();
    SwitchToTabNamed(second.Name);
    void SwitchToTabNamed(string name)
    {
        while (window.CurrentTab.Name != name) window.Execute(AppCommand.NextDocument);
    }
    _ = (Task<bool>)typeof(MainWindow).GetMethod("CloseTabAsync", Priv)!.Invoke(window, new object?[] { second })!;
    var prompt = PumpUntil(() => window.OwnedWindows.OfType<MessageBox>().Any()) ? window.OwnedWindows.OfType<MessageBox>().First() : null;
    Check("closing an unsaved document asks first", prompt != null && window.Tabs.Contains(second));
    prompt?.Close(MessageBoxResult.DontSave);
    PumpUntil(() => !window.Tabs.Contains(second));
    Check("and Don't Save closes it", !window.Tabs.Contains(second));

    // The last one closed leaves a new, empty document: the window is never without one.
    while (window.Tabs.Count > 1)
    {
        window.CurrentTab.Modified = false;
        window.Execute(AppCommand.CloseDocument);
        Pump();
    }
    var last = window.CurrentTab;
    last.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    Check("closing the last document leaves a new, empty one", window.Tabs.Count == 1 && window.CurrentTab != last &&
          window.CurrentEditor.Text == "" && !stripBorder.IsVisible);

    // On the text screen: no strip, "Doc 2/2" on the status line, and the Window menu.
    Press(PhysicalKey.N, RawInputModifiers.Control);
    View(EditorViewMode.Text);
    editor = window.CurrentEditor;
    var statusRow = statusCells.RowText(0);
    Check("on the text screen the strip gives way to \"Doc 2/2\" on the status line",
          !stripBorder.IsVisible && statusRow.Contains("Doc 2/2"), statusRow.Trim());
    Shot(window, "tabs-text-screen");
    Press(PhysicalKey.Tab, RawInputModifiers.Control);
    Check("and Ctrl+Tab still steps through them", window.CurrentTab == window.Tabs[0] && statusCells.RowText(0).Contains("Doc 1/2"),
          statusCells.RowText(0).Trim());
    Press(PhysicalKey.W, RawInputModifiers.Alt);
    var windowItems = string.Join(" / ", Enumerable.Range(0, 25).Select(r => overlayCells.RowText(r).Trim()).Where(r => r.Contains("Document")));
    Check("the text screen's Window menu lists the documents", textMenu.Depth == 1 && windowItems.Contains("Next Document") &&
          windowItems.Contains("1 " + window.Tabs[0].Name) && windowItems.Contains("2 " + window.Tabs[1].Name), windowItems);
    Shot(window, "tabs-window-menu");
    Letter(PhysicalKey.Digit2, "2");
    Check("and its number brings that one forward", !textMenu.Active && window.CurrentTab == window.Tabs[1]);
    View(EditorViewMode.Draft);
    Check("leaving the text screen brings the strip back", stripBorder.IsVisible);

    // Move to New Window (12.3): the document goes whole, unsaved edits and undo included.
    var staying = window.Tabs[0];
    var moving = window.Tabs[1];
    while (window.CurrentTab != moving) window.Execute(AppCommand.NextDocument);
    Pump();
    Type("Moved text");
    var newWindow = window.MoveTabToNewWindow(moving);
    PumpUntil(() => newWindow?.IsVisible == true);
    Check("Move to New Window takes the document into a window of its own",
          newWindow != null && newWindow.Tabs.Count == 1 && newWindow.CurrentTab == moving && !window.Tabs.Contains(moving) &&
          MainWindow.OpenWindows.Contains(newWindow), $"{newWindow?.Tabs.Count} there, {window.Tabs.Count} here");
    if (newWindow != null)
    {
        Check("with its unsaved changes", newWindow.CurrentTab.Modified && newWindow.CurrentEditor.Text == "Moved text" &&
              newWindow.Title?.Contains("*" + moving.Name) == true, newWindow.Title ?? "");
        newWindow.CurrentEditor.PerformUndo();
        Check("and its undo history", newWindow.CurrentEditor.Text == "", $"\"{newWindow.CurrentEditor.Text}\"");
        newWindow.CurrentEditor.PerformRedo();
        Check("this window keeps the other, and its strip goes with only one left",
              window.Tabs.Count == 1 && window.CurrentTab == staying && !stripBorder.IsVisible && !window.Title!.Contains(moving.Name));
        Check("moving the only document is not offered", window.MoveTabToNewWindow(staying) == null &&
              window.FindControl<MenuItem>("MenuWindow")!.Items.OfType<MenuItem>().First(i => i.Header?.ToString() == "_Move to New Window").IsEnabled == false);

        // Each window's Window menu lists the other's documents.
        var there = $"(window {MainWindow.OpenWindows.ToList().IndexOf(newWindow) + 1})";
        var hereMenu = window.FindControl<MenuItem>("MenuWindow")!.Items.OfType<MenuItem>().ToList();
        var toMoved = hereMenu.FirstOrDefault(i => i.Header?.ToString()?.Contains(moving.Name) == true);
        Check("the Window menu lists the other window's documents too", toMoved?.Header?.ToString()?.Contains(there) == true,
              string.Join(" | ", hereMenu.Select(i => i.Header)));
        var backMenu = newWindow.FindControl<MenuItem>("MenuWindow")!.Items.OfType<MenuItem>().ToList();
        Check("and that window's lists this one's", backMenu.Any(i => i.Header?.ToString()?.Contains(staying.Name) == true &&
              i.Header?.ToString()?.Contains("(window") == true), string.Join(" | ", backMenu.Select(i => i.Header)));

        // Typing there touches only that window's document.
        newWindow.CurrentEditor.Focus();
        newWindow.KeyTextInput("!");
        Pump();
        Check("typing in the new window edits its document only", moving.Editor.Text == "Moved text!" && staying.Editor.Text != "Moved text!");
        Shot(newWindow, "tabs-moved-window");

        // Closing it asks about the unsaved document; Don't Save lets it go.
        newWindow.Close();
        var closePrompt = PumpUntil(() => newWindow.OwnedWindows.OfType<MessageBox>().Any()) ? newWindow.OwnedWindows.OfType<MessageBox>().First() : null;
        Check("closing the new window asks about its unsaved document", closePrompt != null && newWindow.IsVisible);
        closePrompt?.Close(MessageBoxResult.DontSave);
        PumpUntil(() => !MainWindow.OpenWindows.Contains(newWindow));
        Check("and Don't Save closes that window, leaving this one", !MainWindow.OpenWindows.Contains(newWindow) && window.IsVisible &&
              MainWindow.OpenWindows.Contains(window));
        Check("whose Window menu no longer lists it",
              !window.FindControl<MenuItem>("MenuWindow")!.Items.OfType<MenuItem>().Any(i => i.Header?.ToString()?.Contains(moving.Name) == true));
    }

    foreach (var tab in window.Tabs.ToList()) tab.Modified = false;
    while (window.Tabs.Count > 1) { window.Execute(AppCommand.CloseDocument); Pump(); }
    editor = window.CurrentEditor;
    View(viewBefore);
}

// =========================================================================
Console.WriteLine("Emacs keys in every document");
// =========================================================================

// Each tab has its own keymaps: Emacs must be on in a tab opened while it is,
// and in one that was open before it was chosen.
{
    var viewBefore = editor.ViewMode;
    View(EditorViewMode.Draft);
    foreach (var tab in window.Tabs.ToList()) tab.Modified = false;
    while (window.Tabs.Count > 1) { window.Execute(AppCommand.CloseDocument); Pump(); }
    var modeBefore = Field<KeyboardMode>("_keyboardMode");

    Press(PhysicalKey.N, RawInputModifiers.Control);         // open before Emacs is chosen
    var older = window.CurrentTab;
    while (Field<KeyboardMode>("_keyboardMode") != KeyboardMode.Emacs) window.Execute(AppCommand.CycleKeyboard);

    // C-n is next-line in Emacs, so new documents come from the menu.
    window.Execute(AppCommand.New);
    Pump();
    var newer = window.CurrentTab;
    foreach (var (tab, label) in new[] { (newer, "opened while Emacs was on"), (older, "opened before") })
    {
        while (window.CurrentTab != tab) { window.Execute(AppCommand.NextDocument); Pump(); }
        editor.Document = TextDocument.FromText("alpha beta gamma");
        editor.SetSelection(16, 16);
        editor.Focus();
        Pump();
        Press(PhysicalKey.A, RawInputModifiers.Control);      // C-a: start of line
        var atStart = editor.CaretIndex == 0;
        Press(PhysicalKey.F, RawInputModifiers.Alt);          // M-f: on to the next word's start, as Ctrl+Right does
        var forward = editor.CaretIndex == 6;
        Press(PhysicalKey.K, RawInputModifiers.Control);      // C-k: kill to end of line
        Check($"Emacs keys work in a document {label}: C-a, M-f, C-k",
              atStart && forward && editor.Text == "alpha ", $"start {atStart}, word {forward}, text \"{editor.Text}\"");
        tab.Modified = false;
    }

    while (Field<KeyboardMode>("_keyboardMode") != modeBefore) window.Execute(AppCommand.CycleKeyboard);
    while (window.Tabs.Count > 1) { window.CurrentTab.Modified = false; window.Execute(AppCommand.CloseDocument); Pump(); }
    View(viewBefore);
}

// =========================================================================
Console.WriteLine("The navigation pane");
// =========================================================================

{
    var viewBefore = editor.ViewMode;
    View(EditorViewMode.Page);
    foreach (var tab in window.Tabs.ToList()) tab.Modified = false;
    while (window.Tabs.Count > 1) { window.Execute(AppCommand.CloseDocument); Pump(); }

    var styles = StyleSheet.CreateDefault();
    Paragraph Styled(string style, string text) =>
        new(new[] { new Run(text, styles.Get(style).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(style)));
    TextDocument Guide() => new(new[]
    {
        Styled("Title", "Garden Guide"), Styled("Normal", "Intro."),
        Styled("Heading 1", "Soil"), Styled("Normal", "About soil."),
        Styled("Heading 2", "Compost"), Styled("Normal", "Heaps."),
        Styled("Heading 2", "Mulch"),
        Styled("Heading 1", "Water"), Styled("Normal", "Rain."),
        Styled("Heading 2", "Butts"), Styled("Normal", "Barrels."),
        new Paragraph("", styles.Get("Normal").Character),
    }) { Styles = styles };
    string Order() => string.Join(",", editor.Document.Paragraphs.Where(p => p.Format.StyleName != "Normal").Select(p => p.Text));

    window.CurrentTab.FilePath = null;
    editor.Document = Guide();
    editor.SetSelection(0, 0);
    Pump();
    var pane = window.FindControl<NavigationPane>("NavPane")!;
    Check("the navigation pane starts closed", !pane.IsVisible);

    typeof(MainWindow).GetMethod("OnToggleNavigation", Priv)!.Invoke(window, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    Pump();
    Check("View > Navigation Pane shows the headings as an outline",
          pane.IsVisible && string.Join(",", pane.ShownEntries.Select(e => $"{e.Level}{e.Text}")) == "1Garden Guide,1Soil,2Compost,2Mulch,1Water,2Butts",
          string.Join(",", pane.ShownEntries.Select(e => $"{e.Level}{e.Text}")));

    Border Row(string text) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(pane).OfType<Border>().First(b => b.Tag is OutlineEntry entry && entry.Text == text);
    Point Middle(Control c, double y = 0.5)
    {
        window.UpdateLayout();     // a pane just rebuilt has rows with no size until laid out
        return c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height * y), window)!.Value;
    }

    // A click goes to the heading.
    var waterRow = Middle(Row("Water"));
    // An earlier check left the pointer pressed, and so captured by what it
    // pressed; a release first, as a real mouse would have done long since.
    window.MouseUp(new Point(1, 1), MouseButton.Left);
    Pump();
    window.MouseDown(waterRow, MouseButton.Left);
    window.MouseUp(waterRow, MouseButton.Left);
    Pump();
    Check("clicking a heading takes the caret to it", editor.CaretIndex == editor.Document.StartOfParagraph(7) && pane.Current?.Text == "Water",
          $"caret {editor.CaretIndex}, current {pane.Current?.Text}");
    Shot(window, "navigation-pane");

    // The highlight follows the caret.
    editor.SetSelection(editor.Document.StartOfParagraph(5) + 2, editor.Document.StartOfParagraph(5) + 2);
    Pump();
    Check("the heading the caret is under is highlighted as it moves", pane.Current?.Text == "Compost", pane.Current?.Text ?? "none");

    // Drag Water above Soil.
    var from = Middle(Row("Water"));
    var to = Middle(Row("Soil"), 0.2);
    window.MouseDown(from, MouseButton.Left);
    window.MouseMove(new Point(from.X, from.Y - 10));
    window.MouseMove(to);
    Pump();
    window.MouseUp(to, MouseButton.Left);
    Pump();
    Check("dragging a heading moves its whole section", Order() == "Garden Guide,Water,Butts,Soil,Compost,Mulch" &&
          editor.Document.Paragraphs[3].Text == "Rain.", Order());
    Check("and the pane shows the new order", string.Join(",", pane.ShownEntries.Select(e => e.Text)) == "Garden Guide,Water,Butts,Soil,Compost,Mulch");
    editor.PerformUndo();
    Pump();
    Check("which one undo puts back", Order() == "Garden Guide,Soil,Compost,Mulch,Water,Butts", Order());

    // Alt+Shift with an arrow, from the document.
    editor.SetSelection(editor.Document.StartOfParagraph(7) + 1, editor.Document.StartOfParagraph(7) + 1);
    editor.Focus();
    Pump();
    Press(PhysicalKey.ArrowRight, RawInputModifiers.Alt | RawInputModifiers.Shift);
    Check("Alt+Shift+Right demotes the caret's heading and those under it",
          editor.Document.Paragraphs[7].Format.StyleName == "Heading 2" && editor.Document.Paragraphs[9].Format.StyleName == "Heading 3",
          $"{editor.Document.Paragraphs[7].Format.StyleName}, {editor.Document.Paragraphs[9].Format.StyleName}");
    Press(PhysicalKey.ArrowLeft, RawInputModifiers.Alt | RawInputModifiers.Shift);
    Press(PhysicalKey.ArrowUp, RawInputModifiers.Alt | RawInputModifiers.Shift);
    Check("Alt+Shift+Left promotes it back, and Alt+Shift+Up steps its section above the one before",
          editor.Document.Paragraphs[2].Text == "Water" && editor.Document.Paragraphs[2].Format.StyleName == "Heading 1" && Order() == "Garden Guide,Water,Butts,Soil,Compost,Mulch",
          Order());
    Press(PhysicalKey.ArrowLeft, RawInputModifiers.Alt | RawInputModifiers.Shift);
    Check("promoting past Heading 1 is refused, and says why", Field<TextBlock>("StatusText").Text?.Contains("as high as headings go") == true,
          Field<TextBlock>("StatusText").Text ?? "");

    // Folding a heading hides those under it.
    var arrow = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Row("Soil")).OfType<TextBlock>().First(t => t.Text is "▾");
    var arrowAt = Middle(arrow);
    window.MouseDown(arrowAt, MouseButton.Left);
    window.MouseUp(arrowAt, MouseButton.Left);
    Pump();
    Check("its arrow folds a heading's sub-headings away, and only those",
          string.Join(",", pane.ShownEntries.Select(e => e.Text)) == "Garden Guide,Water,Butts,Soil",
          string.Join(",", pane.ShownEntries.Select(e => e.Text)));

    // The text screen: no pane, and View > Navigation Pane opens a box.
    View(EditorViewMode.Text);
    Check("the pane gives way to the text screen", !pane.IsVisible);
    typeof(MainWindow).GetMethod("OnToggleNavigation", Priv)!.Invoke(window, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    Pump();
    var navBox = Top();
    var listed = navBox?.Controls.OfType<SharpWriter.TextMode.TextList>().FirstOrDefault();
    Check("on the text screen, View > Navigation Pane opens a Navigation box listing them",
          navBox?.Title == "Navigation" && listed != null && listed.Items.Count == 6 && listed.Items[2].StartsWith("  "),
          navBox?.Title ?? "none");
    Shot(window, "navigation-text-screen");
    listed?.Select(listed.Items.ToList().FindIndex(i => i.Trim() == "Butts"));
    Press(PhysicalKey.Enter);
    Check("and Enter goes to the heading chosen", Top() == null && editor.CaretParagraph == editor.Document.Paragraphs.ToList().FindIndex(p => p.Text == "Butts"),
          $"paragraph {editor.CaretParagraph}");
    View(EditorViewMode.Page);
    Check("the pane comes back after", pane.IsVisible);

    typeof(MainWindow).GetMethod("OnToggleNavigation", Priv)!.Invoke(window, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    Pump();
    Check("and View > Navigation Pane closes it", !pane.IsVisible);
    window.CurrentTab.Modified = false;
    View(viewBefore);
}

// =========================================================================
Console.WriteLine("The table of contents");
// =========================================================================

{
    var viewBefore = editor.ViewMode;
    View(EditorViewMode.Page);
    foreach (var tab in window.Tabs.ToList()) tab.Modified = false;
    while (window.Tabs.Count > 1) { window.Execute(AppCommand.CloseDocument); Pump(); }

    var styles = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 });
    Paragraph Styled(string style, string text) =>
        new(new[] { new Run(text, styles.Get(style).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(style)));
    var paragraphs = new List<Paragraph> { Styled("Title", "Garden Guide"), new Paragraph("", styles.Get("Normal").Character) };
    foreach (var (style, text) in new[] { ("Heading 1", "Soil"), ("Heading 2", "Compost"), ("Heading 2", "Mulch"), ("Heading 1", "Water"), ("Heading 2", "Butts"), ("Heading 3", "Overflow pipes") })
    {
        paragraphs.Add(Styled(style, text));
        for (var p = 0; p < 9; p++) paragraphs.Add(Styled("Normal", $"Notes on {text.ToLowerInvariant()}: " + string.Concat(Enumerable.Repeat("words to fill the page with ", 12))));
    }
    window.CurrentTab.FilePath = null;
    editor.Document = new TextDocument(paragraphs) { Styles = styles };
    editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1));
    editor.Focus();
    Pump();

    typeof(MainWindow).GetMethod("OnInsertContents", Priv)!.Invoke(window, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    Pump();
    var tocRun = editor.Document.Paragraphs[1].Runs.FirstOrDefault(r => r.IsToc);
    Check("Insert > Table of Contents puts one in its own paragraph", tocRun != null && editor.Document.Paragraphs[1].Runs.Count == 1,
          string.Join("|", editor.Document.Paragraphs.Take(3).Select(p => p.Text.Replace(Run.ObjectReplacement, '#'))));
    Check("and says how many headings it lists", Field<TextBlock>("StatusText").Text?.Contains("listing 6 headings") == true, Field<TextBlock>("StatusText").Text ?? "");
    editor.SetSelection(0, 0);
    Pump();
    Shot(window, "contents-page");

    // A real Ctrl+click on the "Water" entry.
    window.MouseUp(new Point(1, 1), MouseButton.Left);
    var placedRows = (System.Collections.IEnumerable)typeof(DocumentEditor).GetField("_contentsRows", Priv)!.GetValue(editor)!;
    var waterRow = placedRows.Cast<object>().Select(r => (Rect)r.GetType().GetField("Bounds")!.GetValue(r)!).ElementAt(4);   // the contents' title, Soil, Compost, Mulch, Water
    window.UpdateLayout();
    var at = editor.TranslatePoint(waterRow.Center, window)!.Value;
    window.MouseDown(at, MouseButton.Left, RawInputModifiers.Control);
    window.MouseUp(at, MouseButton.Left, RawInputModifiers.Control);
    Pump();
    Check("Ctrl+click on an entry goes to its heading", editor.Document.Paragraphs[editor.CaretParagraph].Text == "Water",
          editor.Document.Paragraphs[editor.CaretParagraph].Text);

    View(EditorViewMode.Text);
    editor.SetSelection(0, 0);
    Pump();
    Shot(window, "contents-text-screen");
    View(viewBefore);
    window.CurrentTab.Modified = false;
}

// =========================================================================
Console.WriteLine("Adventure documents (14.1)");
// =========================================================================

// File > New Adventure: a tab of its own with the Adventure menu, its styles in
// the style box and menu; Make an Ordinary Document and undo; and Format > Make
// This an Adventure on an ordinary document.
{
    var tabsBefore = window.Tabs.Count;
    var adventureMenu = menu.Items.OfType<MenuItem>().First(m => m.Name == "MenuAdventure");
    var makeItem = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "F_ormat").Items.OfType<MenuItem>().First(m => m.Name == "MenuMakeAdventure");
    Check("an ordinary document has no Adventure menu, and Format offers to make it one", !adventureMenu.IsVisible && makeItem.IsVisible);

    var fileMenu = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_File");
    fileMenu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "New Adv_enture").Items.OfType<MenuItem>().First(m => m.Tag as string == "dnd5e-srd5.2").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    editor = window.CurrentEditor;
    Check("File > New Adventure opens one in a new tab, its title selected to type over",
          window.Tabs.Count == tabsBefore + 1 && editor.Document.Adventure != null && editor.Selection.Length == "Untitled Adventure".Length);
    Check("with the Adventure menu, and not the offer to make it one", adventureMenu.IsVisible && !makeItem.IsVisible);
    var styleBox = Field<ComboBox>("StyleBox");
    Check("the style box lists the adventure styles", (styleBox.ItemsSource as IEnumerable<string>)?.Contains(AdventureStyles.ReadAloud) == true);

    // Adventure > Sidebar on the "What the Dungeon Master needs" paragraph.
    var target = editor.Document.Paragraphs.ToList().FindIndex(p => p.Text.StartsWith("What the Dungeon Master"));
    editor.SetSelection(editor.Document.StartOfParagraph(target), editor.Document.StartOfParagraph(target));
    Pump();
    adventureMenu.Items.OfType<MenuItem>().First(m => m.Tag as string == AdventureStyles.Sidebar).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("Adventure > Sidebar makes the paragraph a sidebar, boxed",
          editor.Document.Paragraphs[target].Format.StyleName == AdventureStyles.Sidebar && editor.Document.Paragraphs[target].Format.Box != null);

    View(EditorViewMode.Page);
    Shot(window, "adventure-new");
    View(EditorViewMode.Text);
    Shot(window, "adventure-text-screen");
    // What the bar shows: the text menu's own list, as drawn.
    var adventureBar = (SharpWriter.TextMode.TextMenu)typeof(MainWindow).GetField("_textMenu", Priv)!.GetValue(window)!;
    var barLabels = adventureBar.Bar.Select(n => n.Label).ToList();
    Check("the text screen's menu bar shows Adventure, between Table and Window",
          barLabels.IndexOf("Adventure") is var a and > 0 && barLabels[a - 1] == "Table" && barLabels[a + 1] == "Window",
          string.Join(" ", barLabels));
    View(EditorViewMode.Draft);

    adventureMenu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Make an _Ordinary Document").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("Make an Ordinary Document takes the menu away and keeps the styles",
          editor.Document.Adventure == null && !adventureMenu.IsVisible && editor.Document.Styles.Contains(AdventureStyles.ReadAloud));
    editor.PerformUndo();
    Pump();
    Check("and undo makes it an adventure again", editor.Document.Adventure != null && adventureMenu.IsVisible);

    // Stat blocks (14.2): Adventure > Insert Stat Block, written in the dialog.
    var endOfDocument = editor.Document.StartOfParagraph(editor.Document.Paragraphs.Count - 1);
    editor.SetSelection(endOfDocument, endOfDocument);
    Pump();
    adventureMenu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Insert Stat _Block...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var statWindow = window.OwnedWindows.OfType<StatBlockWindow>().FirstOrDefault();
    Check("Adventure > Insert Stat Block opens the dialog, a sample in it to write over", statWindow?.FindControl<TextBox>("NameBox")?.Text == "Goblin Warrior",
          statWindow?.Title ?? "no window");
    if (statWindow != null)
    {
        statWindow.FindControl<TextBox>("NameBox")!.Text = "Bog Hag";
        statWindow.FindControl<TextBox>("ActionsBox")!.Text = "Claw. Melee Attack Roll: +5, reach 5 ft.\nCroak. The hag croaks.";
        statWindow.FindControl<TextBox>("ActionsBox")!.Text += "";
        Pump();
        var preview = statWindow.FindControl<DocumentEditor>("Preview")!;
        Check("its preview follows the fields", preview.Document.Paragraphs[0].Runs[0].StatBlock?.Name == "Bog Hag");
        typeof(StatBlockWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(statWindow, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    var insertedBlock = editor.Document.Paragraphs.SelectMany(p => p.Runs).FirstOrDefault(r => r.IsStatBlock)?.StatBlock;
    Check("OK puts the stat block in, with the actions written a line each",
          insertedBlock?.Name == "Bog Hag" && insertedBlock.Actions.Count == 2 && insertedBlock.Actions[1] == new StatEntry("Croak", "The hag croaks."));

    // A double-click on it opens it to edit.
    View(EditorViewMode.Page);
    window.MouseUp(new Point(1, 1), MouseButton.Left);
    var statRows = (System.Collections.IEnumerable)typeof(DocumentEditor).GetField("_statRows", Priv)!.GetValue(editor)!;
    var nameRow = statRows.Cast<object>().Select(r => (Rect)r.GetType().GetField("Bounds")!.GetValue(r)!).ElementAt(1);
    editor.BringIntoView(nameRow);
    window.UpdateLayout();
    Pump();
    var onBlock = editor.TranslatePoint(nameRow.Center, window)!.Value;
    window.MouseDown(onBlock, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(onBlock, MouseButton.Left);
    window.MouseDown(onBlock, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(onBlock, MouseButton.Left);
    Pump();
    var editWindow = window.OwnedWindows.OfType<StatBlockWindow>().FirstOrDefault();
    Check("a double-click on a stat block opens it to edit", editWindow?.Title == "Stat Block: Bog Hag", editWindow?.Title ?? "no window");
    Shot(window, "stat-block-page");
    if (editWindow != null)
    {
        editWindow.FindControl<TextBox>("AcBox")!.Text = "17";
        Pump();
        typeof(StatBlockWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(editWindow, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("and OK changes it in place", editor.Document.Paragraphs.SelectMany(p => p.Runs).Single(r => r.IsStatBlock).StatBlock!.ArmorClass == 17);
    editor.PerformUndo();
    Pump();
    Check("which undo takes back", editor.Document.Paragraphs.SelectMany(p => p.Runs).Single(r => r.IsStatBlock).StatBlock!.ArmorClass == 15);

    // On the text screen, the dialog is the text screen's.
    View(EditorViewMode.Text);
    editor.SetSelection(0, 0);
    Pump();
    typeof(MainWindow).GetMethod("OnInsertStatBlock", Priv)!.Invoke(window, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    Pump();
    var topDialog = typeof(MainWindow).GetProperty("TopDialog", Priv)!.GetValue(window) as SharpWriter.TextMode.TextDialog;
    Check("on the text screen, Insert Stat Block is a text-screen dialog", topDialog?.Title == "Insert Stat Block", topDialog?.Title ?? "none");
    Shot(window, "stat-block-text-dialog");
    Press(PhysicalKey.Enter);
    Pump();
    Check("whose OK puts the sample in", editor.Document.Paragraphs.SelectMany(p => p.Runs).Count(r => r.IsStatBlock) == 2);
    Shot(window, "stat-block-text-screen");
    View(EditorViewMode.Draft);

    // The SRD library (14.3): a monster in as a stat block, the credit once, a spell as paragraphs.
    var blocksBefore = editor.Document.Paragraphs.SelectMany(p => p.Runs).Count(r => r.IsStatBlock);
    var docEnd = editor.Document.StartOfParagraph(editor.Document.Paragraphs.Count - 1);
    editor.SetSelection(docEnd, docEnd);
    Pump();
    adventureMenu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "SRD _Library...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var libraryWindow = window.OwnedWindows.OfType<SrdLibraryWindow>().FirstOrDefault();
    var results = libraryWindow?.FindControl<ListBox>("Results");
    Check("Adventure > SRD Library opens the library, every entry listed", libraryWindow != null && (results?.ItemCount ?? 0) > 900,
          $"{libraryWindow?.Title}: {results?.ItemCount} entries");
    if (libraryWindow != null)
    {
        libraryWindow.FindControl<TextBox>("SearchBox")!.Text = "aboleth";
        Pump();
        var preview = libraryWindow.FindControl<DocumentEditor>("Preview")!;
        Check("a search narrows it, the best match first and shown", results!.ItemCount >= 1 &&
              (results.Items.Cast<object>().First() as string)?.StartsWith("Aboleth —") == true &&
              preview.Document.Paragraphs[0].Runs[0].StatBlock?.Name == "Aboleth", $"{results.ItemCount}: {results.Items.Cast<object>().FirstOrDefault()}");
        Shot(libraryWindow, "srd-library");
        typeof(SrdLibraryWindow).GetMethod("OnInsert", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(libraryWindow, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        PumpUntil(() => editor.Document.Paragraphs.SelectMany(p => p.Runs).Count(r => r.IsStatBlock) > blocksBefore);
    }
    var aboleth = editor.Document.Paragraphs.SelectMany(p => p.Runs).LastOrDefault(r => r.IsStatBlock)?.StatBlock;
    var creditCount = editor.Document.Paragraphs.Count(p => p.Text.StartsWith("This work includes material from the System Reference Document 5.2.1"));
    Check("Insert puts the Aboleth in as a stat block, and the licence's credit at the end, once",
          aboleth?.Name == "Aboleth" && aboleth.LegendaryActions.Count == 2 && creditCount == 1 &&
          editor.Document.Paragraphs.Last(p => p.Length > 0).Text.StartsWith("This work includes material"), $"{aboleth?.Name}, {creditCount} credits");

    // On the text screen, a spell.
    View(EditorViewMode.Text);
    typeof(MainWindow).GetMethod("OnSrdLibrary", Priv)!.Invoke(window, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    Pump();
    var libraryBox = typeof(MainWindow).GetProperty("TopDialog", Priv)!.GetValue(window) as SharpWriter.TextMode.TextDialog;
    Check("on the text screen, the library is a text-screen dialog", libraryBox?.Title == "SRD 5.2.1 Library", libraryBox?.Title ?? "none");
    foreach (var c in "fireball") { window.KeyTextInput(c.ToString()); Pump(); }
    Shot(window, "srd-library-text");
    Press(PhysicalKey.Enter);
    Pump();
    Check("typing searches it, and Enter puts the spell in as paragraphs, with no second credit",
          editor.Document.Paragraphs.Any(p => p.Text == "Fireball" && p.Format.StyleName == "Heading 3") &&
          editor.Document.Paragraphs.Any(p => p.Text == "Level 3 Evocation (Sorcerer, Wizard)") &&
          editor.Document.Paragraphs.Count(p => p.Text.StartsWith("This work includes material from the System Reference Document 5.2.1")) == 1);
    View(EditorViewMode.Draft);

    // The encounter builder (14.4): two bugbears and a goblin boss for four 3rd-level characters.
    adventureMenu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "E_ncounter Builder...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var encounterWindow = window.OwnedWindows.OfType<EncounterWindow>().FirstOrDefault();
    Check("Adventure > Encounter Builder opens it, the document's stat blocks offered first",
          encounterWindow?.FindControl<ListBox>("CandidateList")?.Items.Cast<object>().First() is string first && first.EndsWith("(in the document)"),
          encounterWindow?.FindControl<ListBox>("CandidateList")?.Items.Cast<object>().FirstOrDefault()?.ToString() ?? "no window");
    if (encounterWindow != null)
    {
        var add = typeof(EncounterWindow).GetMethod("OnAdd", BindingFlags.NonPublic | BindingFlags.Instance)!;
        void Pick(string name, int times)
        {
            encounterWindow.FindControl<TextBox>("SearchBox")!.Text = name;
            Pump();
            for (var n = 0; n < times; n++) add.Invoke(encounterWindow, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
            Pump();
        }
        encounterWindow.FindControl<TextBox>("CountBox")!.Text = "4";
        encounterWindow.FindControl<TextBox>("LevelBox")!.Text = "3";
        Pick("bugbear warrior", 2);
        Pick("goblin boss", 1);
        var verdictText = encounterWindow.FindControl<TextBlock>("DifficultyText")!.Text;
        var totalText = encounterWindow.FindControl<TextBlock>("TotalText")!.Text;
        var budgetText = encounterWindow.FindControl<TextBlock>("BudgetText")!.Text ?? "";
        Check("the budgets for four 3rd-level characters, and 600 XP rated Low", verdictText == "Low" && totalText == "600 XP" &&
              budgetText.Contains("Low 600 · Moderate 900 · High 1,600"), $"{verdictText}, {totalText}, {budgetText}");
        Pick("goblin boss", 1);
        Check("one more goblin boss makes it Moderate", encounterWindow.FindControl<TextBlock>("DifficultyText")!.Text == "Moderate");
        Shot(encounterWindow, "encounter-builder");
        typeof(EncounterWindow).GetMethod("OnInsert", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(encounterWindow, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    var summaryParagraph = editor.Document.Paragraphs.FirstOrDefault(p => p.Text.StartsWith("Encounter (Moderate): 2 Bugbear Warriors (400 XP) and 2 Goblin Bosses"));
    var blockNames = editor.Document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsStatBlock).Select(r => r.StatBlock!.Name).ToList();
    Check("Insert Encounter puts a DM note summing it up, and the stat blocks the document lacked",
          summaryParagraph?.Format.StyleName == AdventureStyles.DmNote && blockNames.Contains("Bugbear Warrior") && blockNames.Contains("Goblin Boss") &&
          editor.Document.Paragraphs.Count(p => p.Text.StartsWith("This work includes material from the System Reference Document 5.2.1")) == 1,
          summaryParagraph?.Text ?? "no summary");
    Check("and the party is kept with the adventure", editor.Document.Adventure?.Party is [{ Count: 4, Level: 3 }]);

    // On the text screen.
    View(EditorViewMode.Text);
    typeof(MainWindow).GetMethod("OnEncounterBuilder", Priv)!.Invoke(window, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    Pump();
    var encounterBox = typeof(MainWindow).GetProperty("TopDialog", Priv)!.GetValue(window) as SharpWriter.TextMode.TextDialog;
    Check("on the text screen, the builder is a text-screen dialog, the party as it was left", encounterBox?.Title == "Encounter Builder" &&
          encounterBox.Controls.OfType<SharpWriter.TextMode.TextField>().First().Text == "4", encounterBox?.Title ?? "none");
    Shot(window, "encounter-builder-text");
    Press(PhysicalKey.Escape);
    Pump();
    View(EditorViewMode.Draft);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;

    // An ordinary document made one, through Format.
    window.Execute(AppCommand.New);
    Pump();
    editor = window.CurrentEditor;
    editor.InsertText("Plain words");
    Pump();
    makeItem.Items.OfType<MenuItem>().First(m => m.Tag as string == "dnd5e-srd5.2").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("Format > Make This an Adventure restyles it in the system's look, as one undo step",
          editor.Document.Adventure != null && editor.Document.Paragraphs[0].Runs[0].Format.FontFamily == "Palatino Linotype" && adventureMenu.IsVisible);
    editor.PerformUndo();
    Pump();
    Check("which undo takes back, font and all", editor.Document.Adventure == null && editor.Document.Paragraphs[0].Runs[0].Format.FontFamily != "Palatino Linotype" &&
          !adventureMenu.IsVisible && editor.Document.Paragraphs[0].Text == "Plain words");

    // DCC (15.1): the same document made a DCC adventure; the menu becomes DCC's.
    makeItem.Items.OfType<MenuItem>().First(m => m.Tag as string == "dcc-rpg").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var noteItem = adventureMenu.Items.OfType<MenuItem>().First(m => m.Name == "MenuNoteStyle");
    MenuItem Named(string name) => adventureMenu.Items.OfType<MenuItem>().First(m => m.Name == name);
    Check("Format > Make This an Adventure > DCC RPG: DCC's look, and its menu: a Judge Note, no SRD library, no encounter builder",
          editor.Document.Adventure?.Definition == AdventureSystem.Dcc && editor.Document.Paragraphs[0].Runs[0].Format.FontFamily == "Book Antiqua" &&
          noteItem.Header?.ToString() == "_Judge Note" && noteItem.Tag as string == AdventureStyles.JudgeNote &&
          !Named("MenuSrdLibrary").IsVisible && !Named("MenuEncounter").IsVisible, noteItem.Header?.ToString() ?? "");
    noteItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("Adventure > Judge Note makes the paragraph one", editor.Document.Paragraphs[0].Format.StyleName == AdventureStyles.JudgeNote);

    // Another tab, a 5e adventure: the menu is 5e's again; back to the DCC one, DCC's.
    fileMenu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "New Adv_enture").Items.OfType<MenuItem>().First(m => m.Tag as string == "dnd5e-srd5.2")
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    editor = window.CurrentEditor;
    Check("in a 5e adventure's tab the menu is 5e's: a DM Note, the library, the encounter builder",
          noteItem.Header?.ToString() == "_DM Note" && Named("MenuSrdLibrary").IsVisible && Named("MenuEncounter").IsVisible);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
    Check("and back in the DCC one, DCC's", noteItem.Header?.ToString() == "_Judge Note" && !Named("MenuEncounter").IsVisible);

    // Pathfinder (37): each edition's adventure, from File > New Adventure; its menu is its own.
    foreach (var pf_id in new[] { "pf1-ogl", "pf2-legacy-ogl", "pf2-remaster-orc" })
    {
        fileMenu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "New Adv_enture").Items.OfType<MenuItem>().First(m => m.Tag as string == pf_id)
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        editor = window.CurrentEditor;
        var pf_system = editor.Document.Adventure?.Definition;
        Check($"New Adventure > {pf_system?.Name}: its look, a GM Note, its Reference Library and encounter builder, its stat blocks",
              pf_system?.Id == pf_id && noteItem.Header?.ToString() == "_GM Note" &&
              Named("MenuSrdLibrary").IsVisible && Named("MenuSrdLibrary").Header?.ToString() == "Reference _Library..." &&
              Named("MenuEncounter").IsVisible && Named("MenuInsertStatBlock").Header?.ToString() == "Insert Stat _Block..." &&
              editor.Document.Styles.Contains(AdventureStyles.GmNote) && SrdData.For(pf_system!) is { Entries.Count: > 1000 },
              $"{noteItem.Header} / {Named("MenuSrdLibrary").Header}");
        window.CurrentTab.Modified = false;
        window.Execute(AppCommand.CloseDocument);
        Pump();
        editor = window.CurrentEditor;
    }
    Check("and back in the DCC one after them, DCC's", noteItem.Header?.ToString() == "_Judge Note" && editor.Document.Adventure?.Definition == AdventureSystem.Dcc);

    // DCC stat lines (15.2): Insert Stat Line, written in DCC's own dialog; a double-click edits it there.
    var insertLine = Named("MenuInsertStatBlock");
    Check("the menu offers DCC's stat line", insertLine.IsVisible && insertLine.Header?.ToString() == "Insert S_tat Line...", insertLine.Header?.ToString() ?? "");
    var lineEnd = editor.Document.StartOfParagraph(editor.Document.Paragraphs.Count - 1);
    editor.SetSelection(lineEnd, lineEnd);
    Pump();
    insertLine.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var dccWindow = window.OwnedWindows.OfType<DccStatWindow>().FirstOrDefault();
    Check("which opens DCC's dialog, a goblin in it to write over", dccWindow?.FindControl<TextBox>("NameBox")?.Text == "Goblin", dccWindow?.Title ?? "no window");
    if (dccWindow != null)
    {
        dccWindow.FindControl<TextBox>("NameBox")!.Text = "Beastmen";
        dccWindow.FindControl<TextBox>("AppearingBox")!.Text = "4";
        dccWindow.FindControl<TextBox>("WillBox")!.Text = "-2";
        Pump();
        Check("its preview reads as the line will", dccWindow.FindControl<DocumentEditor>("Preview")!.Document.Paragraphs[0].Runs[0].StatBlock?.Lines()[0].Text
              .StartsWith("Beastmen (4): Init +1;") == true);
        Shot(dccWindow, "dcc-stat-dialog");
        typeof(DccStatWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(dccWindow, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    var beastmen = editor.Document.Paragraphs.SelectMany(p => p.Runs).FirstOrDefault(r => r.IsStatBlock)?.StatBlock;
    Check("OK puts a DCC line in", beastmen is { Kind: StatBlockKind.Line, Name: "Beastmen", Will: -2 } &&
          beastmen.Lines()[0].Text.Contains("SV Fort +0, Ref +1, Will -2; AL C."), beastmen?.Lines()[0].Text ?? "none");

    View(EditorViewMode.Page);
    window.MouseUp(new Point(1, 1), MouseButton.Left);
    var lineRow = ((System.Collections.IEnumerable)typeof(DocumentEditor).GetField("_statRows", Priv)!.GetValue(editor)!).Cast<object>()
        .Select(r => (Rect)r.GetType().GetField("Bounds")!.GetValue(r)!).ElementAt(1);
    editor.BringIntoView(lineRow);
    window.UpdateLayout();
    Pump();
    var onLine = editor.TranslatePoint(lineRow.Center, window)!.Value;
    window.MouseDown(onLine, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(onLine, MouseButton.Left);
    window.MouseDown(onLine, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(onLine, MouseButton.Left);
    Pump();
    Shot(window, "dcc-stat-line");
    var dccEdit = window.OwnedWindows.OfType<DccStatWindow>().FirstOrDefault();
    Check("a double-click on it opens DCC's dialog to edit it", dccEdit?.Title == "DCC Stat Line: Beastmen", dccEdit?.Title ?? "no window");
    dccEdit?.Close();
    Pump();
    View(EditorViewMode.Draft);

    // A new DCC adventure from the File menu.
    fileMenu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "New Adv_enture").Items.OfType<MenuItem>().First(m => m.Tag as string == "dcc-rpg")
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    editor = window.CurrentEditor;
    Check("File > New Adventure > DCC RPG opens a DCC funnel to write over", editor.Document.Adventure?.Definition == AdventureSystem.Dcc &&
          editor.Document.Paragraphs[1].Text.Contains("0-level characters"));
    View(EditorViewMode.Page);
    Shot(window, "dcc-adventure");
    View(EditorViewMode.Draft);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Tracked changes (16.2)");
{
    window.Execute(AppCommand.New);
    Pump();
    editor = window.CurrentEditor;
    editor.Author = "Rory";
    editor.InsertText("The garden grew 40 kinds of rose.");
    Pump();
    var trackItem = window.FindControl<MenuItem>("MenuTrackChanges")!;
    var reviewMenu = (MenuItem)trackItem.Parent!;
    var status = window.FindControl<TextBlock>("OvertypeText")!;
    MenuItem Review(string header) => reviewMenu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == header);
    void Click(MenuItem item) { item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }

    Press(PhysicalKey.E, RawInputModifiers.Control | RawInputModifiers.Shift);
    Check("Ctrl+Shift+E turns tracking on: TRK in the status bar, a tick in the menu",
          editor.TrackChanges && status.Text == "TRK" && trackItem.Header?.ToString() == "✓ _Track Changes", $"{status.Text} / {trackItem.Header}");

    // Typed over, and a word deleted with Backspace, as a person would.
    editor.SetSelection(16, 18);
    Pump();
    Type("4");
    Type("2");
    editor.SetSelection(editor.Document.Length - 1, editor.Document.Length - 1);   // before the full stop
    Pump();
    for (var i = 0; i < " of rose".Length; i++) Press(PhysicalKey.Backspace);
    string Marked() => string.Concat(editor.Document.Paragraphs.SelectMany(p => p.Runs).Select(r => r.Format.Revision?.Kind switch
    {
        RevisionKind.Insert => "[+" + r.Text + "]",
        RevisionKind.Delete => "[-" + r.Text + "]",
        _ => r.Text,
    }));
    Check("typing over 40 and backspacing a phrase mark both, in place", Marked() == "The garden grew [-40][+42] kinds[- of rose].", Marked());
    Check("Backspace leaves the caret before what it marked", editor.CaretIndex == "The garden grew 4042 kinds".Length, editor.CaretIndex.ToString());
    View(EditorViewMode.Page);
    Shot(window, "track-changes");

    Click(reviewMenu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Show").Items.OfType<MenuItem>().First(m => m.Tag as string == "Final"));
    Check("Review > Show > Final: every tab shows the final text, the menu says so",
          editor.MarkupView == MarkupView.Final && window.FindControl<MenuItem>("MenuMarkupFinal")!.Header?.ToString() == "● _Final");
    Shot(window, "track-changes-final");
    Click(window.FindControl<MenuItem>("MenuMarkupAll")!);

    editor.SetSelection(0, 0);
    Click(Review("_Next Change"));
    Check("Review > Next Change selects the first, and the status line says whose", editor.Selection == (16, 2) &&
          window.FindControl<TextBlock>("StatusText")!.Text!.StartsWith("Deleted: Rory"), window.FindControl<TextBlock>("StatusText")!.Text ?? "");
    Click(Review("A_ccept Change"));
    Check("Accept Change takes the 40 out and moves to the next", Marked() == "The garden grew [+42] kinds[- of rose]." && editor.Selection == (16, 2), Marked());
    Click(Review("Reject All C_hanges"));
    Check("Reject All Changes takes back the rest", Marked() == "The garden grew  kinds of rose.", Marked());
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Click(Review("Accept A_ll Changes"));
    Check("after an undo, Accept All Changes leaves the final text", Marked() == "The garden grew 42 kinds.", Marked());

    Press(PhysicalKey.E, RawInputModifiers.Control | RawInputModifiers.Shift);
    Check("Ctrl+Shift+E again turns it off", !editor.TrackChanges && status.Text == "", status.Text ?? "");

    // On the text screen: the Review menu, and the changes in colour.
    Press(PhysicalKey.E, RawInputModifiers.Control | RawInputModifiers.Shift);
    editor.SetSelection(editor.Document.Length - 1, editor.Document.Length - 1);
    Type(" and lilies");
    View(EditorViewMode.Text);
    Press(PhysicalKey.R, RawInputModifiers.Alt);
    Shot(window, "track-changes-text-menu");
    Check("the text screen's status line says TRK", status.Text == "TRK");
    Press(PhysicalKey.Escape);
    Press(PhysicalKey.Escape);
    View(EditorViewMode.Draft);

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Comments (16.3)");
{
    window.Execute(AppCommand.New);
    Pump();
    editor = window.CurrentEditor;
    editor.Author = "Rory";
    editor.InsertText("The garden grew forty kinds of rose.");
    editor.SetSelection(18, 18);
    Pump();
    var pane = window.FindControl<CommentsPane>("CommentPane")!;

    Press(PhysicalKey.M, RawInputModifiers.Control | RawInputModifiers.Alt);
    Check("Ctrl+Alt+M opens the comments pane with a box to write in, the word at the caret selected",
          pane.IsVisible && pane.DraftBox != null && editor.Selection == (16, 5), $"visible {pane.IsVisible}, box {pane.DraftBox != null}, {editor.Selection}");
    Shot(window, "comment-new");
    Type("Is that right?");
    Press(PhysicalKey.Enter, RawInputModifiers.Control);
    Pump();
    Check("typed, and Ctrl+Enter posts it on that word", editor.Document.Comments.SingleOrDefault()?.Text == "Is that right?" &&
          Revisions.RangeOf(editor.Document, 1) == (16, 5) && pane.ShownIds.SequenceEqual(new[] { 1 }),
          $"comments [{string.Join(",", editor.Document.Comments.Select(c => c.Text))}], text {editor.Document.GetText()}, box {pane.DraftBox?.Text}");

    // A reply, through the card's own button.
    Avalonia.Controls.Button ButtonOn(string label) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(pane).OfType<Avalonia.Controls.Button>().First(b => b.Content as string == label);
    void Press_(Avalonia.Controls.Button b) { b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Pump(); }
    Press_(ButtonOn("Reply"));
    Check("Reply opens a box under the comment", pane.DraftBox != null && pane.DraftBox.IsFocused, pane.DraftBox?.IsFocused.ToString() ?? "no box");
    Type("Yes, counted.");
    Press_(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(pane).OfType<Avalonia.Controls.Button>().First(b => b.Name == "PostButton"));   // the box's own button posts it
    Check("and posts a reply in its thread", pane.ShownIds.SequenceEqual(new[] { 1, 2 }) && editor.Document.Comments[1].ParentId == 1,
          string.Join(",", pane.ShownIds));
    Shot(window, "comments-pane");

    // A click on the card selects its text.
    editor.SetSelection(0, 0);
    Pump();
    var card = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(pane).OfType<Avalonia.Controls.Border>().First(b => b.Tag is int t && t == 1);
    var cardAt = card.TranslatePoint(new Point(10, 8), window)!.Value;
    window.MouseDown(cardAt, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(cardAt, MouseButton.Left);
    Pump();
    Check("a click on a comment selects the text it is on", editor.Selection == (16, 5), editor.Selection.ToString());

    Press_(ButtonOn("Resolve"));
    Check("Resolve marks it and its reply resolved, and the card says so",
          editor.Document.Comments.All(c => c.Done) && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(pane).OfType<TextBlock>().Any(t => t.Text == "Resolved"));
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Pump();
    Check("Ctrl+Z reopens it", editor.Document.Comments.All(c => !c.Done));

    // On the text screen: the Comments box.
    View(EditorViewMode.Text);
    Check("the pane is hidden on the text screen", !pane.IsVisible);
    window.FindControl<MenuItem>("MenuCommentsPane")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var commentsBox = Top();
    Check("Review > Comments Pane opens a Comments box listing the thread", commentsBox?.Title == "Comments" &&
          commentsBox.Controls.OfType<SharpWriter.TextMode.TextList>().Single().Items.Count == 2, commentsBox?.Title ?? "none");
    Shot(window, "comments-text-box");
    Press(PhysicalKey.Escape);
    Pump();
    editor.SetSelection(22, 27);
    Press(PhysicalKey.M, RawInputModifiers.Control | RawInputModifiers.Alt);
    var ask = Top();
    Check("Ctrl+Alt+M on the text screen asks for the words in a box", ask?.Title?.StartsWith("New Comment on “kinds”") == true, ask?.Title ?? "none");
    Type("Which kinds?");
    Press(PhysicalKey.Enter);
    Pump();
    Check("Enter adds it", editor.Document.Comments.Any(c => c.Text == "Which kinds?" && Revisions.RangeOf(editor.Document, c.Id) == (22, 5)));
    View(EditorViewMode.Draft);
    Check("and back in a graphical view the pane is there again, both comments in it", pane.IsVisible && pane.ShownIds.Count == 3,
          string.Join(",", pane.ShownIds));

    window.FindControl<MenuItem>("MenuCommentsPane")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("Review > Comments Pane closes it", !pane.IsVisible);

    // Tools > User Name: the name changes and comments are marked with, in every document.
    var toolsMenu = window.FindControl<MenuItem>("MenuTypewriter")!.Parent as MenuItem;
    var userNameItem = toolsMenu!.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_User Name...");
    userNameItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var nameWindow = window.OwnedWindows.OfType<UserNameWindow>().FirstOrDefault();
    Check("Tools > User Name opens its dialog, empty for the Windows name, which it names",
          nameWindow?.FindControl<TextBox>("NameBox")?.Text == "" &&
          nameWindow.FindControl<TextBlock>("DefaultText")?.Text?.Contains(Environment.UserName) == true, nameWindow?.Title ?? "no window");
    if (nameWindow != null)
    {
        Shot(nameWindow, "dialog-user-name");
        nameWindow.FindControl<TextBox>("NameBox")!.Text = "A. Reviewer";
        typeof(UserNameWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(nameWindow, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("OK: every document's changes and comments are marked with it", window.CurrentEditor.Author == "A. Reviewer");
    View(EditorViewMode.Text);
    userNameItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var nameBox = Top();
    Check("on the text screen it is a box, the name in it", nameBox?.Title == "User Name" &&
          nameBox.Controls.OfType<SharpWriter.TextMode.TextField>().Single().Text == "A. Reviewer", nameBox?.Title ?? "none");
    Shot(window, "user-name-text");
    for (var k = 0; k < "A. Reviewer".Length; k++) Press(PhysicalKey.Backspace);
    Press(PhysicalKey.Enter);
    Pump();
    Check("emptied, it is the Windows name again", window.CurrentEditor.Author == Environment.UserName, window.CurrentEditor.Author);
    View(EditorViewMode.Draft);

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Format painter (17)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    var fancy = CharacterFormat.Default with { Bold = true, Italic = true, FontFamily = "Georgia", FontSize = 20, Foreground = "#C00000" };
    var centred = ParagraphFormat.Default with { Alignment = ParagraphAlignment.Center, SpaceAfter = 12 };
    editor.Document = new TextDocument(new[]
    {
        new Paragraph(new[] { new Run("Fancy", fancy), new Run(" heading", CharacterFormat.Default) }, centred),
        new Paragraph("plain words to paint here, and more.", CharacterFormat.Default),
    });
    editor.Focus();
    Pump();
    var second = editor.Document.StartOfParagraph(1);
    var status = window.FindControl<TextBlock>("OvertypeText")!;
    var brush = window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("BtnFormatPainter")!;
    var brushAt = brush.TranslatePoint(new Point(brush.Bounds.Width / 2, brush.Bounds.Height / 2), window)!.Value;
    var painterItem = window.FindControl<MenuItem>("MenuFormatPainter")!;

    // Where an offset's text is on the window, from the caret drawn there.
    Point TextAt(int offset)
    {
        editor.SetSelection(offset, offset);
        Pump();
        var rect = (Rect)typeof(DocumentEditor).GetMethod("CaretRect", Priv)!.Invoke(editor, null)!;
        return editor.TranslatePoint(new Point(rect.X + 1, rect.Y + rect.Height / 2), window)!.Value;
    }
    void ClickAt(Point p, int times = 1)
    {
        for (var k = 0; k < times; k++)
        {
            window.MouseDown(p, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(p, MouseButton.Left, RawInputModifiers.None);
        }
        Pump();
    }
    string Look(int offset) { var f = editor.Document.CharacterFormatAt(offset + 1); return $"{(f.Bold ? "B" : "")}{(f.Italic ? "I" : "")} {f.FontFamily} {f.FontSize}"; }
    var fancyLook = $"BI Georgia 20";

    var wordsFrom = TextAt(second + 6);
    var wordsTo = TextAt(second + 11);
    var paintAt = TextAt(second + 17);      // inside "paint", 15-20
    var hereAt = TextAt(second + 22);       // inside "here", 21-25

    // A click on the brush with the caret in "Fancy": letters and paragraph picked up, armed for one go.
    editor.SetSelection(2, 2);
    Pump();
    ClickAt(brushAt);
    Check("a click on the brush arms it: FMT, the brush down, the brush cursor, Format > Format Painter ticked",
          editor.FormatPainterArmed && !editor.FormatPainterSticky && status.Text == "FMT" && brush.IsChecked == true &&
          editor.Cursor != null && painterItem.Header?.ToString() == "✓ Format _Painter",
          $"armed {editor.FormatPainterArmed}, status '{status.Text}', brush {brush.IsChecked}, menu {painterItem.Header}");
    Shot(window, "format-painter-armed");

    // Dragged over "words": painted, letters and the paragraph, and the painter put down.
    window.MouseDown(wordsFrom, MouseButton.Left, RawInputModifiers.None);
    window.MouseMove(wordsTo, RawInputModifiers.None);
    window.MouseUp(wordsTo, MouseButton.Left, RawInputModifiers.None);
    Pump();
    Check("a drag over a word paints it, and its paragraph takes the centring",
          Look(second + 6) == fancyLook && Look(second + 10) == fancyLook && Look(second + 12) != fancyLook &&
          editor.Document.Paragraphs[1].Format.Alignment == ParagraphAlignment.Center,
          $"{Look(second + 6)} / {Look(second + 12)} / {editor.Document.Paragraphs[1].Format.Alignment}");
    Check("then the brush is put down: no FMT, the cursor back", !editor.FormatPainterArmed && status.Text == "" && brush.IsChecked == false && editor.Cursor == null);
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one Ctrl+Z takes it all back", Look(second + 6) != fancyLook && editor.Document.Paragraphs[1].Format.Alignment == ParagraphAlignment.Left);

    // A double-click keeps it: two words clicked, then Esc.
    editor.SetSelection(1, 3);   // inside "Fancy": letters only
    Pump();
    ClickAt(brushAt, times: 2);
    Check("a double-click on the brush keeps it armed", editor.FormatPainterArmed && editor.FormatPainterSticky);
    ClickAt(paintAt);
    hereAt = TextAt(second + 22);   // "paint", painted larger, has moved it
    ClickAt(hereAt);
    Check("each word clicked is painted, the paragraph left alone, and the brush still armed",
          Look(second + 15) == fancyLook && Look(second + 19) == fancyLook && Look(second + 20) != fancyLook &&
          Look(second + 21) == fancyLook && Look(second + 24) == fancyLook && Look(second + 25) != fancyLook &&
          editor.Document.Paragraphs[1].Format.Alignment == ParagraphAlignment.Left && editor.FormatPainterArmed,
          $"{Look(second + 15)} / {Look(second + 20)} / {Look(second + 21)} / {Look(second + 25)}");
    Press(PhysicalKey.Escape);
    Check("Esc puts it down", !editor.FormatPainterArmed && status.Text == "");

    // Ctrl+Shift+C and Ctrl+Shift+V, over a tracked insertion with a comment on it.
    var change = new Revision(RevisionKind.Insert, "Zoe", new DateTime(2026, 10, 22, 10, 0, 0));
    editor.Document.MapCharacterFormat(second, 5, f => f with { Revision = change, Comments = "1" });
    editor.SetSelection(0, 5);
    Press(PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift);
    editor.SetSelection(second, second + 5);
    Press(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Shift);
    var painted = editor.Document.CharacterFormatAt(second + 1);
    Check("Ctrl+Shift+C then Ctrl+Shift+V paints a selection; its tracked change and comment stay",
          Look(second) == fancyLook && painted.Revision == change && painted.Comments == "1" &&
          editor.Document.Paragraphs[1].Format.Alignment == ParagraphAlignment.Left,
          $"{Look(second)}, change {painted.Revision?.Author}, comments {painted.Comments}");
    Check("and Ctrl+Shift+V did not paste text", editor.Document.GetText().EndsWith("plain words to paint here, and more."), editor.Document.GetText());

    // On the text screen: the menu arms it, FMT on the status line, Esc puts it down.
    View(EditorViewMode.Text);
    painterItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("on the text screen Format > Format Painter arms it, FMT on the status line", editor.FormatPainterArmed && status.Text == "FMT");
    Shot(window, "format-painter-text");
    Press(PhysicalKey.Escape);
    Check("and Esc puts it down there too", !editor.FormatPainterArmed, status.Text ?? "");
    View(EditorViewMode.Draft);

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Symbols (18)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    editor.Focus();
    Pump();

    // The names are read in the background; once they are, the menu carries them.
    _ = SymbolData.Catalog;
    var symbolMenu = window.FindControl<MenuItem>("MenuSymbol")!;
    for (var k = 0; k < 50 && !(symbolMenu.ItemsSource?.OfType<MenuItem>().FirstOrDefault()?.Header?.ToString()?.Contains("Euro") ?? false); k++)
    {
        Thread.Sleep(20);
        Pump();
    }
    var symbolItems = symbolMenu.ItemsSource!.OfType<MenuItem>().ToList();
    Check("Insert > Symbol: the 20 recent, named, with keys 1-0 then A-J, then More Symbols",
          symbolItems.Count == 21 && symbolItems[0].Header?.ToString() == "_1  €   Euro Sign" &&
          symbolItems[10].Header?.ToString()?.StartsWith("_A  ÷") == true && symbolItems[^1].Header?.ToString() == "_More Symbols...",
          $"{symbolItems.Count}: {symbolItems.FirstOrDefault()?.Header} / {symbolItems.ElementAtOrDefault(10)?.Header}");

    void ClickItem(MenuItem item) { item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }
    ClickItem(symbolItems[2]);   // ¥
    Check("clicking one puts it in, and it moves to the top of the list",
          editor.Document.GetText() == "¥" && window.FindControl<MenuItem>("MenuSymbol")!.ItemsSource!.OfType<MenuItem>().First().Tag as string == "¥",
          editor.Document.GetText());

    // Alt+X, both ways.
    Type(" 2192");
    Press(PhysicalKey.X, RawInputModifiers.Alt);
    Check("Alt+X after 2192 makes it an arrow", editor.Document.GetText() == "¥ →", editor.Document.GetText());
    Press(PhysicalKey.X, RawInputModifiers.Alt);
    Check("and Alt+X again gives back its code", editor.Document.GetText() == "¥ U+2192", editor.Document.GetText());
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("each is one undo step", editor.Document.GetText() == "¥ →", editor.Document.GetText());

    // More Symbols: search, Enter, and the dialog stays for the next.
    ClickItem(window.FindControl<MenuItem>("MenuSymbol")!.ItemsSource!.OfType<MenuItem>().Last());
    var symbols = window.OwnedWindows.OfType<SymbolWindow>().FirstOrDefault();
    Check("More Symbols opens the picker at the last symbol used, its block chosen",
          symbols?.FindControl<SymbolGrid>("SymbolsGrid")?.SelectedCharacter == 0xA5 &&
          symbols.FindControl<ComboBox>("BlockBox")?.SelectedItem as string == "Latin-1 Supplement",
          $"{symbols?.FindControl<SymbolGrid>("SymbolsGrid")?.SelectedCharacter:X} in {symbols?.FindControl<ComboBox>("BlockBox")?.SelectedItem}");
    if (symbols != null)
    {
        var grid = symbols.FindControl<SymbolGrid>("SymbolsGrid")!;
        symbols.Activate();
        symbols.FindControl<TextBox>("SearchBox")!.Focus();
        symbols.KeyTextInput("em dash");
        Pump();
        Check("typing a name finds it first, named below with its code", grid.SelectedCharacter == 0x2014 &&
              symbols.FindControl<TextBlock>("NameText")?.Text == "Em Dash" && symbols.FindControl<TextBlock>("CodeText")?.Text?.StartsWith("U+2014 · General Punctuation") == true,
              $"{grid.SelectedCharacter:X} {symbols.FindControl<TextBlock>("NameText")?.Text} / {symbols.FindControl<TextBlock>("CodeText")?.Text}");
        Shot(symbols, "dialog-symbol");
        symbols.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        symbols.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Pump();
        Check("Enter inserts it, the dialog stays open, and it is first among the recent",
              editor.Document.GetText() == "¥ →—" && symbols.IsVisible && symbols.FindControl<SymbolGrid>("RecentGrid")?.Characters.FirstOrDefault() == 0x2014,
              editor.Document.GetText());

        // A Wingdings character, inserted in Wingdings.
        var fonts = (IReadOnlyList<string>)symbols.FindControl<ComboBox>("FontBox")!.ItemsSource!;
        symbols.FindControl<ComboBox>("FontBox")!.SelectedIndex = fonts.ToList().IndexOf("Wingdings");
        symbols.GoTo(0xF04A);
        Pump();
        symbols.FindControl<Button>("InsertButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        var last = editor.Document.Paragraphs[0].Runs[^1];
        Check("a symbol from another font is inserted in that font, and not kept among the recent (it is that font's only)",
              last.Text == "\uF04A" && last.Format.FontFamily == "Wingdings" && symbols.FindControl<SymbolGrid>("RecentGrid")?.Characters.FirstOrDefault() == 0x2014,
              $"'{last.Text}' in {last.Format.FontFamily}");
        Shot(symbols, "dialog-symbol-wingdings");
        symbols.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);   // closed on the press: no window for the release
        Pump();
        Check("Esc closes it", !symbols.IsVisible);
    }

    // On the text screen: code page 437.
    View(EditorViewMode.Text);
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    ClickItem(window.FindControl<MenuItem>("MenuSymbol")!.ItemsSource!.OfType<MenuItem>().Last());
    var dosBox = Top();
    Check("on the text screen it is a box of the 256 DOS characters", dosBox?.Title == "Symbol" &&
          dosBox.Controls.OfType<SharpWriter.TextMode.TextCharGrid>().Count() == 1, dosBox?.Title ?? "none");
    Press(PhysicalKey.ArrowDown);       // 10 (►) to 20, then right to 21 (!) and on to 01... from 10: down is 20
    Press(PhysicalKey.ArrowUp);
    Press(PhysicalKey.ArrowRight);      // 11: ◄
    Shot(window, "symbol-text");
    Press(PhysicalKey.Enter);
    Check("arrows and Enter insert one", editor.Document.GetText().EndsWith("◄"), editor.Document.GetText());
    ClickItem(window.FindControl<MenuItem>("MenuSymbol")!.ItemsSource!.OfType<MenuItem>().Last());
    Type("c");                          // the code field's access key
    Type("263A");
    Press(PhysicalKey.Enter);
    Check("or a code typed in its field", editor.Document.GetText().EndsWith("◄☺"), editor.Document.GetText());
    View(EditorViewMode.Draft);

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("AutoCorrect (19)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    editor.Focus();
    Pump();
    var acPrefs = Field<Preferences>("_prefs");
    var status = window.FindControl<TextBlock>("StatusText")!;
    var autoItem = window.FindControl<MenuItem>("MenuAutoCorrect")!;
    void Keys(string text) { foreach (var c in text) { window.KeyTextInput(c.ToString()); Pump(); } }
    string Text() => editor.Document.GetText();

    Check("AutoCorrect is on to begin with, and Tools > AutoCorrect is ticked",
          editor.AutoCorrectOptions.Enabled && autoItem.Header?.ToString() == "✓ _AutoCorrect", autoItem.Header?.ToString() ?? "");
    Keys("teh ");
    Check("typed key by key, a slip at a sentence's start is put right and capitalised; the status bar says so",
          Text() == "The " && status.Text?.StartsWith("AutoCorrect: teh → The") == true && editor.CaretIndex == 4, $"'{Text()}' / {status.Text}");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z straight after gives back exactly what was typed", Text() == "teh ", Text());
    Keys("\"quoted\" -- and (c) 1/2... ");
    Check("quotes curl, a spaced hyphen is an en dash, the list's symbols and a fraction come in",
          Text() == "teh “quoted” – and © ½… ", Text());

    // A list begun by typing.
    Press(PhysicalKey.Enter);
    Keys("1. ");
    var item = editor.Document.Paragraphs[^1];
    Check("1. and a space at a paragraph's start make it a numbered list item, the marker gone",
          item.Format.List == ListKind.Number && item.Length == 0, $"{item.Format.List}, '{item.Text}'");
    Keys("first");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    item = editor.Document.Paragraphs[^1];
    Check("undoing the list gives back the 1. as typed, a plain paragraph", item.Format.List == ListKind.None && item.Text == "1. ", $"{item.Format.List}, '{item.Text}'");

    // Off and on again.
    autoItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    Keys("teh ");
    Check("Tools > AutoCorrect turns it off: no tick, nothing corrected", !editor.AutoCorrectOptions.Enabled && autoItem.Header?.ToString() == "  _AutoCorrect" &&
          Text().EndsWith("1. teh "), Text());
    autoItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("and on again", editor.AutoCorrectOptions.Enabled && acPrefs.AutoCorrect.Enabled);

    // The acOptions: quotes off, an entry of one's own.
    var toolsItems = ((MenuItem)autoItem.Parent!).Items.OfType<MenuItem>().ToList();
    toolsItems.First(m => m.Header?.ToString() == "AutoCorrect _Options...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var acOptions = window.OwnedWindows.OfType<AutoCorrectWindow>().FirstOrDefault();
    Check("AutoCorrect Options opens with every kind ticked and the starting list", acOptions != null &&
          acOptions.FindControl<CheckBox>("QuotesBox")!.IsChecked == true &&
          acOptions.FindControl<ListBox>("EntriesList")!.ItemCount == AutoCorrect.DefaultEntries.Count);
    if (acOptions != null)
    {
        acOptions.FindControl<CheckBox>("QuotesBox")!.IsChecked = false;
        acOptions.FindControl<TextBox>("FromBox")!.Text = "sw";
        acOptions.FindControl<TextBox>("ToBox")!.Text = "#Writer";
        acOptions.FindControl<Button>("AddButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Shot(acOptions, "dialog-autocorrect");
        typeof(AutoCorrectWindow).GetMethod("OnOk", Priv)!.Invoke(acOptions, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    Keys(" \"sw\" ");
    Check("OK: quotes stay straight, and the new entry is used", Text().EndsWith(" \"#Writer\" "), Text());

    // Kept in the settings file, the list with it.
    acPrefs.Save();
    var reread = Preferences.Load();
    Check("saved and read back: the switches and the list", !reread.AutoCorrect.SmartQuotes && reread.AutoCorrect.Enabled &&
          reread.AutoCorrect.Entries.Any(e => e.From == "sw" && e.To == "#Writer") && reread.AutoCorrect.Entries.Count == AutoCorrect.DefaultEntries.Count + 1,
          $"{reread.AutoCorrect.Entries.Count} entries, quotes {reread.AutoCorrect.SmartQuotes}");

    // On the text screen: the acOptions as a acBox.
    View(EditorViewMode.Text);
    toolsItems.First(m => m.Header?.ToString() == "AutoCorrect _Options...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var acBox = Top();
    Check("on the text screen AutoCorrect Options is a acBox, quotes unticked, the list in it", acBox?.Title == "AutoCorrect Options" &&
          acBox.Controls.OfType<SharpWriter.TextMode.TextCheck>().Count() == 9 &&
          acBox.Controls.OfType<SharpWriter.TextMode.TextList>().Single().Items.Count == AutoCorrect.DefaultEntries.Count + 1, acBox?.Title ?? "none");
    Shot(window, "autocorrect-text");
    Type("t");                         // its access key: Correct as you type, off
    Press(PhysicalKey.Enter);
    Check("its first acBox turns all of it off, and OK keeps that", !acPrefs.AutoCorrect.Enabled && autoItem.Header?.ToString() == "  _AutoCorrect");
    View(EditorViewMode.Draft);

    // Back as it began, for what follows.
    acPrefs.AutoCorrect = AutoCorrectOptions.Default;
    typeof(MainWindow).GetMethod("ApplyAutoCorrect", Priv)!.Invoke(window, null);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Document properties (20)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    editor.InsertText("A document with properties.");
    window.CurrentTab.Modified = false;
    Pump();
    var fileMenu = window.FindControl<MenuItem>("MenuRecentFiles")!.Parent as MenuItem;
    var propertiesItem = fileMenu!.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Propert_ies...");
    propertiesItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var dialog = window.OwnedWindows.OfType<PropertiesWindow>().FirstOrDefault();
    Check("File > Properties opens, empty, saying the document is not saved yet",
          dialog?.FindControl<TextBox>("TitleBox")?.Text == "" && dialog.FindControl<TextBlock>("DatesText")?.Text?.StartsWith("Not saved yet") == true,
          dialog?.FindControl<TextBlock>("DatesText")?.Text ?? "no dialog");
    if (dialog != null)
    {
        dialog.FindControl<TextBox>("TitleBox")!.Text = "The Garden";
        dialog.FindControl<TextBox>("KeywordsBox")!.Text = "roses, soil";
        Shot(dialog, "dialog-properties");
        typeof(PropertiesWindow).GetMethod("OnOk", Priv)!.Invoke(dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("OK sets them, and the document has a change to save", editor.Document.Properties.Title == "The Garden" &&
          editor.Document.Properties.Keywords == "roses, soil" && window.CurrentTab.Modified);

    // Saving says when, and names the author.
    var path = Path.Combine(Path.GetTempPath(), $"sharpwriter-props-{Environment.ProcessId}.swdoc");
    window.CurrentTab.FilePath = path;
    typeof(MainWindow).GetMethod("SaveAsync", Priv, System.Type.EmptyTypes)!.Invoke(window, null);
    for (var k = 0; k < 50 && !File.Exists(path); k++) { Thread.Sleep(20); Pump(); }
    Pump();
    var saved = editor.Document.Properties;
    Check("a save records when, by whom, and names the author", saved.Created != null && saved.Modified != null &&
          saved.Author == window.CurrentEditor.Author && saved.LastModifiedBy == window.CurrentEditor.Author,
          $"{saved.Author} / {saved.Created} / {saved.LastModifiedBy}");
    Check("and the file keeps them", File.Exists(path) && DocumentFile.Load(path).Properties == saved);

    // On the text screen: a box.
    View(EditorViewMode.Text);
    propertiesItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var propsBox = Top();
    Check("on the text screen it is a box with the five fields, the title in it", propsBox?.Title == "Properties" &&
          propsBox.Controls.OfType<SharpWriter.TextMode.TextField>().Count() == 5 &&
          propsBox.Controls.OfType<SharpWriter.TextMode.TextField>().First().Text == "The Garden", propsBox?.Title ?? "none");
    Shot(window, "properties-text");
    Press(PhysicalKey.Escape);
    View(EditorViewMode.Draft);

    File.Delete(path);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Templates (21)");
// =========================================================================
{
    var fileItems = (window.FindControl<MenuItem>("MenuRecentFiles")!.Parent as MenuItem)!.Items.OfType<MenuItem>().ToList();
    MenuItem FileItem(string header) => fileItems.First(m => m.Header?.ToString() == header);
    void Raise(MenuItem item) { item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }
    T? Owned<T>() where T : Window { Pump(); return window.OwnedWindows.OfType<T>().LastOrDefault(); }
    void CallHandler(object target, string method) =>
        target.GetType().GetMethod(method, Priv)!.Invoke(target, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    var tabsBefore = window.Tabs.Count;

    Raise(FileItem("Ne_w from Template..."));
    var gallery = Owned<TemplatesWindow>();
    var templateList = gallery?.FindControl<ListBox>("TemplateList");
    Check("File > New from Template: #Writer's templates, a heading for yours, the first selected with its page and what it is for",
          templateList?.ItemCount == Templates.BuiltIn.Count + 3 && gallery!.Selected?.Name == "Blank Document" &&
          gallery.FindControl<Image>("Preview")?.Source != null && gallery.FindControl<TextBlock>("DescriptionText")?.Text?.Length > 0,
          $"{templateList?.ItemCount} rows, selected {gallery?.Selected?.Name}");
    if (gallery != null)
    {
        templateList!.SelectedIndex = 2;   // Letter
        Pump();
        Shot(gallery, "dialog-templates");
        CallHandler(gallery, "OnCreate");
        Pump();
    }
    Check("Create: a new, untitled document from it in a tab of its own, its first placeholder selected",
          window.Tabs.Count == tabsBefore + 1 && window.CurrentTab.FilePath == null &&
          editor.Document.GetText().StartsWith("[Your name]") && editor.Selection == (0, 11) &&
          editor.Document.Styles.Get("Normal").Character.FontFamily == "Georgia",
          $"tabs {window.Tabs.Count}, selection {editor.Selection}, '{editor.Document.GetText()[..Math.Min(20, editor.Document.GetText().Length)]}'");
    Type("Ada Lovelace");
    Check("typing goes over the placeholder", editor.Document.GetText().StartsWith("Ada Lovelace\n"));

    // Saved as a template of one's own.
    Raise(FileItem("Save as Te_mplate..."));
    var nameDialog = Owned<NameWindow>();
    if (nameDialog != null)
    {
        nameDialog.FindControl<TextBox>("NameBox")!.Text = "My Letter";
        CallHandler(nameDialog, "OnOk");
        Pump();
    }
    var saved = Path.Combine(AppPaths.Templates, "My Letter.swdot");
    Check("Save as Template asks its name and keeps it among the user's templates", File.Exists(saved), saved);

    // In the gallery under Yours; deleted, after asking.
    Raise(FileItem("Ne_w from Template..."));
    gallery = Owned<TemplatesWindow>();
    templateList = gallery?.FindControl<ListBox>("TemplateList");
    var mineAt = Templates.BuiltIn.Count + 2;
    if (templateList != null) { templateList.SelectedIndex = mineAt; Pump(); }
    Check("the gallery has it under Yours, its page drawn, Delete available", gallery?.Selected?.Name == "My Letter" &&
          gallery.FindControl<Button>("DeleteButton")!.IsEnabled && gallery.FindControl<Image>("Preview")?.Source != null,
          gallery?.Selected?.Name ?? "none");
    if (gallery != null)
    {
        CallHandler(gallery, "OnDelete");
        Pump();
        var ask = Owned<MessageBox>();
        Check("Delete asks first", ask != null && File.Exists(saved));
        ask?.FindControl<StackPanel>("ButtonPanel")!.Children.OfType<Button>().First(b => b.Content as string == "Delete")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Check("and deletes it, then shows the gallery again", !File.Exists(saved) && Owned<TemplatesWindow>() is { } again && again != gallery);
        Owned<TemplatesWindow>()?.Close();
        Pump();
    }

    // A template file opened starts a new document from it.
    var swdot = Path.Combine(Path.GetTempPath(), $"sharpwriter-template-{Environment.ProcessId}.swdot");
    var templateDocument = TextDocument.FromText("Dear [name], thank you.");
    templateDocument.Properties = new DocumentProperties { Title = "Thanks", Author = "Someone", Created = DateTime.Now };
    File.WriteAllText(swdot, DocumentFile.Serialize(templateDocument));
    var opened = (Task<bool>)typeof(MainWindow).GetMethod("OpenPathAsync", Priv)!.Invoke(window, new object?[] { swdot })!;
    for (var k = 0; k < 50 && !opened.IsCompleted; k++) { Thread.Sleep(20); Pump(); }
    Pump();
    Check("opening a .swdot starts an untitled document from it, without its author or dates, its placeholder selected",
          window.CurrentTab.FilePath == null && editor.Document.GetText() == "Dear [name], thank you." && editor.Selection == (5, 6) &&
          editor.Document.Properties == new DocumentProperties { Title = "Thanks" },
          $"{window.CurrentTab.FilePath} / {editor.Selection} / {editor.Document.Properties}");
    File.Delete(swdot);

    // On the text screen: a list and what each is for.
    View(EditorViewMode.Text);
    Raise(FileItem("Ne_w from Template..."));
    var textGallery = Top();
    Check("on the text screen the gallery is a box listing them", textGallery?.Title == "New from Template" &&
          textGallery.Controls.OfType<SharpWriter.TextMode.TextList>().Single().Items.Count == Templates.BuiltIn.Count, textGallery?.Title ?? "none");
    Press(PhysicalKey.ArrowDown);
    Press(PhysicalKey.ArrowDown);
    Press(PhysicalKey.ArrowDown);       // Report
    Shot(window, "templates-text");
    Press(PhysicalKey.Enter);
    Check("arrows and Enter make one", editor.Document.Paragraphs.SelectMany(p => p.Runs).Any(r => r.Toc != null), editor.Document.GetText()[..Math.Min(30, editor.Document.GetText().Length)]);
    View(EditorViewMode.Draft);

    while (window.Tabs.Count > tabsBefore)
    {
        window.CurrentTab.Modified = false;
        window.Execute(AppCommand.CloseDocument);
        Pump();
    }
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Mail merge (22)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    var tabsBefore = window.Tabs.Count - 1;
    editor.InsertText("Dear ");
    Pump();
    var csv = Path.Combine(Path.GetTempPath(), $"sharpwriter-people-{Environment.ProcessId}.csv");
    File.WriteAllText(csv, "FirstName,Town,Amount\nAda,London,£40\nAlan,\"Milton Keynes, Bucks\",£25\n");
    var mergeItem = (window.FindControl<MenuItem>("MenuAutoCorrect")!.Parent as MenuItem)!.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Mail _Merge...");
    void CallOn(object target, string method) =>
        target.GetType().GetMethod(method, Priv)!.Invoke(target, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    MailMergeWindow? OpenMerge() { mergeItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Pump(); return window.OwnedWindows.OfType<MailMergeWindow>().LastOrDefault(); }

    var dialog = OpenMerge();
    Check("Tools > Mail Merge with no list says to choose one; nothing to merge yet",
          dialog?.FindControl<TextBlock>("SourceText")?.Text?.StartsWith("No list") == true && dialog.FindControl<Button>("MergeButton")!.IsEnabled == false,
          dialog?.FindControl<TextBlock>("SourceText")?.Text ?? "no dialog");
    dialog?.Close();
    Pump();

    // The list attached (a file picker cannot be driven headless; this is what choosing one does).
    typeof(MainWindow).GetMethod("AttachRecipients", Priv)!.Invoke(window, new object?[] { csv });
    Pump();
    Check("choosing a list makes it a mail merge: its columns are the fields, and the document has a change to save",
          editor.Document.MailMerge?.Fields.SequenceEqual(new[] { "FirstName", "Town", "Amount" }) == true && window.CurrentTab.Modified);

    dialog = OpenMerge();
    if (dialog != null)
    {
        Check("the dialog names the list, counts the recipients and lists the fields", dialog.FindControl<TextBlock>("SourceText")?.Text == Path.GetFileName(csv) &&
              dialog.FindControl<TextBlock>("SummaryText")?.Text == "2 recipients. Columns: FirstName, Town, Amount." &&
              dialog.FindControl<ListBox>("FieldsList")?.ItemCount == 3, dialog.FindControl<TextBlock>("SummaryText")?.Text ?? "");
        CallOn(dialog, "OnInsert");     // FirstName, selected first
        Pump();
        Check("Insert puts the field in at the caret, and the dialog stays, saying what a merge will make",
              editor.Document.GetText() == "Dear «FirstName»" && dialog.IsVisible && dialog.FindControl<TextBlock>("MissingText")?.Text == "2 copies, one for each recipient.",
              $"{editor.Document.GetText()} / {dialog.FindControl<TextBlock>("MissingText")?.Text}");
        Check("the preview is the first recipient's page", dialog.FindControl<TextBlock>("RecordText")?.Text == "Recipient 1 of 2" &&
              dialog.FindControl<Image>("Preview")?.Source != null);
        CallOn(dialog, "OnNext");
        Pump();
        Check("► goes to the next", dialog.FindControl<TextBlock>("RecordText")?.Text == "Recipient 2 of 2" && !dialog.FindControl<Button>("NextButton")!.IsEnabled);
        Shot(dialog, "dialog-mail-merge");
        dialog.Close();
        Pump();
    }

    // Merged into a new document.
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    Type(", from «Town».");
    dialog = OpenMerge();
    if (dialog != null) { CallOn(dialog, "OnMergeToDocument"); Pump(); }
    var merged = editor.Document;
    var alan = merged.Paragraphs.ToList().FindIndex(p => p.Text.StartsWith("Dear Alan"));
    Check("Merge to New Document: an untitled document, a copy each, the second from a new page",
          window.CurrentTab.FilePath == null && merged.GetText().Contains("Dear Ada, from London.") &&
          merged.GetText().Contains("Dear Alan, from Milton Keynes, Bucks.") && alan > 0 && merged.Paragraphs[alan].Format.BreakBefore == BreakKind.Page &&
          merged.MailMerge == null, merged.GetText());
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();

    // Each PDF's name.
    var names = ((IEnumerable<string>)typeof(MainWindow).GetMethod("MergeFileNames", BindingFlags.NonPublic | BindingFlags.Static)!
        .Invoke(null, new object?[] { MailMerge.ReadCsv("Name\nAda\nAda\nZo/e\n"), "C:\\out", "Letter", "Name" })!).Select(Path.GetFileName).ToList();
    Check("PDFs are named by a field, kept apart when two would share a name", names.SequenceEqual(new[] { "Letter - Ada.pdf", "Letter - Ada (2).pdf", "Letter - Zo-e.pdf" }),
          string.Join(" | ", names));

    // The text screen: lists, and the selected recipient's copy as text.
    View(EditorViewMode.Text);
    mergeItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var box = Top();
    Check("on the text screen it is a box: the fields and the recipients as lists", box?.Title == "Mail Merge" &&
          box.Controls.OfType<SharpWriter.TextMode.TextList>().Count() == 2, box?.Title ?? "none");
    Type("p");                               // Recipients
    Press(PhysicalKey.ArrowDown);
    Check("the copy beside them follows the recipient", box?.Controls.OfType<SharpWriter.TextMode.TextLabel>().Any(l => l.Text.StartsWith("Dear Alan, from")) == true);
    Shot(window, "mail-merge-text");
    Press(PhysicalKey.Escape);
    View(EditorViewMode.Draft);

    // Detached: the fields are text again.
    dialog = OpenMerge();
    if (dialog != null) { CallOn(dialog, "OnDetach"); Pump(); }
    window.OwnedWindows.OfType<MailMergeWindow>().LastOrDefault()?.Close();
    Pump();
    Check("Detach: no longer a mail merge, the «fields» left as text", editor.Document.MailMerge == null && editor.Document.GetText().Contains("«FirstName»"));

    File.Delete(csv);
    while (window.Tabs.Count > tabsBefore) { window.CurrentTab.Modified = false; window.Execute(AppCommand.CloseDocument); Pump(); }
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Markdown (23)");
// =========================================================================
{
    var tabsBefore = window.Tabs.Count;
    var repo = AppContext.BaseDirectory;
    while (!File.Exists(Path.Combine(repo, "SharpWriter", "SharpWriter.csproj"))) repo = Path.GetDirectoryName(repo.TrimEnd(Path.DirectorySeparatorChar))!;
    var readme = Path.Combine(repo, "README.md");
    var opening = (Task<bool>)typeof(MainWindow).GetMethod("OpenPathAsync", Priv)!.Invoke(window, new object?[] { readme })!;
    for (var k = 0; k < 100 && !opening.IsCompleted; k++) { Thread.Sleep(20); Pump(); }
    Pump();
    var doc = editor.Document;
    Check("File > Open reads the project's README.md: its title, headings, lists and code",
          window.CurrentTab.FilePath == readme && doc.Paragraphs[0].Format.StyleName == "Title" &&
          doc.Paragraphs.Any(p => p.Format.StyleName == "Heading 1" && p.Text == "Features") &&
          doc.Paragraphs.Count(p => p.Format.IsList) > 20 &&
          doc.Paragraphs.Any(p => p.Runs.Any(r => r.Format.FontFamily == MarkdownWriter.CodeFont)),
          $"{doc.Paragraphs[0].Format.StyleName}: {doc.Paragraphs[0].Text}");
    View(EditorViewMode.Page);
    Shot(window, "markdown-readme");
    View(EditorViewMode.Draft);

    // Saved as Markdown: asked once whether to keep it, then written, pictures and all.
    var saved = Path.Combine(Path.GetTempPath(), $"sharpwriter-md-{Environment.ProcessId}.md");
    window.CurrentTab.FilePath = saved;
    window.CurrentTab.FormatConfirmed = false;
    var saving = (Task<bool>)typeof(MainWindow).GetMethod("SaveAsync", Priv, System.Type.EmptyTypes)!.Invoke(window, null)!;
    Pump();
    var keep = window.OwnedWindows.OfType<MessageBox>().LastOrDefault();
    Check("saving to .md asks first, saying what Markdown cannot keep", keep?.FindControl<TextBlock>("DetailText")?.Text?.StartsWith("Markdown keeps headings") == true,
          keep?.FindControl<TextBlock>("DetailText")?.Text ?? "no prompt");
    keep?.FindControl<StackPanel>("ButtonPanel")!.Children.OfType<Button>().First(b => b.Content as string == "Keep Markdown")
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    for (var k = 0; k < 100 && !saving.IsCompleted; k++) { Thread.Sleep(20); Pump(); }
    Pump();
    var reread = File.Exists(saved) ? SharpWriter.Import.MarkdownImporter.Read(File.ReadAllText(saved)) : null;
    Check("Keep Markdown writes it, and it reads back to the same text", reread?.GetText() == doc.GetText() && !window.CurrentTab.Modified);
    File.Delete(saved);

    var exportItem = (window.FindControl<MenuItem>("MenuRecentFiles")!.Parent as MenuItem)!.Items.OfType<MenuItem>().Any(m => m.Header?.ToString() == "Export as Mar_kdown...");
    Check("File > Export as Markdown is there", exportItem);

    while (window.Tabs.Count > tabsBefore) { window.CurrentTab.Modified = false; window.Execute(AppCommand.CloseDocument); Pump(); }
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("The user manual");
// =========================================================================

// Help > User Manual opens the PDF beside the program, in the system's viewer
// (here a stand-in, so no viewer starts).
{
    string? asked = null;
    window.OpenExternally = path => { asked = path; return Task.FromResult(true); };
    var helpMenu = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Help");
    var manualItem = helpMenu.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header?.ToString() == "_User Manual");
    Check("Help has User Manual", manualItem != null);
    manualItem?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    PumpUntil(() => asked != null);
    Check("which opens the manual's PDF, found beside the program",
          asked != null && Path.GetFileName(asked) == MainWindow.UserManualFile && File.Exists(asked) &&
          Path.GetDirectoryName(asked) == AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),
          asked ?? "nothing opened");
    window.OpenExternally = null;
}

// =========================================================================
Console.WriteLine("LaTeX files");
// =========================================================================

// A .tex opened as the window opens any file, its picture found beside it.
{
    var texDir = Path.Combine(sandbox, "latex");
    Directory.CreateDirectory(texDir);
    using (var bitmap = new SkiaSharp.SKBitmap(40, 20))
    {
        using (var canvas = new SkiaSharp.SKCanvas(bitmap)) canvas.Clear(SkiaSharp.SKColors.Orange);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(texDir, "dot.png"), data.ToArray());
    }
    var texPath = Path.Combine(texDir, "paper.tex");
    File.WriteAllText(texPath, @"\documentclass{article}
\title{A Small Paper}
\begin{document}
\maketitle
\section*{Result}
It holds that $a^2 + b^2 = c^2$, and \includegraphics[width=1in]{dot} shows it.
\[ \int_0^1 x\,dx = \tfrac{1}{2} \]
\end{document}
");
    var opened = (Task<bool>)typeof(MainWindow).GetMethod("OpenPathAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
        .Invoke(window, new object?[] { texPath })!;
    while (!opened.IsCompleted) Pump();
    var doc = editor.Document;
    Check("a .tex opens as a document: its title, heading, equations and picture",
          opened.Result && doc.Paragraphs[0].Format.StyleName == "Title" && doc.Paragraphs[0].Text == "A Small Paper" &&
          doc.Paragraphs.Any(p => p.Format.StyleName == "Heading 1" && p.Text == "Result") &&
          doc.Equations().Count() == 2 && doc.Images().Single().Image.Width == 72,
          $"{doc.Paragraphs.Count} paragraphs, {doc.Equations().Count()} equations, {doc.Images().Count()} pictures");
    View(EditorViewMode.Page);
    Shot(window, "latex-opened");
    View(EditorViewMode.Draft);
}

// =========================================================================
Console.WriteLine("Printing options, to Microsoft Print to PDF");
// =========================================================================

// Only ever to a file, through Windows' own PDF printer: never a real one.
// The PDFs are kept beside the screenshots to be looked at.
const string PdfPrinter = "Microsoft Print to PDF";
if (OperatingSystem.IsWindows() && DocumentPrinter.InstalledPrinters().Contains(PdfPrinter))
{
    // Four pages, each a big red number, so a sheet shows which pages it holds and in what colour.
    var red = new CharacterFormat { FontSize = 120, Foreground = "#D01010", Bold = true };
    var printed = new TextDocument(Enumerable.Range(1, 4).Select(n =>
        new Paragraph($"Page {n}", red, new ParagraphFormat { BreakBefore = n == 1 ? BreakKind.None : BreakKind.Page })).ToList());

    int PdfPages(string path)
    {
        // Each page of a PDF is one "/Type /Page" object; "/Type /Pages" is the tree.
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
        return System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page(?!s)").Count;
    }

    string PrintTo(string name, PrintJob job)
    {
        var path = Path.Combine(shots, $"print-{name}.pdf");
        if (File.Exists(path)) File.Delete(path);
        DocumentPrinter.Print(printed, job with { PrinterName = PdfPrinter, OutputFile = path });

        // The spooler writes the file after Print returns.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (waited.ElapsedMilliseconds < 30000)
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > 0)
                {
                    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                    break;
                }
            }
            catch (IOException) { /* still being written */ }
            Thread.Sleep(100);
        }
        return path;
    }

    var all = PrintTo("all", new PrintJob());
    Check("every page prints, one to a sheet", File.Exists(all) && PdfPages(all) == 4, File.Exists(all) ? $"{PdfPages(all)} sheets" : "no file");

    var even = PrintTo("even", new PrintJob { PageSet = PrintPageSet.Even });
    Check("even pages only: 2 sheets", File.Exists(even) && PdfPages(even) == 2, File.Exists(even) ? $"{PdfPages(even)} sheets" : "no file");

    var twoUp = PrintTo("two-up", new PrintJob { PagesPerSheet = 2 });
    Check("two to a sheet: 2 sheets", File.Exists(twoUp) && PdfPages(twoUp) == 2, File.Exists(twoUp) ? $"{PdfPages(twoUp)} sheets" : "no file");

    var fourUp = PrintTo("four-up-grey", new PrintJob { PagesPerSheet = 4, Greyscale = true });
    Check("four to a sheet, in greyscale: 1 sheet", File.Exists(fourUp) && PdfPages(fourUp) == 1, File.Exists(fourUp) ? $"{PdfPages(fourUp)} sheets" : "no file");

    var half = PrintTo("half", new PrintJob { FromPage = 3, ToPage = 3, Scale = PrintScale.Custom, ScalePercent = 50 });
    Check("page 3 alone, at 50%: 1 sheet", File.Exists(half) && PdfPages(half) == 1, File.Exists(half) ? $"{PdfPages(half)} sheets" : "no file");

    var fit = PrintTo("fit", new PrintJob { FromPage = 1, ToPage = 1, Scale = PrintScale.FitToPrintableArea });
    Check("fit to the printable area: 1 sheet", File.Exists(fit) && PdfPages(fit) == 1, File.Exists(fit) ? $"{PdfPages(fit)} sheets" : "no file");

    // Vectors: the PDF printer's file has fonts and no pictures; asked for an image, the other way round.
    (int Fonts, int Images) Inside(string path)
    {
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
        return (System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Font\b").Count,
                System.Text.RegularExpressions.Regex.Matches(text, @"/Subtype\s*/Image\b").Count);
    }
    var printedSheets = new[] { all, even, twoUp, fourUp, half, fit };
    Check("each went as vectors: text as text (fonts in the PDF), no pictures",
          printedSheets.All(p => File.Exists(p) && Inside(p).Fonts > 0 && Inside(p).Images == 0),
          string.Join(" ", printedSheets.Select(p => File.Exists(p) ? $"{Path.GetFileNameWithoutExtension(p)}:{Inside(p)}" : "missing")));
    var image = PrintTo("as-image", new PrintJob { FromPage = 1, ToPage = 2, AsImage = true });
    Check("asked to print as an image, it does: pictures, no fonts, 2 sheets",
          File.Exists(image) && PdfPages(image) == 2 && Inside(image) is { Images: > 0, Fonts: 0 }, File.Exists(image) ? Inside(image).ToString() : "no file");

    // A real document: the Report template, its contents' dot leaders drawn as dots, which XPS keeps.
    var reportPath = Path.Combine(shots, "print-report.pdf");
    if (File.Exists(reportPath)) File.Delete(reportPath);
    DocumentPrinter.Print(Templates.BuiltIn.First(t => t.Name == "Report").Make(PageSetup.Default, CharacterFormat.Default),
                          new PrintJob { PrinterName = PdfPrinter, OutputFile = reportPath });
    for (var k = 0; k < 300 && !(File.Exists(reportPath) && new FileInfo(reportPath).Length > 0); k++) Thread.Sleep(100);
    Thread.Sleep(500);
    Check("the Report template prints as vectors, in its own fonts", File.Exists(reportPath) && Inside(reportPath) is { Fonts: >= 3, Images: 0 },
          File.Exists(reportPath) ? Inside(reportPath).ToString() : "no file");

    // A landscape section among portrait ones cannot share one print ticket: pictures, still every page.
    var mixed = new TextDocument(printed.Paragraphs.ToList());
    mixed.MapParagraphFormat(mixed.StartOfParagraph(1), 0, f => f with
    {
        SectionEnd = new SectionFormat { Setup = PageSetup.Default with { Orientation = PageOrientation.Landscape } },
    });
    var mixedPath = Path.Combine(shots, "print-mixed.pdf");
    if (File.Exists(mixedPath)) File.Delete(mixedPath);
    DocumentPrinter.Print(mixed, new PrintJob { PrinterName = PdfPrinter, OutputFile = mixedPath });
    for (var k = 0; k < 300 && !(File.Exists(mixedPath) && new FileInfo(mixedPath).Length > 0); k++) Thread.Sleep(100);
    Thread.Sleep(500);
    Check("pages that differ in orientation print as pictures, every one", File.Exists(mixedPath) && PdfPages(mixedPath) == 4 && Inside(mixedPath).Images > 0,
          File.Exists(mixedPath) ? $"{PdfPages(mixedPath)} sheets, {Inside(mixedPath)}" : "no file");

    var caps = DocumentPrinter.Capabilities(PdfPrinter);
    Check("the PDF printer reports itself one-sided and in colour", !caps.CanDuplex && caps.SupportsColor,
          $"duplex {caps.CanDuplex}, colour {caps.SupportsColor}");
    Console.WriteLine($"  (PDFs in {shots}; render with tools/pdf-to-png.ps1 to look)");
}
else
{
    Console.WriteLine("  (Microsoft Print to PDF is not installed here: skipped)");
}

// The text-screen Print dialog carries the layout options too.
var viewBeforePrint = editor.ViewMode;
View(EditorViewMode.Text);
Press(PhysicalKey.F5, RawInputModifiers.Shift);
var printBox = Top();
Check("the text-screen Print dialog offers both sides, colour, pages per sheet and scale",
      printBox?.Title == "Print" &&
      printBox.Controls.OfType<SharpWriter.TextMode.TextRadioGroup>().Count() == 6 &&
      printBox.Controls.OfType<SharpWriter.TextMode.TextCheck>().Count() == 2 &&   // collate, and as an image
      printBox.Controls.OfType<SharpWriter.TextMode.TextButton>().Any(b => b.Id == "properties"),
      $"{printBox?.Controls.OfType<SharpWriter.TextMode.TextRadioGroup>().Count()} groups");
Shot(window, "dialog-print-options");
Press(PhysicalKey.Escape);   // cancelled: never printed
Check("and Esc cancels it", Top() == null);
View(viewBeforePrint);

// =========================================================================
Console.WriteLine("Hyperlinks (26)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    editor.Focus();
    Pump();
    var status = window.FindControl<TextBlock>("StatusText")!;
    void Keys(string text) { foreach (var c in text) { window.KeyTextInput(c.ToString()); Pump(); } }
    string? LinkAt(int offset) => SharpWriter.Model.Hyperlinks.LinkOfCharacter(editor.Document, offset);
    Point TextAt(int offset)
    {
        editor.SetSelection(offset, offset);
        Pump();
        var rect = (Rect)typeof(DocumentEditor).GetMethod("CaretRect", Priv)!.Invoke(editor, null)!;
        return editor.TranslatePoint(new Point(rect.X + 3, rect.Y + rect.Height / 2), window)!.Value;
    }
    var opened = new List<string>();
    var openAddress = MainWindow.OpenAddress;
    MainWindow.OpenAddress = address => { opened.Add(address); return true; };   // never a real browser

    // Ctrl+K on a selected word: the dialog, its text the word's, then an address made whole.
    Keys("Read the guide");
    editor.SetSelection(9, 14);
    Press(PhysicalKey.K, RawInputModifiers.Control);
    var linkDialog = window.OwnedWindows.OfType<HyperlinkWindow>().FirstOrDefault();
    Check("Ctrl+K opens Insert Hyperlink, the selection as its text, OK waiting for an address",
          linkDialog?.Title == "Insert Hyperlink" && linkDialog.FindControl<TextBox>("DisplayBox")?.Text == "guide" &&
          linkDialog.FindControl<Button>("OkButton")?.IsEnabled == false && linkDialog.FindControl<Button>("RemoveButton")?.IsVisible == false,
          linkDialog?.Title ?? "no dialog");
    if (linkDialog != null)
    {
        linkDialog.FindControl<TextBox>("AddressBox")!.Text = "example.com/guide";
        Pump();
        Shot(linkDialog, "dialog-hyperlink");
        typeof(HyperlinkWindow).GetMethod("OnOk", Priv)!.Invoke(linkDialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("OK: the word links to the address made whole, the caret after it",
          LinkAt(9) == "https://example.com/guide" && LinkAt(13) == "https://example.com/guide" && LinkAt(8) == null && editor.CaretIndex == 14,
          $"{LinkAt(9)}, caret {editor.CaretIndex}");

    // Typing on at its end is not part of it.
    Keys(" now.");
    Check("typing after a link is not part of it", editor.Document.GetText() == "Read the guide now." && LinkAt(14) == null && LinkAt(13) != null);
    Shot(window, "hyperlink-page");

    // Pointing at it says where it goes; Ctrl+click follows it, a plain click does not.
    var onLink = TextAt(11);
    editor.SetSelection(0, 0);
    Pump();
    window.MouseMove(onLink, RawInputModifiers.None);
    Pump();
    Check("pointing at a link: the hand, and the status bar says where it goes",
          editor.Cursor != null && status.Text?.Contains("https://example.com/guide") == true, status.Text ?? "");
    window.MouseDown(onLink, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(onLink, MouseButton.Left, RawInputModifiers.None);
    Pump();
    Check("a plain click puts the caret in it, and follows nothing", opened.Count == 0 && editor.CaretIndex is > 9 and < 14, $"caret {editor.CaretIndex}");
    window.MouseDown(onLink, MouseButton.Left, RawInputModifiers.Control);
    window.MouseUp(onLink, MouseButton.Left, RawInputModifiers.Control);
    Pump();
    Check("Ctrl+click follows it", opened.SequenceEqual(new[] { "https://example.com/guide" }), string.Join(", ", opened));
    window.MouseMove(new Point(5, 5), RawInputModifiers.None);
    Pump();

    // The right-click menu on it.
    var offered = new List<string>();
    var handler = editor.ContextMenuHandler;
    editor.ContextMenuHandler = (items, _) => { offered.AddRange(items.OfType<MenuItem>().Select(i => i.Header?.ToString() ?? "")); return true; };
    window.MouseDown(onLink, MouseButton.Right, RawInputModifiers.None);
    window.MouseUp(onLink, MouseButton.Right, RawInputModifiers.None);
    Pump();
    editor.ContextMenuHandler = handler;
    Check("right-click on a link: Edit, Open, Copy and Remove Hyperlink, then the usual",
          offered.Take(4).SequenceEqual(new[] { "_Edit Hyperlink...", "_Open Hyperlink", "Copy Hyperlin_k", "_Remove Hyperlink" }) && offered.Contains("_Paste"),
          string.Join(" | ", offered));

    // Ctrl+K in it edits it; Ctrl+Z undoes the change.
    editor.SetSelection(11, 11);
    Press(PhysicalKey.K, RawInputModifiers.Control);
    linkDialog = window.OwnedWindows.OfType<HyperlinkWindow>().FirstOrDefault();
    Check("Ctrl+K in a link edits it: its text and address, and Remove Link",
          linkDialog?.Title == "Edit Hyperlink" && linkDialog.FindControl<TextBox>("DisplayBox")?.Text == "guide" &&
          linkDialog.FindControl<TextBox>("AddressBox")?.Text == "https://example.com/guide" && linkDialog.FindControl<Button>("RemoveButton")?.IsVisible == true);
    if (linkDialog != null)
    {
        linkDialog.FindControl<TextBox>("DisplayBox")!.Text = "user guide";
        linkDialog.FindControl<TextBox>("AddressBox")!.Text = "https://example.com/v2";
        typeof(HyperlinkWindow).GetMethod("OnOk", Priv)!.Invoke(linkDialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("its text and address both change", editor.Document.GetText() == "Read the user guide now." && LinkAt(9) == "https://example.com/v2" && LinkAt(18) == "https://example.com/v2",
          editor.Document.GetText());
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z gives the old link back", editor.Document.GetText() == "Read the guide now." && LinkAt(9) == "https://example.com/guide", editor.Document.GetText());

    // Remove Link leaves the text.
    editor.SetSelection(11, 11);
    Press(PhysicalKey.K, RawInputModifiers.Control);
    linkDialog = window.OwnedWindows.OfType<HyperlinkWindow>().FirstOrDefault();
    if (linkDialog != null) typeof(HyperlinkWindow).GetMethod("OnRemove", Priv)!.Invoke(linkDialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    Pump();
    Check("Remove Link takes the link off and leaves the text", editor.Document.GetText() == "Read the guide now." && LinkAt(9) == null);

    // A link that is not to a web page or an address is not followed, but said.
    editor.Document = new TextDocument(new[] { new Paragraph(new[] { new Run("run me", CharacterFormat.Default with { Link = "file:///C:/Windows/System32/calc.exe" }) }, ParagraphFormat.Default) });
    Pump();
    var onFile = TextAt(2);
    window.MouseDown(onFile, MouseButton.Left, RawInputModifiers.Control);
    window.MouseUp(onFile, MouseButton.Left, RawInputModifiers.Control);
    Pump();
    Check("Ctrl+click on a link to a file opens nothing, and says why", opened.Count == 1 && window.OwnedWindows.Any(), $"{opened.Count} opened");
    CloseDialogs();

    // AutoCorrect makes a typed address a link, as its own undo step.
    editor.Document = new TextDocument();
    editor.Focus();
    Pump();
    Keys("See www.example.com ");
    Check("AutoCorrect: an address typed and a space make it a link, and the status bar says so",
          LinkAt(4) == "https://www.example.com" && LinkAt(18) == "https://www.example.com" && LinkAt(19) == null &&
          status.Text?.StartsWith("AutoCorrect: a link to https://www.example.com") == true, $"{LinkAt(4)} / {status.Text}");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z straight after takes the link off, the text as typed", LinkAt(4) == null && editor.Document.GetText() == "See www.example.com ");

    // On the text screen: the dialog as a box.
    View(EditorViewMode.Text);
    editor.SetSelection(4, 19);
    Press(PhysicalKey.K, RawInputModifiers.Control);
    var linkBox = Top();
    Check("on the text screen Ctrl+K is a box with the text and the address",
          linkBox?.Title == "Insert Hyperlink" && linkBox.Controls.OfType<SharpWriter.TextMode.TextField>().Count() == 2, linkBox?.Title ?? "none");
    Shot(window, "hyperlink-text");
    Press(PhysicalKey.Escape);
    View(EditorViewMode.Draft);

    MainWindow.OpenAddress = openAddress;
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Links to places in the document (29)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    var styles = StyleSheet.CreateDefault();
    Paragraph Heading(string text) => new(new[] { new Run(text, styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1")));
    var filler = Enumerable.Range(1, 40).Select(i => new Paragraph($"Line {i} of the introduction.")).ToList();
    editor.Document = new TextDocument(new[] { Heading("Introduction"), new Paragraph("See the road.") }.Concat(filler).Append(Heading("Part 1: The Road")).Append(new Paragraph("Along it.")).ToList()) { Styles = styles };
    editor.Focus();
    Pump();
    var status = window.FindControl<TextBlock>("StatusText")!;

    // "the road" selected, Ctrl+K: the headings offered; the second chosen.
    var at = editor.Document.GetText().IndexOf("the road", StringComparison.Ordinal);
    editor.SetSelection(at, at + 8);
    Press(PhysicalKey.K, RawInputModifiers.Control);
    var dialog = window.OwnedWindows.OfType<HyperlinkWindow>().FirstOrDefault();
    var places = dialog?.FindControl<ComboBox>("PlaceBox");
    Check("the Hyperlink dialog offers the document's headings", places?.ItemsSource is IEnumerable<string> offered && offered.SequenceEqual(new[] { "Introduction", "Part 1: The Road" }));
    if (dialog != null && places != null)
    {
        places.SelectedIndex = 1;
        Pump();
        Check("choosing one makes the address the heading's", dialog.FindControl<TextBox>("AddressBox")?.Text == "#Part 1: The Road");
        Shot(dialog, "dialog-hyperlink-place");
        typeof(HyperlinkWindow).GetMethod("OnOk", Priv)!.Invoke(dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("OK links the words to it, and the status bar names the heading",
          SharpWriter.Model.Hyperlinks.LinkOfCharacter(editor.Document, at + 2) == "#Part 1: The Road" && status.Text == "Hyperlink to the heading “Part 1: The Road”",
          status.Text ?? "");

    // Ctrl+click goes there: the caret to the heading, and no browser.
    var opened = new List<string>();
    var openAddress = MainWindow.OpenAddress;
    MainWindow.OpenAddress = a => { opened.Add(a); return true; };
    editor.SetSelection(at + 2, at + 2);
    Pump();
    var rect = (Rect)typeof(DocumentEditor).GetMethod("CaretRect", Priv)!.Invoke(editor, null)!;
    var point = editor.TranslatePoint(new Point(rect.X + 3, rect.Y + rect.Height / 2), window)!.Value;
    window.MouseMove(point, RawInputModifiers.None);
    Pump();
    Check("pointing at it says which heading it goes to", status.Text?.Contains("The heading “Part 1: The Road”, in this document") == true, status.Text ?? "");
    window.MouseDown(point, MouseButton.Left, RawInputModifiers.Control);
    window.MouseUp(point, MouseButton.Left, RawInputModifiers.Control);
    Pump();
    var heading = editor.Document.StartOfParagraph(editor.Document.Paragraphs.Count - 2);
    Check("Ctrl+click goes to the heading, opening nothing", editor.CaretIndex == heading && opened.Count == 0, $"caret {editor.CaretIndex}, heading at {heading}");
    MainWindow.OpenAddress = openAddress;

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Cross-references (30)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    var styles = StyleSheet.CreateDefault();
    Paragraph Heading(string text) => new(new[] { new Run(text, styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1")));
    var filler = Enumerable.Range(1, 60).Select(i => new Paragraph($"Line {i} of the introduction.")).ToList();
    editor.Document = new TextDocument(new[] { Heading("Introduction"), new Paragraph("See page .") }.Concat(filler).Append(Heading("Part 1: The Road")).Append(new Paragraph("Along it.")).ToList()) { Styles = styles };
    editor.Focus();
    View(EditorViewMode.Page);
    var status = window.FindControl<TextBlock>("StatusText")!;
    var at = editor.Document.GetText().IndexOf("page .", StringComparison.Ordinal) + 5;
    editor.SetSelection(at, at);
    Pump();

    // Insert > Cross-reference: the headings, and what to show of the one chosen.
    var insert = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Insert");
    var item = insert.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header?.ToString() == "Cross-_reference...");
    Check("Insert > Cross-reference is on the menu", item != null);
    item?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var dialog = window.OwnedWindows.OfType<CrossRefWindow>().FirstOrDefault();
    var list = dialog?.FindControl<ListBox>("HeadingList");
    Check("it offers the document's headings", list?.ItemsSource is IEnumerable<string> offered && offered.SequenceEqual(new[] { "Introduction", "Part 1: The Road" }));
    if (dialog != null && list != null)
    {
        list.SelectedIndex = 1;
        dialog.FindControl<RadioButton>("PageChoice")!.IsChecked = true;
        Pump();
        var preview = dialog.FindControl<TextBlock>("PreviewText")?.Text;
        Check("choosing the page says what it will show: page 2", preview == "It will show: 2", preview ?? "");
        Shot(dialog, "dialog-cross-reference");
        typeof(CrossRefWindow).GetMethod("OnInsert", Priv)!.Invoke(dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    var madeRef = editor.Document.Paragraphs[1].Runs.FirstOrDefault(r => r.IsCrossRef)?.CrossRef;
    Check("Insert puts it in at the caret, one character, and the status bar says so",
          madeRef == new CrossRefContent("Part 1: The Road", CrossRefKind.Page) && editor.Document.Paragraphs[1].Text == "See page ￼." &&
          status.Text == "Cross-reference to the page of “Part 1: The Road”", status.Text ?? "");
    Check("it shows the heading's page", madeRef != null && editor.ShownCrossRef(at, madeRef) == "2");
    Check("Copy gives what it shows", typeof(DocumentEditor).GetMethod("PlainText", Priv)!.Invoke(editor, new object[] { editor.Document.Extract(at - 9, 11) }) as string == "See page 2.");
    Shot(window, "cross-reference-page");

    // More lines before the heading: it moves to page 3, and the reference follows.
    var more = string.Concat(Enumerable.Repeat("More.\n", 60));
    editor.SetSelection(editor.Document.StartOfParagraph(3), editor.Document.StartOfParagraph(3));
    editor.InsertText(more);
    Pump();
    var nowOn = editor.HeadingPageNumbers.GetValueOrDefault(editor.Document.Paragraphs.Count - 2);
    Check("the heading moved on: the reference says its new page", madeRef != null && nowOn is not (null or "2") && editor.ShownCrossRef(at, madeRef) == nowOn,
          madeRef == null ? "" : $"{editor.ShownCrossRef(at, madeRef)}, heading on {nowOn}");

    // Ctrl+click goes to the heading.
    var opened = new List<string>();
    var openAddress = MainWindow.OpenAddress;
    MainWindow.OpenAddress = a => { opened.Add(a); return true; };
    editor.SetSelection(at, at);
    Pump();
    var rect = (Rect)typeof(DocumentEditor).GetMethod("CaretRect", Priv)!.Invoke(editor, null)!;
    var point = editor.TranslatePoint(new Point(rect.X + 2, rect.Y + rect.Height / 2), window)!.Value;
    window.MouseMove(point, RawInputModifiers.None);
    Pump();
    Check("pointing at it names the heading", status.Text?.Contains("The heading “Part 1: The Road”") == true, status.Text ?? "");
    window.MouseDown(point, MouseButton.Left, RawInputModifiers.Control);
    window.MouseUp(point, MouseButton.Left, RawInputModifiers.Control);
    Pump();
    var heading = editor.Document.StartOfParagraph(editor.Document.Paragraphs.Count - 2);
    Check("Ctrl+click goes to the heading, opening nothing", editor.CaretIndex == heading && opened.Count == 0, $"caret {editor.CaretIndex}, heading at {heading}");
    MainWindow.OpenAddress = openAddress;

    // Ctrl+Z takes back the lines, then the reference.
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z takes it back", editor.Document.Paragraphs[1].Text == "See page .", editor.Document.Paragraphs[1].Text);

    // On the text screen: the dialog as a box.
    View(EditorViewMode.Text);
    item?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var box = Top();
    Check("on the text screen it is a box with the headings and the three kinds",
          box?.Title == "Cross-reference" && box.Controls.OfType<SharpWriter.TextMode.TextList>().Count() == 1 &&
          box.Controls.OfType<SharpWriter.TextMode.TextRadioGroup>().Count() == 1, box?.Title ?? "none");
    Shot(window, "cross-reference-text");
    Press(PhysicalKey.Escape);
    View(EditorViewMode.Draft);

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Rich copy and paste (31)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    editor.Focus();
    Pump();
    var rc_clipboard = window.Clipboard!;
    // The clipboard's tasks finish on the UI thread: pumped while waited for, five seconds at most.
    T Settled<T>(Task<T> task) { var until = DateTime.Now.AddSeconds(5); while (!task.IsCompleted && DateTime.Now < until) { Pump(); Thread.Sleep(1); } return task.IsCompleted ? task.GetAwaiter().GetResult() : throw new TimeoutException("clipboard"); }
    void Settle() { var until = DateTime.Now.AddMilliseconds(300); while (DateTime.Now < until) { Pump(); Thread.Sleep(5); } }   // a key's clipboard work, done
    void SettledTask(Task task) { var until = DateTime.Now.AddSeconds(5); while (!task.IsCompleted && DateTime.Now < until) { Pump(); Thread.Sleep(1); } if (!task.IsCompleted) throw new TimeoutException("clipboard"); }
    var rc_bold = CharacterFormat.Default with { Bold = true };
    editor.Document = new TextDocument(new[] { new Paragraph(new[] { new Run("Plain and ", CharacterFormat.Default), new Run("bold", rc_bold), new Run(" words.", CharacterFormat.Default) }, ParagraphFormat.Default) });
    Pump();

    // Ctrl+C: text, RTF and HTML.
    editor.SetSelection(6, 14);
    Press(PhysicalKey.C, RawInputModifiers.Control);
    Settle();
    var rc_formats = Settled(rc_clipboard.GetFormatsAsync());
    object? Of(string format) => Settled(rc_clipboard.GetDataAsync(format)) is Avalonia.Input.IDataObject whole ? whole.Get(format) : null;   // the headless clipboard answers with the whole object
    var rc_rtf = Of(DocumentEditor.RtfFormat) as byte[];
    var rc_html = Of(DocumentEditor.HtmlFormat) as byte[];
    Check("Ctrl+C offers the text, RTF and HTML", rc_formats.Contains(DocumentEditor.RtfFormat) && rc_formats.Contains(DocumentEditor.HtmlFormat) &&
          Of(Avalonia.Input.DataFormats.Text) as string == "and bold", string.Join(", ", rc_formats));
    Check("the RTF has the bold word, the HTML too",
          rc_rtf != null && System.Text.Encoding.ASCII.GetString(rc_rtf).Contains(@"\b ") && System.Text.Encoding.ASCII.GetString(rc_rtf).Contains("bold") &&
          rc_html != null && System.Text.Encoding.UTF8.GetString(rc_html).Contains("<b>bold</b>"));

    // Pasted back in #Writer: as it was.
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    Press(PhysicalKey.V, RawInputModifiers.Control);
    Settle();
    Check("Ctrl+V of #Writer's own copy: the bold word still bold", editor.Document.GetText() == "Plain and bold words.and bold" &&
          editor.Document.CharacterFormatAt(editor.Document.Length - 2).Bold, editor.Document.GetText());

    // Another program's RTF: its formatting kept, and no new line after part of a paragraph.
    var rc_other = new Avalonia.Input.DataObject();
    rc_other.Set(Avalonia.Input.DataFormats.Text, "Red text");
    rc_other.Set(DocumentEditor.RtfFormat, System.Text.Encoding.ASCII.GetBytes(@"{\rtf1\ansi{\fonttbl{\f0 Georgia;}}{\colortbl;\red192\green0\blue0;}\pard\f0\fs28\cf1\i Red text}"));
    SettledTask(rc_clipboard.SetDataObjectAsync(rc_other));
    editor.Document = TextDocument.FromText("[]");
    editor.SetSelection(1, 1);
    Press(PhysicalKey.V, RawInputModifiers.Control);
    Settle();
    var rc_red = editor.Document.CharacterFormatAt(3);
    Check("Ctrl+V of another program's RTF keeps its formatting, in the line",
          editor.Document.GetText() == "[Red text]" && rc_red.Italic && rc_red.FontFamily == "Georgia" && rc_red.FontSize == 14 && rc_red.Foreground.Equals("#C00000", StringComparison.OrdinalIgnoreCase),
          $"{editor.Document.GetText()} {rc_red.FontFamily} {rc_red.FontSize} {rc_red.Foreground} {rc_red.Italic}");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z takes it back", editor.Document.GetText() == "[]");

    // Edit > Paste Text Only: the text only, in the formatting at the caret (Ctrl+Alt+V is Paste Special since Phase 50).
    var rc_edit = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Edit");
    var rc_textOnly = rc_edit.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header?.ToString() == "Paste Text _Only");
    Check("Edit > Paste Text Only is on the menu", rc_textOnly != null);
    rc_textOnly?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Settle();
    var rc_plainPaste = editor.Document.CharacterFormatAt(3);
    Check("Paste Text Only pastes the text only", editor.Document.GetText() == "[Red text]" && !rc_plainPaste.Italic && rc_plainPaste.FontFamily != "Georgia",
          $"{editor.Document.GetText()} {rc_plainPaste.FontFamily} {rc_plainPaste.Italic}");

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Dice (32)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    editor.Document = TextDocument.FromText("Hit Points 7 (2d6). Roll: ");
    editor.Focus();
    Pump();
    var dc_status = window.FindControl<TextBlock>("StatusText")!;
    var dc_throw = Dice.Throw;
    var dc_queue = new Queue<int>();
    Dice.Throw = sides => dc_queue.Count > 0 ? Math.Min(dc_queue.Dequeue(), sides) : 1;
    editor.SetSelection(editor.Document.Length, editor.Document.Length);

    // Tools > Dice Roller: a typed roll, a die's button, advantage, the chain.
    var dc_tools = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Tools");
    var dc_item = dc_tools.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header?.ToString() == "_Dice Roller...");
    Check("Tools > Dice Roller is on the menu", dc_item != null);
    dc_item?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var dc_dialog = window.OwnedWindows.OfType<DiceWindow>().FirstOrDefault();
    if (dc_dialog != null)
    {
        var dc_total = dc_dialog.FindControl<TextBlock>("TotalText")!;
        var dc_shown = dc_dialog.FindControl<TextBlock>("BreakdownText")!;
        dc_dialog.FindControl<TextBox>("ExpressionBox")!.Text = "2d6+1";
        foreach (var dc_v in new[] { 4, 3 }) dc_queue.Enqueue(dc_v);
        dc_dialog.FindControl<Button>("RollButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Check("Roll: 2d6+1 with 4 and 3 is 8, each die shown", dc_total.Text == "8" && dc_shown.Text == "[4, 3] + 1", $"{dc_total.Text} {dc_shown.Text}");

        var dc_buttons = dc_dialog.FindControl<WrapPanel>("DiceButtons")!.Children.OfType<Button>().Select(b => b.Content?.ToString()).ToList();
        Check("a button for every die, DCC's among them",
              dc_buttons.SequenceEqual(new[] { "d2", "d3", "d4", "d5", "d6", "d7", "d8", "d10", "d12", "d14", "d16", "d20", "d24", "d30", "d100" }), string.Join(" ", dc_buttons));
        dc_dialog.FindControl<NumericUpDown>("CountBox")!.Value = 3;
        dc_dialog.FindControl<NumericUpDown>("PlusBox")!.Value = -1;
        foreach (var dc_v in new[] { 7, 2, 5 }) dc_queue.Enqueue(dc_v);
        dc_dialog.FindControl<WrapPanel>("DiceButtons")!.Children.OfType<Button>().First(b => b.Content?.ToString() == "d7").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Check("d7's button with 3 dice, minus 1: 3d7-1 = 13", dc_total.Text == "13" && dc_dialog.FindControl<TextBox>("ExpressionBox")!.Text == "3d7-1",
              $"{dc_total.Text} {dc_dialog.FindControl<TextBox>("ExpressionBox")!.Text}");

        dc_dialog.FindControl<NumericUpDown>("PlusBox")!.Value = 0;
        foreach (var dc_v in new[] { 20, 6 }) dc_queue.Enqueue(dc_v);
        typeof(DiceWindow).GetMethod("OnAdvantage", Priv)!.Invoke(dc_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        Check("Advantage: the higher of two d20s, and a natural 20 noted", dc_total.Text == "20" && dc_shown.Text == "[20, (6)]" &&
              dc_dialog.FindControl<TextBlock>("NoteText")!.Text?.StartsWith("A natural 20!") == true, $"{dc_total.Text} {dc_shown.Text}");

        dc_dialog.FindControl<TextBox>("ExpressionBox")!.Text = "d20+2";
        dc_queue.Enqueue(11);
        typeof(DiceWindow).GetMethod("OnChainUp", Priv)!.Invoke(dc_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        Check("Up the chain: d20+2 becomes d24+2, rolled", dc_dialog.FindControl<TextBox>("ExpressionBox")!.Text == "d24+2" && dc_total.Text == "13");
        Check("the rolls so far, latest first", DiceWindow.History.Take(4).Select(r => r.Expression).SequenceEqual(new[] { "d24+2", "adv", "3d7-1", "2d6+1" }));
        Shot(dc_dialog, "dialog-dice");

        typeof(DiceWindow).GetMethod("OnInsert", Priv)!.Invoke(dc_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        Check("Insert puts the result in the text, as a stat block writes it", editor.Document.GetText() == "Hit Points 7 (2d6). Roll: 13 (d24+2)", editor.Document.GetText());
        dc_dialog.Close();
        Pump();
    }

    // In the text: Ctrl+click on 2d6 rolls it; the right-click menu offers it.
    View(EditorViewMode.Page);
    var dc_at = editor.Document.GetText().IndexOf("2d6", StringComparison.Ordinal) + 1;
    editor.SetSelection(dc_at, dc_at);
    Pump();
    var dc_rect = (Rect)typeof(DocumentEditor).GetMethod("CaretRect", Priv)!.Invoke(editor, null)!;
    var dc_point = editor.TranslatePoint(new Point(dc_rect.X + 3, dc_rect.Y + dc_rect.Height / 2), window)!.Value;
    foreach (var dc_v in new[] { 5, 2 }) dc_queue.Enqueue(dc_v);
    window.MouseDown(dc_point, MouseButton.Left, RawInputModifiers.Control);
    window.MouseUp(dc_point, MouseButton.Left, RawInputModifiers.Control);
    Pump();
    Check("Ctrl+click on a roll in the text rolls it, in the status bar", dc_status.Text == "Rolled 2d6 = 7: [5, 2]", dc_status.Text ?? "");
    List<string>? dc_offered = null;
    var dc_handler = editor.ContextMenuHandler;
    editor.ContextMenuHandler = (items, _) => { dc_offered = items.OfType<MenuItem>().Select(m => m.Header?.ToString() ?? "").ToList(); return true; };
    window.MouseDown(dc_point, MouseButton.Right, RawInputModifiers.None);
    window.MouseUp(dc_point, MouseButton.Right, RawInputModifiers.None);
    Pump();
    editor.ContextMenuHandler = dc_handler;
    Check("the right-click menu offers Roll 2d6", dc_offered?.FirstOrDefault() == "Roll 2d6", string.Join(", ", dc_offered ?? new List<string>()));
    View(EditorViewMode.Draft);

    // On the text screen: a box, Roll staying open.
    View(EditorViewMode.Text);
    dc_item?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var dc_box = Top();
    Check("on the text screen it is a box with the roll and Roll, Insert, Close",
          dc_box?.Title == "Dice Roller" && dc_box.Controls.OfType<SharpWriter.TextMode.TextField>().Count() == 1, dc_box?.Title ?? "none");
    if (dc_box?.OnButton is { } dc_press)
    {
        dc_queue.Enqueue(17);
        Check("Roll shows what came up and stays open", !dc_press("roll") &&
              dc_box.Controls.OfType<SharpWriter.TextMode.TextLabel>().Any(l => l.Text == "2d6 = 7"));   // it opens on the latest roll, the 2d6 from the text: 6 (17 on a d6) and 1
    }
    Shot(window, "dice-text");
    Press(PhysicalKey.Escape);
    View(EditorViewMode.Draft);

    Dice.Throw = dc_throw;
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Keep with next and keep lines together (33)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    var kp_styles = StyleSheet.CreateDefault();
    editor.Document = new TextDocument(new[]
    {
        new Paragraph(new[] { new Run("A heading", kp_styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, kp_styles.Get("Heading 1"))),
        new Paragraph("A body paragraph."),
    }) { Styles = kp_styles };
    editor.Focus();
    Pump();
    var kp_status = window.FindControl<TextBlock>("StatusText")!;
    var kp_format = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "F_ormat");
    var kp_breaks = kp_format.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header?.ToString() == "P_aragraph");
    Check("Format > Paragraph, with the line and page breaks, is on the menu", kp_breaks != null);
    MenuItem KeepItem(string name) => window.FindControl<MenuItem>(name)!;

    // On the heading: both ticked, from its style.
    editor.SetSelection(2, 2);
    Pump();
    Check("on a heading both are ticked, from its style",
          KeepItem("MenuKeepWithNext").Header?.ToString() == "✓ Keep with _Next" && KeepItem("MenuKeepTogether").Header?.ToString() == "✓ Keep Lines _Together",
          $"{KeepItem("MenuKeepWithNext").Header} / {KeepItem("MenuKeepTogether").Header}");

    // On the body: neither; Keep with Next turns it on, the tick follows, Ctrl+Z takes it off.
    var kp_body = editor.Document.StartOfParagraph(1) + 2;
    editor.SetSelection(kp_body, kp_body);
    Pump();
    Check("on body text neither is ticked", KeepItem("MenuKeepWithNext").Header?.ToString() == "  Keep with _Next" && KeepItem("MenuKeepTogether").Header?.ToString() == "  Keep Lines _Together");
    KeepItem("MenuKeepWithNext").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("Keep with Next turns it on, ticked, and the status bar says so",
          editor.Document.Paragraphs[1].Format.KeepWithNext && KeepItem("MenuKeepWithNext").Header?.ToString() == "✓ Keep with _Next" &&
          kp_status.Text?.StartsWith("Keep with next: on") == true, kp_status.Text ?? "");
    KeepItem("MenuKeepTogether").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("Keep Lines Together likewise", editor.Document.Paragraphs[1].Format.KeepTogether);
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Pump();
    Check("Ctrl+Z takes each back", !editor.Document.Paragraphs[1].Format.KeepWithNext && !editor.Document.Paragraphs[1].Format.KeepTogether);

    // Widow/orphan control (36): ticked everywhere, as in Word; turned off and back with one undo.
    Check("Widow/Orphan Control is ticked on body text, as in Word", KeepItem("MenuWidowControl").Header?.ToString() == "✓ _Widow/Orphan Control",
          KeepItem("MenuWidowControl").Header?.ToString() ?? "");
    KeepItem("MenuWidowControl").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("clicking it turns it off for the paragraph, unticked, and the status bar says so",
          !editor.Document.Paragraphs[1].Format.WidowControl && KeepItem("MenuWidowControl").Header?.ToString() == "  _Widow/Orphan Control" &&
          kp_status.Text?.StartsWith("Widow/orphan control: off") == true, kp_status.Text ?? "");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Pump();
    Check("Ctrl+Z turns it back on", editor.Document.Paragraphs[1].Format.WidowControl);
}

// Version history (38): every save as .swdoc a version; File > Version History views, compares, restores, deletes.
{
    // A stand-in author, so no real name is in the versions or the picture.
    var vh_prefs = (Preferences)typeof(MainWindow).GetField("_prefs", Priv)!.GetValue(window)!;
    vh_prefs.UserName = "Sam Field";
    Fresh("First draft of the notes.");
    var vh_path = Path.Combine(sandbox, "history.swdoc");
    window.CurrentTab.FilePath = vh_path;   // as Save As would leave it; Ctrl+S then saves there, as the user's would
    Press(PhysicalKey.S, RawInputModifiers.Control);
    PumpUntil(() => { try { return File.ReadAllText(vh_path).Contains("\"History\""); } catch { return false; } });
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    Type(" Second draft.");
    Press(PhysicalKey.S, RawInputModifiers.Control);
    PumpUntil(() => { try { return File.ReadAllText(vh_path).Contains("\"Number\": 2"); } catch { return false; } });
    Press(PhysicalKey.S, RawInputModifiers.Control);   // nothing changed: no third version
    Pump();
    // The versions the file holds, once a save in progress has let go of it.
    int vh_Saved()
    {
        var count = -1;
        PumpUntil(() => { try { count = SharpWriter.Model.DocumentFile.Load(vh_path).History.Count; return true; } catch (IOException) { return false; } });
        return count;
    }
    Check("each save as .swdoc keeps a version in the file, none for a save with no change",
          editor.Document.History.Count == 2 && vh_Saved() == 2, $"{editor.Document.History.Count} versions");

    var vh_file = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_File");
    var vh_item = vh_file.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Version Histor_y...");
    VersionsWindow? OpenHistory()
    {
        vh_item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        return window.OwnedWindows.OfType<VersionsWindow>().FirstOrDefault();
    }
    void vh_Press(VersionsWindow w, string handler, int select)
    {
        w.FindControl<ListBox>("VersionList")!.SelectedIndex = select;
        Pump();
        typeof(VersionsWindow).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    var vh_original = window.CurrentTab;

    var vh_dialog = OpenHistory();
    Check("File > Version History lists them, newest first", vh_dialog?.FindControl<ListBox>("VersionList")?.ItemCount == 2 &&
          (vh_dialog.FindControl<ListBox>("VersionList")!.ItemsSource as IEnumerable<string>)!.First().TrimStart().StartsWith("2"), vh_dialog?.Title ?? "no window");
    if (vh_dialog != null)
    {
        Shot(vh_dialog, "version-history");
        vh_Press(vh_dialog, "OnCompare", 1);
        editor = window.CurrentEditor;
        var vh_inserted = editor.Document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.Format.Revision?.Kind == RevisionKind.Insert).Select(r => r.Text).ToList();
        Check("Compare with Current opens a read-only tab marking what came since",
              window.CurrentTab != vh_original && window.CurrentTab.Name == "history.swdoc (since version 1)" && editor.Document.ReadOnlyReason != null &&
              string.Concat(vh_inserted).Contains("Second draft."), string.Join("|", vh_inserted));
        var vh_before = editor.Document.GetText();
        editor.SetSelection(0, 0);
        Type("x");
        Press(PhysicalKey.Delete);
        Check("which refuses every edit, and says why", editor.Document.GetText() == vh_before &&
              window.FindControl<TextBlock>("StatusText")!.Text?.StartsWith("Read only:") == true, window.FindControl<TextBlock>("StatusText")!.Text ?? "");
        window.Execute(AppCommand.CloseDocument);
        Pump();
    }

    vh_dialog = OpenHistory();
    if (vh_dialog != null)
    {
        vh_Press(vh_dialog, "OnView", 1);
        editor = window.CurrentEditor;
        Check("View opens version 1 as it was, in a tab of its own", editor.Document.GetText() == "First draft of the notes." && window.CurrentTab.Name == "history.swdoc (version 1)");
        window.Execute(AppCommand.CloseDocument);
        Pump();
        editor = window.CurrentEditor;
    }

    vh_dialog = OpenHistory();
    if (vh_dialog != null)
    {
        vh_Press(vh_dialog, "OnRestore", 1);
        editor = window.CurrentEditor;
        Check("Restore makes version 1 the text again", window.CurrentTab == vh_original && editor.Document.GetText() == "First draft of the notes.");
        Press(PhysicalKey.Z, RawInputModifiers.Control);
        Pump();
        Check("and one undo takes it back", editor.Document.GetText() == "First draft of the notes. Second draft.");
    }

    vh_dialog = OpenHistory();
    if (vh_dialog != null)
    {
        vh_Press(vh_dialog, "OnDelete", 1);
        Check("Delete takes a version out, kept until the document is saved", editor.Document.History.Select(v => v.Number).SequenceEqual(new[] { 2 }) &&
              window.CurrentTab.Modified && vh_Saved() == 2);
    }
    window.CurrentTab.Modified = false;
    vh_prefs.UserName = "";
    window.CurrentTab.FilePath = null;

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Character formatting (39): Word's keys, the toolbar's x² and x₂, Change Case from the menu.
{
    Fresh("E=mc2 and H2O, the small print.");
    var lt_status = window.FindControl<TextBlock>("StatusText")!;
    SharpWriter.Model.CharacterFormat lt_At(int offset) => editor.Document.Paragraphs[0].Runs
        .Aggregate((Found: (SharpWriter.Model.Run?)null, From: 0), (s, r) => s.Found != null ? s : offset < s.From + r.Length ? (r, s.From) : (null, s.From + r.Length)).Found!.Format;

    editor.SetSelection(4, 5);
    Press(PhysicalKey.Equal, RawInputModifiers.Control | RawInputModifiers.Shift);
    Check("Ctrl+Shift+= makes the selection superscript, as in Word, and the toolbar's x² shows it",
          lt_At(4).Position == SharpWriter.Model.VerticalPosition.Superscript && window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("BtnSuperscript")!.IsChecked == true,
          lt_status.Text ?? "");
    editor.SetSelection(11, 12);
    Press(PhysicalKey.Equal, RawInputModifiers.Control);
    Check("Ctrl+= subscript", lt_At(11).Position == SharpWriter.Model.VerticalPosition.Subscript && window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("BtnSubscript")!.IsChecked == true);
    Press(PhysicalKey.Equal, RawInputModifiers.Control);
    Check("and again takes it back to the line", lt_At(11).Position == SharpWriter.Model.VerticalPosition.Normal);

    var lt_zoom = editor.Zoom;
    Press(PhysicalKey.NumPadAdd, RawInputModifiers.Control);
    Check("zooming in is Ctrl and the keypad's +", editor.Zoom > lt_zoom, $"{lt_zoom} to {editor.Zoom}");
    window.Execute(AppCommand.ZoomReset);
    Pump();

    editor.SetSelection(19, 30);   // "small print"
    Press(PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Shift);
    Check("Ctrl+Shift+K small caps, the text keeping its case",
          lt_At(20).SmallCaps && editor.Document.GetText().EndsWith("small print."));
    Press(PhysicalKey.A, RawInputModifiers.Control | RawInputModifiers.Shift);
    Press(PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Shift);
    Check("Ctrl+Shift+A all caps, Ctrl+Shift+D a double underline",
          lt_At(20).AllCaps && lt_At(20).Underline && lt_At(20).UnderlineStyle == SharpWriter.Model.UnderlineStyle.Double);
    Shot(window, "lettering");

    // Format > Text > Change Case > UPPERCASE, on the selection.
    var lt_format = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "F_ormat");
    var lt_text = lt_format.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Te_xt");
    var lt_case = lt_text.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Change _Case");
    editor.SetSelection(0, 5);
    lt_case.Items.OfType<MenuItem>().First(m => m.Tag as string == "Upper").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("Change Case > UPPERCASE changes the letters and keeps the superscript",
          editor.Document.GetText().StartsWith("E=MC2") && lt_At(4).Position == SharpWriter.Model.VerticalPosition.Superscript, editor.Document.GetText());
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one undo puts the case back", editor.Document.GetText().StartsWith("E=mc2"));

    // Ctrl+D opens the Font dialog; its OK changes only what was changed.
    editor.SetSelection(0, 3);
    Press(PhysicalKey.D, RawInputModifiers.Control);
    var lt_font = window.OwnedWindows.OfType<FontWindow>().FirstOrDefault();
    Check("Ctrl+D opens the Font dialog", lt_font != null);
    if (lt_font != null)
    {
        lt_font.FindControl<CheckBox>("ItalicBox")!.IsChecked = true;
        Pump();
        Shot(lt_font, "dialog-font");
        typeof(FontWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(lt_font, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        PumpUntil(() => lt_At(0).Italic);
        Check("and OK makes the selection italic, the rest of its lettering as it was", lt_At(0).Italic && lt_At(2).Italic && !lt_At(3).Italic && !lt_At(0).Bold);
    }

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Tab stops and the ruler (40): click the ruler to set a stop, drag a marker, the Tabs dialog, View > Ruler.
{
    Fresh("Name\tTotal");
    var rl_ruler = window.FindControl<Ruler>("RulerBar")!;
    var rl_border = window.FindControl<Border>("RulerBorder")!;
    Pump();
    Check("the ruler is shown, over the document", rl_border.IsVisible && rl_ruler.Bounds.Height > 20);

    // The ruler's own place for a point of the caret's column, in the window.
    Point rl_At(double points, double y)
    {
        var frame = editor.RulerFrame()!.Value;
        var x = editor.TranslatePoint(new Point(frame.Left + points * frame.Scale, 0), rl_ruler)!.Value.X;
        return rl_ruler.TranslatePoint(new Point(x, y), window)!.Value;
    }
    void rl_Click(Point p) { window.MouseDown(p, MouseButton.Left); window.MouseUp(p, MouseButton.Left); Pump(); }

    // The selector, then a click at 3": a right stop there.
    var rl_selector = rl_ruler.TranslatePoint(new Point(10, 13), window)!.Value;
    rl_Click(rl_selector);
    rl_Click(rl_selector);
    Check("the box at the ruler's left end chooses the kind of stop: twice from left is right", rl_ruler.Kind == SharpWriter.Model.TabAlignment.Right);
    rl_Click(rl_At(216, 18));
    var rl_tabs = editor.Document.Paragraphs[0].Format.Tabs;
    Check("a click on the ruler sets a stop there, in the caret's paragraph",
          rl_tabs?.Count == 1 && Math.Abs(rl_tabs[0].Position - 216) <= 4.5 && rl_tabs[0].Alignment == SharpWriter.Model.TabAlignment.Right,
          rl_tabs?.ToString() ?? "none");
    Shot(window, "ruler");

    // A click in the document between, so the press that starts the drag is not a double-click (which opens the Tabs dialog).
    void rl_Away() => rl_Click(editor.TranslatePoint(new Point(editor.RulerFrame()!.Value.Left + 4, 30), window)!.Value);
    rl_Away();

    // Drag it to 4": moved, one undo step.
    var rl_from = rl_At(rl_tabs![0].Position, 18);
    var rl_to = rl_At(288, 18);
    window.MouseDown(rl_from, MouseButton.Left);
    window.MouseMove(new Point((rl_from.X + rl_to.X) / 2, rl_from.Y));
    window.MouseMove(rl_to);
    window.MouseUp(rl_to, MouseButton.Left);
    Pump();
    rl_tabs = editor.Document.Paragraphs[0].Format.Tabs;
    Check("dragging a stop moves it", rl_tabs?.Count == 1 && Math.Abs(rl_tabs[0].Position - 288) <= 4.5, rl_tabs?.ToString() ?? "none");

    rl_Away();

    // Dragged down off the ruler, it goes.
    var rl_off = new Point(rl_to.X, rl_to.Y + 60);
    window.MouseDown(rl_to, MouseButton.Left);
    window.MouseMove(rl_off);
    window.MouseUp(rl_off, MouseButton.Left);
    Pump();
    Check("dragged down off the ruler, it is cleared", editor.Document.Paragraphs[0].Format.Tabs == null);
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("and Ctrl+Z puts it back", editor.Document.Paragraphs[0].Format.Tabs?.Count == 1);

    // The first-line marker, dragged half an inch in.
    var rl_first = rl_At(0, 3);
    var rl_half = rl_At(36, 3);
    window.MouseDown(rl_first, MouseButton.Left);
    window.MouseMove(rl_half);
    window.MouseUp(rl_half, MouseButton.Left);
    Pump();
    Check("dragging the top triangle indents the first line", Math.Abs(editor.Document.Paragraphs[0].Format.FirstLineIndent - 36) <= 4.5,
          $"{editor.Document.Paragraphs[0].Format.FirstLineIndent}pt");

    // Format > Paragraph > Tabs: a decimal stop with dots at 2", typed.
    var rl_format = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "F_ormat");
    var rl_paragraph = rl_format.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "P_aragraph");
    rl_paragraph.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Ta_bs...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var rl_dialog = window.OwnedWindows.OfType<TabsWindow>().FirstOrDefault();
    Check("Format > Paragraph > Tabs opens the Tabs dialog, listing the paragraph's stop", rl_dialog?.FindControl<ListBox>("StopList")?.ItemCount == 1);
    if (rl_dialog != null)
    {
        rl_dialog.FindControl<TextBox>("PositionBox")!.Text = "2";
        rl_dialog.FindControl<RadioButton>("DecimalBox")!.IsChecked = true;
        rl_dialog.FindControl<RadioButton>("DotsBox")!.IsChecked = true;
        Pump();
        typeof(TabsWindow).GetMethod("OnSet", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(rl_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        Shot(rl_dialog, "dialog-tabs");
        typeof(TabsWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(rl_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        rl_tabs = editor.Document.Paragraphs[0].Format.Tabs;
        Check("Set and OK put the stop on the paragraph, beside the one it had",
              rl_tabs?.Count == 2 && rl_tabs[0] == new SharpWriter.Model.TabStop(144, SharpWriter.Model.TabAlignment.Decimal, SharpWriter.Model.TabLeader.Dots),
              rl_tabs?.ToString() ?? "none");
    }

    // View > Ruler hides it; and the text screen never shows it.
    var rl_view = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_View");
    var rl_item = rl_view.Items.OfType<MenuItem>().First(m => m.Name == "MenuRuler");
    rl_item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("View > Ruler hides it, unticked", !rl_border.IsVisible && rl_item.Header?.ToString() == "  R_uler");
    rl_item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    View(EditorViewMode.Text);
    Check("and the text screen has none", !rl_border.IsVisible);
    View(EditorViewMode.Draft);
    Check("back in the window, it is", rl_border.IsVisible);

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// The Paragraph dialog and Borders and Shading (41), from Format > Paragraph.
{
    Fresh("First paragraph of the two.\nSecond, spaced its own way.");
    editor.ApplyParagraphFormat(f => f);   // nothing yet
    var pg_second = editor.Document.StartOfParagraph(1);
    editor.SetSelection(pg_second, pg_second);
    editor.ApplyParagraphFormat(f => f with { SpaceAfter = 12 });
    editor.SetSelection(0, editor.Document.Length);   // both paragraphs

    var pg_format = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "F_ormat");
    var pg_menu = pg_format.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "P_aragraph");
    pg_menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Paragraph...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var pg_dialog = window.OwnedWindows.OfType<ParagraphWindow>().FirstOrDefault();
    Check("Format > Paragraph > Paragraph opens the Paragraph dialog", pg_dialog != null);
    if (pg_dialog != null)
    {
        pg_dialog.FindControl<TextBox>("LeftBox")!.Text = "0.5";
        pg_dialog.FindControl<ComboBox>("SpecialBox")!.SelectedIndex = 2;   // hanging
        pg_dialog.FindControl<TextBox>("ByBox")!.Text = "0.25";
        pg_dialog.FindControl<ComboBox>("LineBox")!.SelectedItem = "Exactly";
        pg_dialog.FindControl<TextBox>("AtBox")!.Text = "18";
        Pump();
        Shot(pg_dialog, "dialog-paragraph");
        typeof(ParagraphWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pg_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        var pg_a = editor.Document.Paragraphs[0].Format;
        var pg_b = editor.Document.Paragraphs[1].Format;
        Check("OK sets what was changed on both paragraphs: the indents, the line spacing exactly",
              pg_a.IndentLeft == 36 && pg_a.FirstLineIndent == -18 && pg_a.LineRule == SharpWriter.Model.LineSpacingRule.Exactly && pg_a.LinePoints == 18 &&
              pg_b.IndentLeft == 36 && pg_b.LineRule == SharpWriter.Model.LineSpacingRule.Exactly,
              $"{pg_a.IndentLeft}/{pg_a.FirstLineIndent} {pg_a.LineRule} {pg_a.LinePoints}");
        Check("and leaves each paragraph's own spacing after", pg_a.SpaceAfter == 0 && pg_b.SpaceAfter == 12, $"{pg_a.SpaceAfter}, {pg_b.SpaceAfter}");
        Press(PhysicalKey.Z, RawInputModifiers.Control);
        Check("one undo takes it all back", editor.Document.Paragraphs[0].Format.IndentLeft == 0 && editor.Document.Paragraphs[1].Format.LineRule == SharpWriter.Model.LineSpacingRule.Multiple);
    }

    editor.SetSelection(0, 0);
    pg_menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Borders and _Shading...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var bs_dialog = window.OwnedWindows.OfType<BordersWindow>().FirstOrDefault();
    Check("Format > Paragraph > Borders and Shading opens its dialog", bs_dialog != null);
    if (bs_dialog != null)
    {
        bs_dialog.FindControl<CheckBox>("TopBox")!.IsChecked = true;
        bs_dialog.FindControl<CheckBox>("BottomBox")!.IsChecked = true;
        bs_dialog.FindControl<ComboBox>("StyleBox")!.SelectedIndex = 1;   // double
        Pump();
        Check("ticking sides makes it a custom setting", bs_dialog.FindControl<RadioButton>("CustomBox")!.IsChecked == true);
        Shot(bs_dialog, "dialog-borders");
        typeof(BordersWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(bs_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        var bs_box = editor.Document.Paragraphs[0].Format.Box;
        Check("OK rules the paragraph above and below, double", bs_box is { Edges: SharpWriter.Model.BoxEdges.TopBottom, Style: SharpWriter.Model.BorderStyle.Double },
              bs_box == null ? "none" : $"{bs_box.Edges} {bs_box.Style}");

        // None takes it away.
        pg_menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Borders and _Shading...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        var bs_again = window.OwnedWindows.OfType<BordersWindow>().FirstOrDefault();
        if (bs_again != null)
        {
            bs_again.FindControl<RadioButton>("NoneBox")!.IsChecked = true;
            Pump();
            typeof(BordersWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(bs_again, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
            Pump();
        }
        Check("and None takes the box away", editor.Document.Paragraphs[0].Format.Box == null);
    }

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Styles of your own (42): Format > Style > Styles, New Style from Selection, Update to Match.
{
    Fresh("A callout to restyle.\nPlain text.\nA second callout.");
    var st_style = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "F_ormat")
        .Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "St_yle");
    MenuItem st_Item(string header) => st_style.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == header);
    void st_Ok<T>(T dialog) where T : Window =>
        typeof(T).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });

    // Give the first paragraph a look, then make a style of it.
    editor.SetSelection(0, 21);
    Press(PhysicalKey.I, RawInputModifiers.Control);
    editor.ApplyParagraphFormat(f => f with { IndentLeft = 36 });
    st_Item("New Style from S_election...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var st_new = window.OwnedWindows.OfType<StyleWindow>().FirstOrDefault();
    Check("New Style from Selection opens the style dialog, named Style 1", st_new?.FindControl<TextBox>("NameBox")?.Text == "Style 1");
    if (st_new != null)
    {
        st_new.FindControl<TextBox>("NameBox")!.Text = "Heading 2";
        Pump();
        Check("a name already taken is refused, and says so", st_new.FindControl<Button>("OkButton")!.IsEnabled == false &&
              st_new.FindControl<TextBlock>("ProblemText")!.Text?.Contains("already") == true);
        st_new.FindControl<TextBox>("NameBox")!.Text = "Callout";
        Pump();
        Shot(st_new, "dialog-style");
        st_Ok(st_new);
        Pump();
    }
    var st_callout = editor.Document.Styles.Get("Callout");
    Check("OK makes the style from the selection's look and applies it", editor.Document.Styles.Contains("Callout") &&
          st_callout.Character.Italic && st_callout.Paragraph.IndentLeft == 36 && editor.Document.Paragraphs[0].Format.StyleName == "Callout");
    Check("and the style box on the toolbar lists it", (window.FindControl<ComboBox>("StyleBox")!.ItemsSource as IEnumerable<string>)!.Contains("Callout"));

    // Apply it to the third paragraph from the style box, as any style is.
    var st_third = editor.Document.StartOfParagraph(2);
    editor.SetSelection(st_third, st_third);
    window.FindControl<ComboBox>("StyleBox")!.SelectedItem = "Callout";
    Pump();
    Check("the style box applies it", editor.Document.Paragraphs[2].Format.StyleName == "Callout" && editor.Document.Paragraphs[2].Format.IndentLeft == 36);

    // The Styles dialog: modify Callout to an outline level and a new name.
    st_Item("_Styles...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var st_list = window.OwnedWindows.OfType<StylesWindow>().FirstOrDefault();
    Check("Format > Style > Styles lists the document's styles, Heading 4 to 9 among them",
          (st_list?.FindControl<ListBox>("StyleList")?.ItemsSource as IEnumerable<string>)?.Contains("Heading 9") == true);
    if (st_list != null)
    {
        st_list.FindControl<ListBox>("StyleList")!.SelectedItem = "Callout";
        Pump();
        Check("a style of one's own can be deleted; a built-in one cannot",
              st_list.FindControl<Button>("DeleteButton")!.IsEnabled);
        Shot(st_list, "dialog-styles");
        typeof(StylesWindow).GetMethod("OnModify", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(st_list, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        var st_modify = st_list.OwnedWindows.OfType<StyleWindow>().FirstOrDefault();   // the list dialog owns it
        if (st_modify != null)
        {
            st_modify.FindControl<TextBox>("NameBox")!.Text = "Pull Quote";
            st_modify.FindControl<ComboBox>("LevelBox")!.SelectedIndex = 2;
            Pump();
            st_Ok(st_modify);
            PumpUntil(() => editor.Document.Styles.Contains("Pull Quote"));
        }
        Check("Modify renames it and its paragraphs follow, at their new outline level",
              !editor.Document.Styles.Contains("Callout") && editor.Document.Paragraphs[0].Format.StyleName == "Pull Quote" &&
              editor.Document.Paragraphs[2].Format.StyleName == "Pull Quote" && DocumentOutline.Of(editor.Document).Count == 2);
        editor.PerformUndo();   // the Styles dialog is modal and has the keys: undo as Edit > Undo does
        Pump();
        Check("one undo puts the name and the paragraphs back", editor.Document.Styles.Contains("Callout") && editor.Document.Paragraphs[0].Format.StyleName == "Callout");
        editor.PerformRedo();
        Pump();

        // Delete it: its paragraphs become Normal.
        typeof(StylesWindow).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(st_list, new object?[] { "Pull Quote" });
        typeof(StylesWindow).GetMethod("OnDelete", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(st_list, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        Check("Delete takes it out and its paragraphs are Normal again, indent and all",
              !editor.Document.Styles.Contains("Pull Quote") && editor.Document.Paragraphs[0].Format.StyleName == "Normal" && editor.Document.Paragraphs[0].Format.IndentLeft == 0);
        st_list.Close();
        Pump();
    }

    // Update to Match: Normal redefined as the caret's paragraph looks, every Normal paragraph following.
    editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1) + 5);
    editor.ApplyParagraphFormat(f => f with { SpaceAfter = 18 });
    st_Item("_Update Style to Match Selection").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    Check("Update Style to Match Selection redefines Normal, and its other paragraphs follow",
          editor.Document.Styles.Get("Normal").Paragraph.SpaceAfter == 18 && editor.Document.Paragraphs[0].Format.SpaceAfter == 18,
          $"{editor.Document.Paragraphs[0].Format.SpaceAfter}");

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Formatting marks and hidden text (43): Ctrl+Shift+8, Ctrl+Shift+H, the toolbar's ¶, a new document.
{
    Fresh("Keep this, hide this, keep this too.");
    var fm_status = window.FindControl<TextBlock>("StatusText")!;
    var fm_menu = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_View").Items.OfType<MenuItem>().First(m => m.Name == "MenuMarks");
    Check("formatting marks start off, unticked", !editor.ShowMarks && fm_menu.Header?.ToString() == "  Formatting M_arks");

    editor.SetSelection(11, 22);   // "hide this, "
    Press(PhysicalKey.H, RawInputModifiers.Control | RawInputModifiers.Shift);
    var fm_runs = editor.Document.Paragraphs[0].Runs;
    Check("Ctrl+Shift+H makes the selection hidden, as in Word, and the status bar says how to see it",
          fm_runs.Any(r => r.Format.Hidden && r.Text == "hide this, ") && fm_status.Text?.Contains("Formatting Marks") == true, fm_status.Text ?? "");

    var fm_probe = typeof(DocumentEditor).GetMethod("CaretRect", BindingFlags.NonPublic | BindingFlags.Instance)!;
    double fm_X(int offset) { editor.SetSelection(offset, offset); Pump(); return ((Rect)fm_probe.Invoke(editor, null)!).X; }
    Check("hidden, it takes no room", Math.Abs(fm_X(11) - fm_X(22)) < 0.5);

    Press(PhysicalKey.Digit8, RawInputModifiers.Control | RawInputModifiers.Shift);
    Check("Ctrl+Shift+8 shows the marks: ticked, the toolbar's ¶ down, and the hidden text with them",
          editor.ShowMarks && fm_menu.Header?.ToString() == "✓ Formatting M_arks" &&
          window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("BtnMarks")!.IsChecked == true && fm_X(22) - fm_X(11) > 20);
    Shot(window, "formatting-marks");

    window.Execute(AppCommand.New);
    Pump();
    Check("a new document opens with them shown too", window.CurrentEditor.ShowMarks);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;

    window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("BtnMarks")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    Pump();
    Check("the toolbar's ¶ turns them off again", !editor.ShowMarks && Math.Abs(fm_X(11) - fm_X(22)) < 0.5);

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Captions and a table of figures (44): Insert > Caption, above and below, renumbering; Insert > Table of Figures.
{
    Fresh("A picture would be here.\nAnother one here.");
    var cp_insert = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Insert");
    MenuItem cp_Item(string header) => cp_insert.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == header);
    void cp_Ok(CaptionWindow w) =>
        typeof(CaptionWindow).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    CaptionWindow? cp_Open()
    {
        cp_Item("Cap_tion...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        return window.OwnedWindows.OfType<CaptionWindow>().FirstOrDefault();
    }
    string cp_Text(int paragraph) => Captions.Display(editor.Document.Paragraphs[paragraph], Captions.Numbers(editor.Document.Paragraphs));

    // Below the second paragraph.
    editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1));
    var cp_dialog = cp_Open();
    Check("Insert > Caption opens the caption dialog, showing Figure 1 for the number", cp_dialog?.FindControl<TextBlock>("NumberText")?.Text == "Figure 1");
    if (cp_dialog != null)
    {
        cp_dialog.FindControl<TextBox>("WordsBox")!.Text = "The shed";
        Pump();
        Shot(cp_dialog, "dialog-caption");
        cp_Ok(cp_dialog);
        Pump();
    }
    Check("OK puts the caption below the caret's paragraph, in the Caption style", editor.Document.Paragraphs.Count >= 3 &&
          editor.Document.Paragraphs[2].Format.StyleName == Captions.CaptionStyle && cp_Text(2) == "Figure 1: The shed", cp_Text(2));

    // Above the first: it becomes Figure 1, and the shed Figure 2.
    editor.SetSelection(0, 0);
    cp_dialog = cp_Open();
    if (cp_dialog != null)
    {
        cp_dialog.FindControl<TextBox>("WordsBox")!.Text = "The garden";
        cp_dialog.FindControl<ComboBox>("PositionBox")!.SelectedIndex = 1;
        Pump();
        Check("the dialog shows the number it will have there", cp_dialog.FindControl<TextBlock>("NumberText")!.Text == "Figure 1:");
        cp_Ok(cp_dialog);
        Pump();
    }
    Check("one above renumbers the one after it", cp_Text(0) == "Figure 1: The garden" && cp_Text(3) == "Figure 2: The shed", $"{cp_Text(0)} / {cp_Text(3)}");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one undo takes it out, and the shed is Figure 1 again", cp_Text(2) == "Figure 1: The shed", cp_Text(2));
    Press(PhysicalKey.Y, RawInputModifiers.Control);

    // On a caption itself, Above: it takes that caption's number, not the next.
    editor.SetSelection(editor.Document.StartOfParagraph(3), editor.Document.StartOfParagraph(3));
    cp_dialog = cp_Open();
    if (cp_dialog != null)
    {
        cp_dialog.FindControl<ComboBox>("PositionBox")!.SelectedIndex = 1;
        Pump();
        Check("above the shed's own caption, the dialog says Figure 2, the number it will take", cp_dialog.FindControl<TextBlock>("NumberText")!.Text == "Figure 2",
              cp_dialog.FindControl<TextBlock>("NumberText")!.Text ?? "");
        cp_dialog.Close();
        Pump();
    }

    // A table of figures at the start.
    editor.SetSelection(0, 0);
    var cp_figures = cp_Item("Table of _Figures").Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Figures");
    cp_figures.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var cp_toc = editor.Document.Paragraphs.SelectMany(p => p.Runs).FirstOrDefault(r => r.IsToc)?.Toc;
    Check("Insert > Table of Figures > Figures inserts a list of the figures, titled Figures", cp_toc is { Caption: "Figure", Title: "Figures" } &&
          window.FindControl<TextBlock>("StatusText")!.Text?.Contains("listing 2") == true, window.FindControl<TextBlock>("StatusText")!.Text ?? "");
    Shot(window, "captions");

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Index marks and the index (45): Alt+Shift+X with a selection, Mark and Mark All, undo; Insert > Index.
Console.WriteLine("Index marks and the index (45)");
{
    Fresh("Apples grow on trees.\nPears are like Apples.\nNo fruit here.\nApples again, Apples twice.");
    var ix_insert = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Insert");
    T? ix_Dialog<T>() where T : Window { Pump(); return window.OwnedWindows.OfType<T>().LastOrDefault(); }
    void ix_Click(Window w, string handler) =>
        w.GetType().GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    int ix_Marks() => editor.Document.Paragraphs.Sum(p => p.Runs.Count(r => r.IsIndexMark));
    var ix_marksWere = editor.ShowMarks;

    // "Apples" selected; Alt+Shift+X: the dialog, its main entry the selection.
    editor.SetSelection(0, "Apples".Length);
    Press(PhysicalKey.X, RawInputModifiers.Alt | RawInputModifiers.Shift);
    var ix_mark = ix_Dialog<MarkIndexWindow>();
    Check("Alt+Shift+X opens Mark Index Entry, the selected word its main entry", ix_mark?.FindControl<TextBox>("MainBox")?.Text == "Apples",
          ix_mark?.FindControl<TextBox>("MainBox")?.Text ?? "no dialog");
    if (ix_mark != null)
    {
        ix_mark.FindControl<TextBox>("SubBox")!.Text = "On trees";
        Pump();
        Shot(ix_mark, "dialog-mark-index");
        ix_Click(ix_mark, "OnMark");
        Pump();
    }
    var ix_first = editor.Document.Paragraphs[0].Runs.FirstOrDefault(r => r.IsIndexMark)?.IndexMark;
    Check("Mark puts the mark after the word: Apples, On trees", ix_first == new IndexMarkContent("Apples:On trees") &&
          editor.Document.Paragraphs[0].Runs[1].IsIndexMark, ix_first?.Entry ?? "none");
    Check("and turns on formatting marks, so it can be seen, as Word does", editor.ShowMarks &&
          window.FindControl<TextBlock>("StatusText")!.Text?.Contains("formatting marks are on") == true, window.FindControl<TextBlock>("StatusText")!.Text ?? "");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one undo takes it out", ix_Marks() == 0);

    // Mark All: the first "Apples" in each paragraph that has one, matched as written.
    editor.SetSelection(0, "Apples".Length);
    ix_insert.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Mark Index Entry...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    ix_mark = ix_Dialog<MarkIndexWindow>();
    if (ix_mark != null) { ix_Click(ix_mark, "OnMarkAll"); Pump(); }
    Check("Mark All marks it in the three paragraphs that have it, once each", ix_Marks() == 3 &&
          editor.Document.Paragraphs[2].Runs.All(r => !r.IsIndexMark), $"{ix_Marks()} marks");
    Check("the status bar says how many", window.FindControl<TextBlock>("StatusText")!.Text?.Contains("marked in 3 paragraphs") == true, window.FindControl<TextBlock>("StatusText")!.Text ?? "");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one undo takes all three out", ix_Marks() == 0);
    Press(PhysicalKey.Y, RawInputModifiers.Control);

    // A cross-reference entry, with nothing selected.
    editor.SetSelection(editor.Document.StartOfParagraph(1) + "Pears".Length, editor.Document.StartOfParagraph(1) + "Pears".Length);
    Press(PhysicalKey.X, RawInputModifiers.Alt | RawInputModifiers.Shift);
    ix_mark = ix_Dialog<MarkIndexWindow>();
    Check("with nothing selected, Mark All is not offered", ix_mark?.FindControl<Button>("MarkAllButton")?.IsEnabled == false);
    if (ix_mark != null)
    {
        ix_mark.FindControl<TextBox>("MainBox")!.Text = "Pears";
        ix_mark.FindControl<RadioButton>("SeeOption")!.IsChecked = true;
        ix_mark.FindControl<TextBox>("SeeBox")!.Text = "See Fruit";
        ix_Click(ix_mark, "OnMark");
        Pump();
    }
    Check("a cross-reference: Pears, See Fruit", editor.Document.Paragraphs[1].Runs.Any(r => r.IndexMark == new IndexMarkContent("Pears", "See Fruit")));

    // Insert > Index, at the end: the dialog with Word's look, then the index.
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    ix_insert.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Inde_x...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    var ix_index = ix_Dialog<IndexWindow>();
    Check("Insert > Index offers Word's look: two columns, no letters, numbers after a comma", ix_index != null &&
          ix_index.FindControl<ComboBox>("ColumnsBox")!.SelectedIndex == 1 && ix_index.FindControl<CheckBox>("LettersCheck")!.IsChecked == false &&
          ix_index.FindControl<CheckBox>("RightAlignCheck")!.IsChecked == false);
    if (ix_index != null) { Shot(ix_index, "dialog-index"); ix_Click(ix_index, "OnOk"); Pump(); }
    var ix_rows = editor.IndexRowsLaid();
    Check("the index: Apples and Pears", ix_rows.Count == 2 && ix_rows[0].Lines[0].StartsWith("Apples") && ix_rows[1].Lines[0] == "Pears. See Fruit",
          string.Join(" | ", ix_rows.Select(r => string.Join(" ", r.Lines))));
    Check("the status bar: inserted, listing two", window.FindControl<TextBlock>("StatusText")!.Text?.Contains("listing 2 entries") == true, window.FindControl<TextBlock>("StatusText")!.Text ?? "");

    // Again with the caret on it: it is changed, not a second one.
    var ix_at = editor.Document.Paragraphs.ToList().FindIndex(p => p.Runs.Any(r => r.IsIndex));
    editor.SetSelection(editor.Document.StartOfParagraph(ix_at), editor.Document.StartOfParagraph(ix_at));
    ix_insert.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Inde_x...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    ix_index = ix_Dialog<IndexWindow>();
    if (ix_index != null) { ix_index.FindControl<CheckBox>("LettersCheck")!.IsChecked = true; ix_Click(ix_index, "OnOk"); Pump(); }
    Check("on an index, Insert > Index changes it: letter headings, still one index",
          editor.Document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsIndex).Select(r => r.Index!).SingleOrDefault() is { LetterHeadings: true });
    Shot(window, "index");

    // Formatting marks back as they were: a setting of the window's, not just this editor's.
    if (editor.ShowMarks != ix_marksWere) ix_Click(window, "OnToggleMarks");
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Multilevel lists (46.2): Format > Multilevel List, Define New, List Numbering.
Console.WriteLine("Multilevel lists (46.2)");
{
    Fresh("Scope\nParties\nNotices\nTerm");
    var ml_format = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "F_ormat");
    MenuItem ml_Item(string header) => ml_format.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == header);
    MenuItem ml_Numbering(string header) => ml_Item("_Numbering").Items.OfType<MenuItem>().First(m => m.Header?.ToString() == header);
    void ml_Raise(MenuItem item) { item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }
    void ml_Click(Window w, string handler) =>
        w.GetType().GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    string ml_Markers() => string.Join(" ", editor.ListMarkersLaid().Select(m => m.Marker));
    string ml_Status() => window.FindControl<TextBlock>("StatusText")!.Text ?? "";

    // The gallery: 1. 1.1. 1.1.1. for all four.
    editor.SelectAll();
    ml_Raise(ml_Numbering("_Multilevel List..."));
    var ml_gallery = window.OwnedWindows.OfType<ListGalleryWindow>().LastOrDefault();
    var ml_list = ml_gallery?.FindControl<ListBox>("SchemeList");
    Check("Format > Multilevel List shows the gallery, Word's schemes and #Writer's own", ml_list?.ItemCount == ListLibrary.Gallery.Count, $"{ml_list?.ItemCount} schemes");
    if (ml_gallery != null)
    {
        ml_list!.SelectedIndex = ListLibrary.Gallery.ToList().FindIndex(g => g.Definition == ListLibrary.Legal);
        Pump();
        Shot(ml_gallery, "dialog-multilevel-list");
        ml_Click(ml_gallery, "OnOk");
        Pump();
    }
    Check("OK makes the paragraphs that list: 1. 2. 3. 4.", ml_Markers() == "1. 2. 3. 4.", ml_Markers());
    editor.SetSelection(editor.Document.StartOfParagraph(1), editor.Document.StartOfParagraph(1));
    Press(PhysicalKey.Tab);
    Check("Tab at an item's start nests it: 1.1.", ml_Markers() == "1. 1.1. 2. 3.", ml_Markers());

    // Define New from the gallery: level 1 as "Part A:".
    ml_Raise(ml_Numbering("_Multilevel List..."));
    ml_gallery = window.OwnedWindows.OfType<ListGalleryWindow>().LastOrDefault();
    Check("on a list, the gallery says the whole list takes the scheme", ml_gallery?.FindControl<TextBlock>("HintText")?.Text?.Contains("whole list") == true);
    if (ml_gallery != null)
    {
        ml_Click(ml_gallery, "OnDefine");
        Pump();
        var ml_define = ml_gallery.OwnedWindows.OfType<ListDefineWindow>().LastOrDefault();
        Check("Define New opens from it, on the list's scheme", ml_define?.FindControl<TextBox>("PatternBox")?.Text == "%1.", ml_define?.FindControl<TextBox>("PatternBox")?.Text ?? "no dialog");
        if (ml_define != null)
        {
            ml_define.FindControl<ComboBox>("StyleBox")!.SelectedIndex = Array.FindIndex(ListDefineWindow.NumberStyles, s => s.Style == ListNumberStyle.UpperLetter);
            ml_define.FindControl<TextBox>("PatternBox")!.Text = "Part %1:";
            Pump();
            ml_define.FindControl<TextBox>("PatternBox")!.Text = "Part";
            Pump();
            Check("a format without its own number is refused, and says why", ml_define.FindControl<Button>("OkButton")!.IsEnabled == false &&
                  ml_define.FindControl<TextBlock>("ProblemText")!.Text?.Contains("%1") == true, ml_define.FindControl<TextBlock>("ProblemText")!.Text ?? "");
            ml_define.FindControl<TextBox>("PatternBox")!.Text = "Part %1:";
            Pump();
            Shot(ml_define, "dialog-define-list");
            ml_Click(ml_define, "OnOk");
            Pump();
        }
    }
    Check("the list takes it: Part A: A.1. Part B: Part C:", ml_Markers() == "Part A: A.1. Part B: Part C:", ml_Markers());
    Check("its status says so", ml_Status().Contains("The list is now"), ml_Status());

    // List Numbering: restart, set value, continue.
    editor.SetSelection(editor.Document.StartOfParagraph(3), editor.Document.StartOfParagraph(3));
    ml_Raise(ml_Numbering("_Restart Numbering"));
    Check("Restart Numbering: Part A: again", ml_Markers() == "Part A: A.1. Part B: Part A:" && ml_Status().Contains("restarted at Part A:"), $"{ml_Markers()} / {ml_Status()}");
    ml_Raise(ml_Numbering("_Continue Numbering"));
    Check("Continue Numbering: Part C: again", ml_Markers() == "Part A: A.1. Part B: Part C:", ml_Markers());
    ml_Raise(ml_Numbering("Set Numbering _Value..."));
    var ml_value = window.OwnedWindows.OfType<NameWindow>().LastOrDefault();
    if (ml_value != null)
    {
        ml_value.FindControl<TextBox>("NameBox")!.Text = "5";
        ml_Click(ml_value, "OnOk");
        Pump();
    }
    Check("Set Numbering Value 5: Part E:", ml_Markers() == "Part A: A.1. Part B: Part E:" && ml_Status().Contains("Part E:"), $"{ml_Markers()} / {ml_Status()}");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one undo takes it back", ml_Markers() == "Part A: A.1. Part B: Part C:", ml_Markers());

    // Not on a list: the commands say what they are for.
    editor.SetSelection(0, 0);
    editor.SetListKind(ListKind.None);
    ml_Raise(ml_Numbering("_Restart Numbering"));
    Check("off a list, Restart Numbering says what it is for", ml_Status().Contains("put the caret in one"), ml_Status());

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Odd and even headers (47): the Header and Footer dialog's two switches and its Pages box.
Console.WriteLine("Odd and even headers (47)");
{
    Fresh("One.\nTwo.");
    void oe_Click(Window w, string handler) =>
        w.GetType().GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    oe_Click(window, "OnHeaderFooter");
    Pump();
    var oe_dialog = window.OwnedWindows.OfType<HeaderFooterWindow>().LastOrDefault();
    var oe_kind = oe_dialog?.FindControl<ComboBox>("KindBox");
    Check("the dialog has Different first page and Different odd and even, the Pages box one choice to begin with",
          oe_dialog?.FindControl<CheckBox>("OddEvenBox") != null && oe_dialog.FindControl<CheckBox>("DifferentFirstBox") != null && oe_kind?.IsEnabled == false);
    if (oe_dialog != null)
    {
        oe_dialog.FindControl<TextBox>("HeaderRight")!.Text = "Odd {page}";
        oe_dialog.FindControl<CheckBox>("OddEvenBox")!.IsChecked = true;
        oe_dialog.FindControl<CheckBox>("DifferentFirstBox")!.IsChecked = true;
        Pump();
        Check("ticked, the Pages box offers odd, even and first pages", oe_kind!.ItemCount == 3 && oe_kind.IsEnabled,
              string.Join(", ", oe_kind.Items.OfType<string>()));
        oe_kind.SelectedIndex = 1;   // even pages
        Pump();
        Check("even pages start empty, the odd page's text kept aside", oe_dialog.FindControl<TextBox>("HeaderRight")!.Text == "");
        oe_dialog.FindControl<TextBox>("HeaderLeft")!.Text = "{page} Even";
        oe_kind.SelectedIndex = 2;   // first page
        Pump();
        oe_dialog.FindControl<TextBox>("HeaderCenter")!.Text = "Title";
        oe_kind.SelectedIndex = 0;
        Pump();
        Check("back on odd pages, their text is as typed", oe_dialog.FindControl<TextBox>("HeaderRight")!.Text == "Odd {page}");
        Shot(oe_dialog, "dialog-header-footer-odd-even");
        oe_Click(oe_dialog, "OnOk");
        Pump();
    }
    var oe_section = editor.CurrentSection.Format;
    Check("OK: odd, even and first headers, both switches on", oe_section.OddEven && oe_section.DifferentFirst &&
          oe_section.Header.Right == "Odd {page}" && oe_section.EvenHeader?.Left == "{page} Even" && oe_section.FirstHeader?.Center == "Title",
          $"{oe_section.OddEven} {oe_section.DifferentFirst} [{oe_section.Header.Right}] [{oe_section.EvenHeader?.Left}] [{oe_section.FirstHeader?.Center}]");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one undo takes it all back", !editor.CurrentSection.Format.OddEven && editor.CurrentSection.Format.Header.IsEmpty);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Drop caps (48): Insert > Drop Capital, its dialog, and taking it off.
Console.WriteLine("Drop caps (48)");
{
    Fresh("Once upon a time there was a garden.\nAnother paragraph.");
    var dc_insert = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Insert");
    DropCapWindow? dc_Open()
    {
        dc_insert.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Drop Capita_l...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        return window.OwnedWindows.OfType<DropCapWindow>().LastOrDefault();
    }
    void dc_Ok(DropCapWindow w) => w.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    editor.SetSelection(5, 5);
    var dc_dialog = dc_Open();
    Check("Insert > Drop Capital opens the dialog, None chosen, three lines offered", dc_dialog?.FindControl<RadioButton>("NoneOption")?.IsChecked == true &&
          dc_dialog.FindControl<NumericUpDown>("LinesBox")!.Value == 3 && dc_dialog.FindControl<NumericUpDown>("LinesBox")!.IsEnabled == false);
    if (dc_dialog != null)
    {
        dc_dialog.FindControl<RadioButton>("DroppedOption")!.IsChecked = true;
        dc_dialog.FindControl<NumericUpDown>("LinesBox")!.Value = 4;
        Pump();
        Shot(dc_dialog, "dialog-drop-cap");
        dc_Ok(dc_dialog);
        Pump();
    }
    Check("Dropped, four lines: the caret's paragraph has it, the status says so", editor.Document.Paragraphs[0].Format.DropCap == new DropCap(DropCapKind.Dropped, 4) &&
          window.FindControl<TextBlock>("StatusText")!.Text == "Drop cap, 4 lines dropped", window.FindControl<TextBlock>("StatusText")!.Text ?? "");
    dc_dialog = dc_Open();
    Check("opened again, it shows the paragraph's", dc_dialog?.FindControl<RadioButton>("DroppedOption")?.IsChecked == true && dc_dialog.FindControl<NumericUpDown>("LinesBox")!.Value == 4);
    if (dc_dialog != null) { dc_dialog.FindControl<RadioButton>("NoneOption")!.IsChecked = true; dc_Ok(dc_dialog); Pump(); }
    Check("None takes it off", editor.Document.Paragraphs[0].Format.DropCap == null);
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one undo puts it back", editor.Document.Paragraphs[0].Format.DropCap != null);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Sorting (49): Table > Sort for a table's rows and for paragraphs.
Console.WriteLine("Sorting (49)");
{
    Fresh("pear\nApple\nfig\nbanana");
    var so_table = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "T_able");
    SortWindow? so_Open()
    {
        so_table.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Sort...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        return window.OwnedWindows.OfType<SortWindow>().LastOrDefault();
    }
    void so_Ok(SortWindow w) => w.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    string so_Texts() => string.Join(" ", editor.Document.Paragraphs.Select(p => p.Text).Where(t => t.Length > 0));

    // Paragraphs: all four selected, sorted by their words.
    editor.SelectAll();
    var so_dialog = so_Open();
    Check("Table > Sort with paragraphs selected: the dialog, by Paragraphs, as text, ascending",
          so_dialog?.FindControl<ComboBox>("Field1")?.SelectedItem as string == "Paragraphs" && so_dialog.FindControl<ComboBox>("Type1")!.SelectedIndex == 0);
    if (so_dialog != null) { Shot(so_dialog, "dialog-sort"); so_Ok(so_dialog); Pump(); }
    Check("sorted, capitals ignored: Apple banana fig pear", so_Texts() == "Apple banana fig pear", so_Texts());
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one undo puts them back", so_Texts() == "pear Apple fig banana", so_Texts());

    // A table with a header row: by its second column, as numbers, descending.
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    editor.InsertTable(4, 2);
    var so_cells = new[] { "Fruit", "Count", "fig", "9", "pear", "30", "apple", "100" };
    var so_region = editor.Document.Tables()[0];
    for (var c = 0; c < 8; c++)
    {
        var at = editor.Document.StartOfParagraph(so_region.Cell(c / 2, c % 2)[0]);
        editor.SetSelection(at, at);
        editor.InsertText(so_cells[c]);
        so_region = editor.Document.Tables()[0];
    }
    var so_first = editor.Document.StartOfParagraph(editor.Document.Tables()[0].Cell(1, 0)[0]);
    editor.SetSelection(so_first, so_first);
    so_dialog = so_Open();
    if (so_dialog != null)
    {
        so_dialog.FindControl<CheckBox>("HeaderBox")!.IsChecked = true;
        Pump();
        Check("with a header row, the columns go by their headings", (so_dialog.FindControl<ComboBox>("Field1")!.ItemsSource as IEnumerable<string>)?.SequenceEqual(new[] { "Fruit", "Count" }) == true);
        so_dialog.FindControl<ComboBox>("Field1")!.SelectedIndex = 1;
        so_dialog.FindControl<ComboBox>("Type1")!.SelectedIndex = 1;
        so_dialog.FindControl<ComboBox>("Order1")!.SelectedIndex = 1;
        so_Ok(so_dialog);
        Pump();
    }
    string so_Rows()
    {
        var table = editor.Document.Tables()[0];
        return string.Join(" / ", Enumerable.Range(0, table.RowCount).Select(r => string.Join(",", Enumerable.Range(0, 2).Select(c => editor.Document.Paragraphs[table.Cell(r, c)[0]].Text))));
    }
    Check("the rows by Count, as numbers, descending, the header kept on top", so_Rows() == "Fruit,Count / apple,100 / pear,30 / fig,9", so_Rows());
    Check("the status says so", window.FindControl<TextBlock>("StatusText")!.Text == "Table rows sorted");
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Paste Special (50): Ctrl+Alt+V lists the clipboard's forms by Word's names; pictures paste too.
Console.WriteLine("Paste Special (50)");
{
    Fresh("Plain and bold words.");
    editor.Focus();
    Pump();
    var ps_clipboard = window.Clipboard!;
    void ps_Settle() { var until = DateTime.Now.AddMilliseconds(300); while (DateTime.Now < until) { Pump(); Thread.Sleep(5); } }
    void ps_Wait(Task task) { var until = DateTime.Now.AddSeconds(5); while (!task.IsCompleted && DateTime.Now < until) { Pump(); Thread.Sleep(1); } }
    void ps_Put(params (string Format, object Data)[] items)
    {
        var data = new Avalonia.Input.DataObject();
        foreach (var (format, value) in items) data.Set(format, value);
        ps_Wait(ps_clipboard.SetDataObjectAsync(data));
    }
    PasteSpecialWindow? ps_Open()
    {
        Press(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Alt);
        ps_Settle();
        return window.OwnedWindows.OfType<PasteSpecialWindow>().LastOrDefault();
    }
    string ps_Forms(PasteSpecialWindow? w) => w == null ? "(no dialog)" : string.Join(", ", (w.FindControl<ListBox>("FormList")!.ItemsSource as IEnumerable<string>)!);
    void ps_Choose(PasteSpecialWindow w, int index)
    {
        w.FindControl<ListBox>("FormList")!.SelectedIndex = index;
        w.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        ps_Settle();
    }
    var ps_edit = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Edit");
    Check("Edit > Paste Special... is on the menu, on Ctrl+Alt+V as in Word",
          ps_edit.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header?.ToString() == "Paste _Special...")?.InputGesture?.ToString() == "Ctrl+Alt+V");

    // #Writer's own copy: its own form, then RTF and the text, as Word lists its own copy's.
    editor.Document = new TextDocument(new[] { new Paragraph(new[] { new Run("Plain and ", CharacterFormat.Default), new Run("bold", CharacterFormat.Default with { Bold = true }), new Run(" words.", CharacterFormat.Default) }, ParagraphFormat.Default) });
    Pump();
    editor.SetSelection(10, 14);
    Press(PhysicalKey.C, RawInputModifiers.Control);
    ps_Settle();
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    var ps_dialog = ps_Open();
    Check("for #Writer's own copy: #Writer Formatted Text, Formatted Text (RTF), Unformatted Text", ps_Forms(ps_dialog) == "#Writer Formatted Text, Formatted Text (RTF), Unformatted Text", ps_Forms(ps_dialog));
    Check("its source is #Writer, and the first form is chosen with its result shown",
          ps_dialog?.FindControl<TextBlock>("SourceText")?.Text == "Source: #Writer" && ps_dialog.FindControl<ListBox>("FormList")!.SelectedIndex == 0 &&
          ps_dialog.FindControl<TextBlock>("ResultText")!.Text!.StartsWith("Inserts the contents of the Clipboard as it was copied"));
    if (ps_dialog != null) { ps_dialog.FindControl<ListBox>("FormList")!.SelectedIndex = 2; Pump(); Shot(ps_dialog, "dialog-paste-special"); ps_Choose(ps_dialog, 2); }
    Check("as Unformatted Text: the word, not bold", editor.Document.GetText() == "Plain and bold words.bold" && !editor.Document.CharacterFormatAt(editor.Document.Length - 2).Bold, editor.Document.GetText());
    Check("the status says how", window.FindControl<TextBlock>("StatusText")!.Text == "Pasted as Unformatted Text");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one undo takes it back", editor.Document.GetText() == "Plain and bold words.");

    // Another program's RTF: Formatted Text (RTF) and Unformatted Text; its formatting kept.
    ps_Put((Avalonia.Input.DataFormats.Text, "Red text"),
           (DocumentEditor.RtfFormat, System.Text.Encoding.ASCII.GetBytes(@"{\rtf1\ansi{\fonttbl{\f0 Georgia;}}\pard\f0\i Red text}")));
    ps_dialog = ps_Open();
    Check("for another program's RTF: Formatted Text (RTF), Unformatted Text, from another program",
          ps_Forms(ps_dialog) == "Formatted Text (RTF), Unformatted Text" && ps_dialog!.FindControl<TextBlock>("SourceText")!.Text == "Source: Another program", ps_Forms(ps_dialog));
    if (ps_dialog != null) ps_Choose(ps_dialog, 0);
    Check("as Formatted Text (RTF): in Georgia, italic", editor.Document.GetText().EndsWith("Red text") && editor.Document.CharacterFormatAt(editor.Document.Length - 2) is { Italic: true, FontFamily: "Georgia" });

    // A picture: a PNG (as a browser or the Snipping Tool gives it).
    var ps_bitmap = new Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(30, 20), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
    var ps_png = new MemoryStream();
    ps_bitmap.Save(ps_png);
    ps_Put(("PNG", ps_png.ToArray()));
    Fresh("");
    editor.Focus();
    ps_dialog = ps_Open();
    Check("for a PNG: Picture (PNG)", ps_Forms(ps_dialog) == "Picture (PNG)", ps_Forms(ps_dialog));
    ps_dialog?.Close();
    ps_Settle();
    Press(PhysicalKey.V, RawInputModifiers.Control);
    ps_Settle();
    var ps_image = editor.Document.ImageAt(0);
    Check("Ctrl+V pastes a picture when that is all there is: 30 x 20 pixels, a PNG", ps_image is { PixelWidth: 30, PixelHeight: 20, Format: "png" }, $"{ps_image?.PixelWidth} x {ps_image?.PixelHeight}");

    // Windows' own bitmap (CF_DIB): a 3 x 2 picture, 24 bits a pixel, rows padded to four bytes.
    var ps_dib = new byte[40 + 24];
    BitConverter.GetBytes(40).CopyTo(ps_dib, 0);
    BitConverter.GetBytes(3).CopyTo(ps_dib, 4);
    BitConverter.GetBytes(2).CopyTo(ps_dib, 8);
    BitConverter.GetBytes((short)1).CopyTo(ps_dib, 12);
    BitConverter.GetBytes((short)24).CopyTo(ps_dib, 14);
    for (var b = 40; b < ps_dib.Length; b++) ps_dib[b] = 0xC0;
    ps_Put(("Unknown_Format_8", ps_dib));
    Fresh("");
    editor.Focus();
    ps_dialog = ps_Open();
    Check("for Windows' bitmap: Device Independent Bitmap", ps_Forms(ps_dialog) == "Device Independent Bitmap", ps_Forms(ps_dialog));
    if (ps_dialog != null) ps_Choose(ps_dialog, 0);
    ps_image = editor.Document.ImageAt(0);
    Check("pasted as a picture, 3 x 2, kept as a PNG", ps_image is { PixelWidth: 3, PixelHeight: 2, Format: "png" }, $"{ps_image?.PixelWidth} x {ps_image?.PixelHeight}");

    // Nothing to paste: no dialog, and the status says why.
    ps_Put(("Something/else", new byte[] { 1, 2, 3 }));
    ps_dialog = ps_Open();
    Check("with nothing #Writer can paste: no dialog, and the status says so",
          ps_dialog == null && window.FindControl<TextBlock>("StatusText")!.Text == "There is nothing on the Clipboard that #Writer can paste");
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Split window (51): View > Split Window, Ctrl+Alt+S; two panes on one document.
Console.WriteLine("Split window (51)");
{
    Fresh("Alpha beta.\nSecond paragraph.");
    var sp_view = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_View");
    MenuItem sp_Item(string header) => sp_view.Items.OfType<MenuItem>().First(m => m.Header?.ToString()?.Trim().TrimStart('✓', '●').Trim() == header);
    void sp_Click(MenuItem item) { item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }
    var sp_upper = window.Panes.Upper;
    sp_upper.SetSelection(12, 12);   // the start of "Second"
    Check("View > Split Window is on the menu, on Ctrl+Alt+S as in Word", sp_Item("Sp_lit Window").InputGesture?.ToString() == "Ctrl+Alt+S");
    Press(PhysicalKey.S, RawInputModifiers.Control | RawInputModifiers.Alt);
    var sp_lower = window.Panes.Lower;
    Check("Ctrl+Alt+S splits the window: a second pane on the same document, its undo the same",
          sp_lower != null && ReferenceEquals(sp_lower.Document, sp_upper.Document) && ReferenceEquals(sp_lower.Undo, sp_upper.Undo));
    Check("the menu shows it split, and the upper pane is still the one worked in",
          sp_Item("Sp_lit Window").Header?.ToString() == "✓ Sp_lit Window" && window.CurrentEditor == sp_upper);
    Check("the lower pane starts with the upper's caret", sp_lower?.Selection == (12, 0));

    // Typing in the lower pane: the text is in both, the upper pane's caret on the same words.
    window.CurrentTab.FocusPane(1);
    Pump();
    Check("clicking into the lower pane makes it the one worked in", window.CurrentEditor == sp_lower);
    sp_lower!.SetSelection(0, 0);
    Type("Zero ");
    Check("typed in the lower pane, the text is in the upper one", sp_upper.Document.GetText().StartsWith("Zero Alpha"));
    Check("the upper pane's caret moved with its words", sp_upper.Selection == (17, 0), sp_upper.Selection.ToString());

    // Undo in the upper pane takes back what the lower pane typed: one history.
    window.CurrentTab.FocusPane(0);
    Pump();
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z in the upper pane takes back the lower pane's typing", sp_upper.Document.GetText() == "Alpha beta.\nSecond paragraph." && sp_lower.Document.GetText() == sp_upper.Document.GetText(),
          sp_upper.Document.GetText());

    // Each pane its own view, as in Word.
    window.CurrentTab.FocusPane(1);
    Pump();
    sp_Click(sp_Item("_Page Layout"));
    Check("Page Layout in the lower pane: the lower in page layout, the upper still in draft",
          sp_lower.ViewMode == EditorViewMode.Page && sp_upper.ViewMode == EditorViewMode.Draft);
    window.CurrentTab.FocusPane(0);
    Pump();
    Check("back in the upper pane, the menu shows its view", sp_Item("_Draft").Header?.ToString() == "● _Draft");
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    Shot(window, "split-window");

    // A long paragraph typed in the upper pane is laid out in the lower one too.
    var sp_before = sp_lower.LinesLaid().Count;
    sp_upper.SetSelection(sp_upper.Document.Length, sp_upper.Document.Length);
    Type(" " + string.Concat(Enumerable.Repeat("words that run on and on across the page ", 12)));
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    Check("text typed in the upper pane is laid out in the lower one", sp_lower.LinesLaid().Count > sp_before, $"{sp_before} -> {sp_lower.LinesLaid().Count}");

    // A setting for the document goes to both panes.
    sp_Click(sp_Item("Formatting M_arks"));
    Check("Formatting Marks shows in both panes", sp_upper.ShowMarks && sp_lower.ShowMarks);
    sp_Click(sp_Item("Formatting M_arks"));

    // A document put in the window: both panes show it.
    window.CurrentEditor.Document = TextDocument.FromText("Another document.");
    Pump();
    Check("a new document put in the tab is in both panes", ReferenceEquals(sp_upper.Document, sp_lower.Document) && sp_lower.Document.GetText() == "Another document.");

    // Removing the split keeps the pane worked in: its caret and view.
    window.CurrentTab.FocusPane(1);
    Pump();
    sp_lower.SetSelection(7, 7);
    Press(PhysicalKey.S, RawInputModifiers.Control | RawInputModifiers.Alt);
    Check("Ctrl+Alt+S again: one pane, the menu unticked", window.Panes.Lower == null && sp_Item("Sp_lit Window").Header?.ToString() == "  Sp_lit Window");
    Check("the pane kept is the one worked in: the lower's caret and page layout", window.CurrentEditor == sp_upper && sp_upper.Selection == (7, 0) && sp_upper.ViewMode == EditorViewMode.Page,
          $"{sp_upper.Selection} {sp_upper.ViewMode}");
    Type("X");
    Check("and typing goes on in it", sp_upper.Document.GetText() == "AnotherX document.");

    // Text mode is one screen: it takes the split away.
    sp_Click(sp_Item("_Draft"));
    Press(PhysicalKey.S, RawInputModifiers.Control | RawInputModifiers.Alt);
    sp_Click(sp_Item("Te_xt Mode"));
    Check("Text Mode removes the split", window.Panes.Lower == null);
    sp_Click(sp_Item("_Draft"));
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Date fields (52): Insert > Date and Time, Alt+Shift+D and Alt+Shift+T, as in Word.
Console.WriteLine("Date fields (52)");
{
    var df_clock = DateFields.Clock;
    DateFields.Clock = () => new DateTime(2026, 11, 15, 14, 23, 14);
    Fresh("Dated: ");
    editor.SetSelection(7, 7);
    var df_insert = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Insert");
    DateTimeWindow? df_Open()
    {
        df_insert.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Date and T_ime...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        return window.OwnedWindows.OfType<DateTimeWindow>().LastOrDefault();
    }
    void df_Ok(DateTimeWindow w) { w.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() }); Pump(); }
    string df_Shown() => CrossReferences.PlainText(editor.Document, null);

    var df_dialog = df_Open();
    var df_list = df_dialog?.FindControl<ListBox>("FormatList")?.ItemsSource as IEnumerable<string>;
    Check("Insert > Date and Time lists Word's formats, as today shows in each",
          df_list?.Take(3).SequenceEqual(new[] { "11/15/2026", "Sunday, November 15, 2026", "November 15, 2026" }) == true && df_list.Count() == 17 && df_list.Last() == "14:23:14",
          df_list == null ? "(no dialog)" : string.Join(" | ", df_list.Take(3)));
    if (df_dialog != null)
    {
        df_dialog.FindControl<ListBox>("FormatList")!.SelectedIndex = 1;
        Check("Update automatically is off to begin with, as Word's", df_dialog.FindControl<CheckBox>("UpdateBox")!.IsChecked == false);
        Shot(df_dialog, "dialog-date-time");
        df_Ok(df_dialog);
    }
    Check("not updated automatically: the date as text", df_Shown() == "Dated: Sunday, November 15, 2026" && !editor.Document.Paragraphs[0].Runs.Any(r => r.IsDateField), df_Shown());
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("one undo takes it away", editor.Document.GetText() == "Dated: ");

    // Updated automatically: a DATE field, the date it shows worked out as it is laid out.
    editor.SetSelection(7, 7);
    df_dialog = df_Open();
    if (df_dialog != null)
    {
        df_dialog.FindControl<ListBox>("FormatList")!.SelectedIndex = 4;
        df_dialog.FindControl<CheckBox>("UpdateBox")!.IsChecked = true;
        df_Ok(df_dialog);
    }
    var df_field = editor.Document.Paragraphs[0].Runs.LastOrDefault()?.DateField;
    Check("Update automatically: a DATE field in Word's picture, one character", df_field == new DateFieldContent(DateFieldKind.Date, "yyyy-MM-dd") && editor.Document.Length == 8);
    Check("it shows the date, and the status bar says so", df_Shown() == "Dated: 2026-11-15" && window.FindControl<TextBlock>("StatusText")!.Text == "Date field: 2026-11-15, kept up to date", df_Shown());
    DateFields.Clock = () => new DateTime(2027, 1, 2, 9, 5, 0);
    editor.UpdateDateFields();
    Check("a day later, updated: the new date", df_Shown() == "Dated: 2027-01-02", df_Shown());
    df_dialog = df_Open();
    Check("the dialog remembers the last choice, as Word's", df_dialog?.FindControl<ListBox>("FormatList")!.SelectedIndex == 4 && df_dialog.FindControl<CheckBox>("UpdateBox")!.IsChecked == true);
    df_dialog?.Close();
    Pump();

    // Which date: when the document was created, from its properties.
    editor.Document.Properties = new DocumentProperties { Created = new DateTime(2024, 3, 3, 9, 30, 0) };
    df_dialog = df_Open();
    if (df_dialog != null)
    {
        df_dialog.FindControl<ComboBox>("KindBox")!.SelectedIndex = 1;
        Pump();
        Check("for when the document was created, the list shows that date", (df_dialog.FindControl<ListBox>("FormatList")!.ItemsSource as IEnumerable<string>)!.First() == "3/3/2024");
        df_dialog.Close();
        Pump();
    }

    // Alt+Shift+D and Alt+Shift+T: Word's date and time fields.
    Fresh("");
    Press(PhysicalKey.D, RawInputModifiers.Alt | RawInputModifiers.Shift);
    Type(" at ");
    Press(PhysicalKey.T, RawInputModifiers.Alt | RawInputModifiers.Shift);
    var df_fields = editor.Document.Paragraphs[0].Runs.Where(r => r.IsDateField).Select(r => r.DateField!.FieldInstruction).ToList();
    Check("Alt+Shift+D and Alt+Shift+T: DATE and TIME fields, as Word's", df_fields.SequenceEqual(new[] { "DATE \\@ \"M/d/yyyy\"", "TIME \\@ \"h:mm am/pm\"" }), string.Join(" | ", df_fields));
    Check("showing the date and the time", df_Shown() == "1/2/2027 at 9:05 AM", df_Shown());
    Shot(window, "date-fields");
    double df_X(int at) { editor.SetSelection(at, at); Pump(); return ((Rect)typeof(DocumentEditor).GetMethod("CaretRect", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!).X; }
    // At the paragraph's end, after the time field: the caret after it, where it would be with a letter after it.
    var df_end = editor.Document.Length;
    var df_atEnd = df_X(df_end);
    var df_fieldStart = df_X(df_end - 1);
    editor.SetSelection(df_end, df_end);
    Type("!");
    var df_beforeBang = df_X(df_end);
    Check("the caret at the end, after a field, is after it, not before it", df_atEnd > df_fieldStart + 20 && Math.Abs(df_atEnd - df_beforeBang) < 1,
          $"field at {df_fieldStart:0}, end {df_atEnd:0}, before a letter typed after {df_beforeBang:0}");
    DateFields.Clock = df_clock;
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Watermarks and page borders (53): Insert > Watermark, File > Page Borders.
Console.WriteLine("Watermarks and page borders (53)");
{
    Fresh("A report with a watermark behind it.");
    var wm_menu = (string top) => menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == top);
    T? wm_Open<T>(string top, string item) where T : Window
    {
        wm_menu(top).Items.OfType<MenuItem>().First(m => m.Header?.ToString() == item).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        return window.OwnedWindows.OfType<T>().LastOrDefault();
    }
    void wm_Ok(Window w) { w.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() }); Pump(); }
    IReadOnlyList<(bool Watermark, Rect Border)> wm_Drawn()
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Pump();
        return (IReadOnlyList<(bool, Rect)>)typeof(DocumentEditor).GetMethod("PageBackgroundsForTesting", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!;
    }

    var wm_dialog = wm_Open<WatermarkWindow>("_Insert", "Watermar_k...");
    Check("Insert > Watermark: Word's Printed Watermark, No watermark chosen", wm_dialog?.FindControl<RadioButton>("NoneOption")?.IsChecked == true);
    if (wm_dialog != null)
    {
        wm_dialog.FindControl<RadioButton>("TextOption")!.IsChecked = true;
        wm_dialog.FindControl<AutoCompleteBox>("WordsBox")!.Text = "CONFIDENTIAL";
        Pump();
        Check("Word's words offered, Auto size, silver, semitransparent, diagonal",
              (wm_dialog.FindControl<AutoCompleteBox>("WordsBox")!.ItemsSource as IEnumerable<string>)!.Contains("DO NOT COPY") &&
              wm_dialog.FindControl<ComboBox>("SizeBox")!.SelectedItem as string == "Auto" && wm_dialog.FindControl<ComboBox>("ColourBox")!.SelectedItem as string == "Silver" &&
              wm_dialog.FindControl<CheckBox>("SemiBox")!.IsChecked == true && wm_dialog.FindControl<RadioButton>("DiagonalOption")!.IsChecked == true);
        Shot(wm_dialog, "dialog-watermark");
        wm_Ok(wm_dialog);
    }
    Check("the watermark is on the section, and page layout is shown to see it",
          editor.Document.FinalSection.Watermark is { Text: "CONFIDENTIAL", Kind: WatermarkKind.Text } && editor.ViewMode == EditorViewMode.Page);
    Check("drawn on the page", wm_Drawn() is { Count: > 0 } drawn && drawn[0].Watermark);
    Check("the status says so", window.FindControl<TextBlock>("StatusText")!.Text == "Watermark “CONFIDENTIAL” on every page");

    // A page border: Box, from the page's edge, Word's half point and 24 points.
    var wm_borders = wm_Open<PageBordersWindow>("_File", "Page _Borders...");
    Check("File > Page Borders: None to begin with, Word's ½ pt, 24 points from the edge of the page",
          wm_borders?.FindControl<RadioButton>("NoneOption")?.IsChecked == true && wm_borders.FindControl<ComboBox>("WidthBox")!.SelectedItem as string == "½ pt" &&
          wm_borders.FindControl<NumericUpDown>("TopMargin")!.Value == 24 && wm_borders.FindControl<RadioButton>("EdgeOption")!.IsChecked == true);
    if (wm_borders != null)
    {
        wm_borders.FindControl<RadioButton>("BoxOption")!.IsChecked = true;
        Pump();
        Check("Box rules all four sides", new[] { "TopBox", "BottomBox", "LeftBox", "RightBox" }.All(n => wm_borders.FindControl<CheckBox>(n)!.IsChecked == true));
        wm_borders.FindControl<CheckBox>("LeftBox")!.IsChecked = false;
        Pump();
        Check("a side turned off makes it Custom", wm_borders.FindControl<RadioButton>("CustomOption")!.IsChecked == true);
        wm_borders.FindControl<CheckBox>("LeftBox")!.IsChecked = true;
        wm_borders.FindControl<ComboBox>("StyleBox")!.SelectedIndex = 1;
        Pump();
        Shot(wm_borders, "dialog-page-borders");
        wm_Ok(wm_borders);
    }
    var wm_border = editor.Document.FinalSection.PageBorder;
    Check("a double box round the page, from its edge", wm_border is { Edges: BoxEdges.All, Style: BorderStyle.Double, FromText: false, Top: 24 });
    var wm_page = wm_Drawn();
    Check("drawn 24 points in from the paper's edges: 564 by 744 points on a letter page", wm_page.Count > 0 && Math.Abs(wm_page[0].Border.Width / wm_page[0].Border.Height - 564.0 / 744) < 0.005, wm_page.Count > 0 ? wm_page[0].Border.ToString() : "");
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    Shot(window, "watermark-page");

    // One undo each, the border first.
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z takes the border off, the watermark kept", editor.Document.FinalSection.PageBorder == null && editor.Document.FinalSection.Watermark != null);
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("and again, the watermark", editor.Document.FinalSection.Watermark == null);

    // No watermark: the dialog takes one off.
    editor.SetWatermark(new Watermark { Text = "DRAFT" });
    wm_dialog = wm_Open<WatermarkWindow>("_Insert", "Watermar_k...");
    Check("the dialog shows the watermark there", wm_dialog?.FindControl<RadioButton>("TextOption")?.IsChecked == true && wm_dialog.FindControl<AutoCompleteBox>("WordsBox")!.Text == "DRAFT");
    if (wm_dialog != null)
    {
        wm_dialog.FindControl<RadioButton>("NoneOption")!.IsChecked = true;
        wm_Ok(wm_dialog);
    }
    Check("No watermark takes it off", editor.Document.FinalSection.Watermark == null && window.FindControl<TextBlock>("StatusText")!.Text == "Watermark taken off");

    // A picture watermark, washed out, under a page border: drawn, and nothing after it faded or turned.
    var wm_bitmap = new Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(200, 100), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
    using (var wm_lock = wm_bitmap.Lock())
    {
        var wm_pixels = new int[200 * 100];
        for (var i = 0; i < wm_pixels.Length; i++) wm_pixels[i] = unchecked((int)0xFF2060C0);
        System.Runtime.InteropServices.Marshal.Copy(wm_pixels, 0, wm_lock.Address, wm_pixels.Length);
    }
    var wm_png = new MemoryStream();
    wm_bitmap.Save(wm_png);
    editor.SetWatermark(new Watermark { Kind = WatermarkKind.Picture, Picture = new ImageContent { Data = Convert.ToBase64String(wm_png.ToArray()), Format = "png", PixelWidth = 200, PixelHeight = 100, Width = 150, Height = 75 } });
    editor.SetPageBorder(new PageBorder(), wholeDocument: true);
    Check("a picture watermark is drawn on the page", wm_Drawn() is { Count: > 0 } wm_pictured && wm_pictured[0].Watermark);
    Shot(window, "watermark-picture-page");
    // Draft view shows neither, as Word's.
    editor.SetWatermark(new Watermark { Text = "DRAFT" });
    editor.ViewMode = EditorViewMode.Draft;
    Check("draft view draws no page, so neither", wm_Drawn().Count == 0);
    editor.ViewMode = EditorViewMode.Page;
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Line numbers (54): Format > Paragraph > Line Numbers, and Suppress Line Numbers.
Console.WriteLine("Line numbers (54)");
{
    Fresh("First line.\nSecond line.\n\nFourth line.\nFifth line.\nSixth line.");
    var ln_paragraph = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "F_ormat").Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "P_aragraph");
    MenuItem ln_Item(string header) => ln_paragraph.Items.OfType<MenuItem>().First(m => m.Header?.ToString()?.Trim().TrimStart('✓').Trim() == header);
    void ln_Click(MenuItem item) { item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }
    string ln_Shown()
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Pump();
        var marks = (System.Collections.IEnumerable)typeof(DocumentEditor).GetMethod("LineNumbersForTesting", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!;
        return string.Join(" ", marks.Cast<object>().Select(m => ((ValueTuple<int, int, double, double>)m).Item2));
    }

    ln_Click(ln_Item("_Line Numbers..."));
    var ln_dialog = window.OwnedWindows.OfType<LineNumbersWindow>().LastOrDefault();
    Check("Format > Paragraph > Line Numbers: Word's dialog, off, from 1, Auto, by 1, each page",
          ln_dialog?.FindControl<CheckBox>("AddBox")?.IsChecked == false && ln_dialog.FindControl<NumericUpDown>("StartBox")!.Value == 1 &&
          ln_dialog.FindControl<ComboBox>("DistanceBox")!.SelectedItem as string == "Auto" && ln_dialog.FindControl<NumericUpDown>("CountBox")!.Value == 1 &&
          ln_dialog.FindControl<RadioButton>("PageOption")!.IsChecked == true);
    if (ln_dialog != null)
    {
        ln_dialog.FindControl<CheckBox>("AddBox")!.IsChecked = true;
        Pump();
        Shot(ln_dialog, "dialog-line-numbers");
        ln_dialog.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(ln_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("numbering on: page layout shown, every line numbered, the blank one too", editor.ViewMode == EditorViewMode.Page && ln_Shown() == "1 2 3 4 5 6", ln_Shown());
    Check("the status says so", window.FindControl<TextBlock>("StatusText")!.Text == "Line numbers from 1, restarting each page");

    // Suppress Line Numbers on the second paragraph: not numbered, nor counted.
    editor.SetSelection(13, 13);
    Pump();
    ln_Click(ln_Item("S_uppress Line Numbers"));
    Check("Suppress Line Numbers: that paragraph neither numbered nor counted", ln_Shown() == "1 2 3 4 5" && editor.Document.Paragraphs[1].Format.SuppressLineNumbers, ln_Shown());
    Check("the menu ticks it", ln_Item("S_uppress Line Numbers").Header?.ToString() == "✓ S_uppress Line Numbers");
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    Shot(window, "line-numbers-page");
    var ln_marks = (System.Collections.IEnumerable)typeof(DocumentEditor).GetMethod("LineNumbersForTesting", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!;
    var ln_first = (ValueTuple<int, int, double, double>)ln_marks.Cast<object>().First();
    editor.SetSelection(12, 12);   // the start of the second paragraph: the text's left edge
    Pump();
    var ln_rect = (Rect)typeof(DocumentEditor).GetMethod("CaretRect", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!;
    Check("drawn in the margin, their right edge a quarter inch (24 DIPs at 100%) left of the text", Math.Abs(ln_rect.X - ln_first.Item3 - 24) < 1, $"{ln_rect.X - ln_first.Item3:0.0}");

    // Count by 2, restarting each section; undo puts each page back.
    editor.SetLineNumbers(new LineNumbering { CountBy = 2 }, wholeDocument: true);
    Check("count by 2: every second number shown", ln_Shown() == "2 4", ln_Shown());
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z: by 1 again", ln_Shown() == "1 2 3 4 5", ln_Shown());

    // Draft view shows none, as Word's.
    editor.ViewMode = EditorViewMode.Draft;
    Check("draft view: no line numbers", ln_Shown() == "");
    editor.ViewMode = EditorViewMode.Page;

    // Off again through the dialog.
    ln_Click(ln_Item("_Line Numbers..."));
    ln_dialog = window.OwnedWindows.OfType<LineNumbersWindow>().LastOrDefault();
    if (ln_dialog != null)
    {
        Check("the dialog shows them on", ln_dialog.FindControl<CheckBox>("AddBox")!.IsChecked == true);
        ln_dialog.FindControl<CheckBox>("AddBox")!.IsChecked = false;
        ln_dialog.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(ln_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("Add line numbering unticked: none", ln_Shown() == "" && editor.Document.FinalSection.LineNumbers == null);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Hyphenation (55): Tools > Hyphenation; Ctrl+- and Ctrl+Shift+-, as in Word.
Console.WriteLine("Hyphenation (55)");
{
    Fresh("Extraordinary circumstances notwithstanding, the administration's comprehensive reorganization necessitated considerable " +
          "experimentation, unquestionably complicating international communications and characteristically overwhelming departmental representatives.");
    editor.ApplyParagraphFormat(f => f with { Alignment = ParagraphAlignment.Justify });
    var hy_tools = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Tools");
    List<string> hy_Ends() => ((IEnumerable<string>)typeof(DocumentEditor).GetMethod("HyphenatedForTesting", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!).ToList();
    Check("off to begin with, as Word's: no word broken", hy_Ends().Count == 0);

    hy_tools.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Hyphenation...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var hy_dialog = window.OwnedWindows.OfType<HyphenationWindow>().LastOrDefault();
    Check("Tools > Hyphenation: Word's options, automatic off, capitals on, a quarter-inch zone, no limit",
          hy_dialog?.FindControl<CheckBox>("AutoBox")?.IsChecked == false && hy_dialog.FindControl<CheckBox>("CapsBox")!.IsChecked == true &&
          hy_dialog.FindControl<TextBox>("ZoneBox")!.Text == "0.25\"" && hy_dialog.FindControl<ComboBox>("LimitBox")!.SelectedItem as string == "No limit",
          hy_dialog?.FindControl<TextBox>("ZoneBox")?.Text ?? "(no dialog)");
    if (hy_dialog != null)
    {
        hy_dialog.FindControl<CheckBox>("AutoBox")!.IsChecked = true;
        Pump();
        Shot(hy_dialog, "dialog-hyphenation");
        hy_dialog.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(hy_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    var hy_ends = hy_Ends();
    Check("Automatically hyphenate: words broken at line ends, the text unchanged",
          hy_ends.Count > 0 && editor.Document.Hyphenation.Automatic && !editor.Document.GetText().Contains('-'), string.Join(" | ", hy_ends.Select(e => e.Split(' ').Last())));
    Check("the status says so", window.FindControl<TextBlock>("StatusText")!.Text == "Automatic hyphenation on: words are broken at the ends of lines");
    Check("it is the document's, so it is saved and marks it changed", window.CurrentTab.Modified);
    Shot(window, "hyphenation-page");

    // The Paragraph dialog's Don't hyphenate.
    editor.ApplyParagraphFormat(f => f with { NoHyphenation = true });
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    Check("Don't hyphenate on the paragraph: none broken", hy_Ends().Count == 0);
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    Check("undone: broken again", hy_Ends().Count > 0);

    // Ctrl+- and Ctrl+Shift+-: an optional hyphen and a non-breaking one, as in Word.
    Fresh("extraordinary well");
    editor.SetSelection(5, 5);
    Press(PhysicalKey.Minus, RawInputModifiers.Control);
    Check("Ctrl+- puts in an optional hyphen", editor.Document.GetText() == "extra­ordinary well");
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    Press(PhysicalKey.Minus, RawInputModifiers.Control | RawInputModifiers.Shift);
    Type("known");
    Check("Ctrl+Shift+- a hyphen no line ends at", editor.Document.GetText() == "extra­ordinary well‑known");
    var hy_zoom = editor.Zoom;
    Press(PhysicalKey.NumPadSubtract, RawInputModifiers.Control);
    Check("zooming out is Ctrl and the keypad's -, as zooming in is its +", editor.Zoom < hy_zoom);
    window.Execute(AppCommand.ZoomReset);
    Pump();
    var hy_view = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_View");
    Check("the menu says so", hy_view.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Zoom _Out").InputGesture?.ToString() == "Ctrl+Subtract");
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// OpenDocument (56): .odt opened, saved and exported through the window.
Console.WriteLine("OpenDocument (56)");
{
    var od_file = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_File");
    Check("File > Export as OpenDocument is on the menu", od_file.Items.OfType<MenuItem>().Any(m => m.Header?.ToString() == "Export as OpenDo_cument..."));

    // Written by the exporter, opened by the window: it is read as OpenDocument, whatever else it might look like.
    var od_source = new TextDocument(new[]
    {
        new Paragraph(new[] { new Run("A heading") }, ParagraphFormat.Default with { StyleName = "Heading 1" }),
        new Paragraph(new[] { new Run("Plain and "), new Run("bold", CharacterFormat.Default with { Bold = true }), new Run(".") }),
    });
    var od_path = Path.Combine(sandbox, "garden.odt");
    ExportHelper.ExportToOdt(od_source, od_path, "garden.odt");
    var od_open = (Task<bool>)typeof(MainWindow).GetMethod("OpenPathAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, new object?[] { od_path })!;
    PumpUntil(() => od_open.IsCompleted);
    editor = window.CurrentEditor;
    Check("an .odt opens: its heading and its bold word", od_open.Result && editor.Document.Paragraphs[0].Format.StyleName == "Heading 1" &&
          editor.Document.Paragraphs[1].Runs.Any(r => r.Text == "bold" && r.Format.Bold), editor.Document.GetText());
    Check("the tab is the file's", window.CurrentTab.Name == "garden.odt");

    // Saved back as the file it came from: an .odt, once the format is agreed to, as for Word's and RTF.
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    Type(" More.");
    window.CurrentTab.FormatConfirmed = true;
    var od_save = (Task)typeof(MainWindow).GetMethod("WriteDocumentAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, new object?[] { od_path })!;
    PumpUntil(() => od_save.IsCompleted);
    var od_back = SharpWriter.Import.OdtImporter.Read(File.ReadAllBytes(od_path));
    Check("saved as an .odt again, the edit in it", SharpWriter.Import.OdtImporter.LooksLikeOdt(File.ReadAllBytes(od_path)) && od_back.Paragraphs[1].Text == "Plain and bold. More.",
          od_back.Paragraphs.Count > 1 ? od_back.Paragraphs[1].Text : "");
    Check("its kind is known by its name", typeof(MainWindow).GetMethod("KindForPath", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object?[] { "x.odt" })!.ToString() == "Odt");
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// The thesaurus (59): Tools > Thesaurus and Shift+F7, as in Word; a synonym chosen and put in.
Console.WriteLine("The thesaurus (59)");
{
    var th_tools = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Tools");
    Check("Tools > Thesaurus, Shift+F7", th_tools.Items.OfType<MenuItem>().Any(m => m.Header?.ToString() == "Th_esaurus..." && m.InputGesture?.ToString() == "Shift+F7"));
    SharpWriter.Model.Thesaurus.Shared.Wait();
    Fresh("A happy dog.");
    editor.SetSelection(5, 5);
    Press(PhysicalKey.F7, RawInputModifiers.Shift);
    Pump();
    var th_dialog = window.OwnedWindows.OfType<ThesaurusWindow>().LastOrDefault();
    Check("Shift+F7 looks up the word at the caret", th_dialog?.FindControl<TextBox>("LookedUpBox")?.Text == "happy", th_dialog?.FindControl<TextBox>("LookedUpBox")?.Text ?? "(no dialog)");
    if (th_dialog != null)
    {
        var th_meanings = th_dialog.FindControl<ListBox>("MeaningList")!;
        var th_synonyms = th_dialog.FindControl<ListBox>("SynonymList")!;
        Check("its meanings, the first chosen, and the antonyms last", th_meanings.Items[0] as string == "cheerful (adj.)" && th_meanings.Items[^1] as string == ThesaurusWindow.AntonymsItem &&
              th_meanings.SelectedIndex == 0, string.Join(" | ", th_meanings.Items.OfType<string>()));
        Check("the first meaning's synonyms, the first in Replace with", th_synonyms.Items.OfType<string>().Contains("glad") &&
              th_dialog.FindControl<TextBox>("ReplaceBox")!.Text == "cheerful", th_dialog.FindControl<TextBox>("ReplaceBox")!.Text ?? "");
        th_meanings.SelectedIndex = th_meanings.ItemCount - 1;
        Pump();
        Check("Antonyms: unhappy", th_synonyms.Items.OfType<string>().SequenceEqual(new[] { "unhappy" }));
        th_meanings.SelectedIndex = 0;
        th_synonyms.SelectedItem = "glad";
        Pump();
        Shot(th_dialog, "dialog-thesaurus");
        // Look Up follows the word in Replace with; Previous comes back.
        th_dialog.GetType().GetMethod("OnLookUp", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(th_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        Check("Look Up: glad looked up", th_dialog.FindControl<TextBox>("LookedUpBox")!.Text == "glad" && th_dialog.FindControl<Button>("PreviousButton")!.IsEnabled);
        th_dialog.GetType().GetMethod("OnPrevious", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(th_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        Check("Previous: back to happy", th_dialog.FindControl<TextBox>("LookedUpBox")!.Text == "happy");
        th_synonyms.SelectedItem = "glad";
        Pump();
        th_dialog.GetType().GetMethod("OnReplace", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(th_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("Replace: the word replaced", editor.Document.GetText() == "A glad dog.", editor.Document.GetText());
    Check("the status says so", window.FindControl<TextBlock>("StatusText")!.Text == "\"happy\" replaced with \"glad\"", window.FindControl<TextBlock>("StatusText")!.Text ?? "");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z puts happy back", editor.Document.GetText() == "A happy dog.");

    // A word it does not have: words near it.
    Fresh("A zzyzx dog.");
    editor.SetSelection(4, 4);
    th_tools.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Th_esaurus...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    th_dialog = window.OwnedWindows.OfType<ThesaurusWindow>().LastOrDefault();
    Check("a word it lacks: Not found, an alphabetical list", th_dialog?.FindControl<TextBlock>("MeaningsLabel")?.Text == "Not found." &&
          th_dialog.FindControl<ListBox>("SynonymList")!.ItemCount > 0);
    th_dialog?.Close();
    Pump();
    window.CurrentTab.Modified = false;

    // On the text screen: the same, as a text dialog, each synonym a line under its meaning.
    var th_view = editor.ViewMode;
    View(EditorViewMode.Draft);
    Fresh("A happy dog.");
    editor.SetSelection(5, 5);
    View(EditorViewMode.Text);
    Press(PhysicalKey.F7, RawInputModifiers.Shift);
    PumpUntil(() => Top() != null);
    var th_box = Top();
    var th_lines = th_box?.Controls.OfType<SharpWriter.TextMode.TextList>().FirstOrDefault();
    Check("on the text screen: a text dialog, the meanings with their synonyms under them", th_box?.Title == "Thesaurus" &&
          th_lines?.Selected == 1, th_box?.Title ?? "none");
    Shot(window, "screen-thesaurus");
    Press(PhysicalKey.Enter);
    PumpUntil(() => Top() == null);
    Check("and Enter puts in the synonym chosen", editor.Document.GetText() == "A cheerful dog.", editor.Document.GetText());
    View(EditorViewMode.Draft);
    View(th_view);
    window.CurrentTab.Modified = false;
}

// Citations (58): Insert > Citations and Bibliography: a source made, cited, the style changed, the bibliography, a .docx round trip.
Console.WriteLine("Citations and the bibliography (58)");
{
    var ci_insert = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Insert");
    var ci_menu = ci_insert.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header?.ToString() == "Citations and Biblio_graphy");
    Check("Insert > Citations and Bibliography: Insert Citation, Edit Citation, Manage Sources, Style, Bibliography",
          ci_menu != null && ci_menu.Items.OfType<MenuItem>().Select(m => m.Header?.ToString()).SequenceEqual(new[] { "_Insert Citation...", "_Edit Citation...", "_Manage Sources...", "_Style", "_Bibliography" }));
    MenuItem Ci(string header) => ci_menu!.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == header);
    Fresh("Gardens grow.");
    editor.SetSelection(editor.Document.Length - 1, editor.Document.Length - 1);

    // Insert Citation: the Sources dialog, New for a source of one's own, then cite it with a page.
    Ci("_Insert Citation...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    var ci_sources = window.OwnedWindows.OfType<SourcesWindow>().LastOrDefault();
    Check("Insert Citation opens the sources, APA to begin with as Word's, none yet", ci_sources != null &&
          ci_sources.FindControl<ComboBox>("StyleBox")!.SelectedIndex == (int)CitationStyle.Apa && ci_sources.FindControl<ListBox>("SourceList")!.ItemCount == 0);
    if (ci_sources != null)
    {
        ci_sources.GetType().GetMethod("OnNew", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(ci_sources, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
        var ci_source = ci_sources.OwnedWindows.OfType<SourceWindow>().LastOrDefault();
        Check("New: Create Source, a book to begin with", ci_source?.FindControl<ComboBox>("TypeBox")?.SelectedIndex == (int)SourceType.Book);
        if (ci_source != null)
        {
            TextBox ci_Field(string label)
            {
                var grid = ci_source.FindControl<Grid>("FieldsGrid")!;
                var at = grid.Children.OfType<TextBlock>().First(t => t.Text == label + ":");
                return grid.Children.OfType<TextBox>().First(b => Grid.GetRow(b) == Grid.GetRow(at));
            }
            ci_Field("Author").Text = "Smith, John A.";
            ci_Field("Title").Text = "The Art of Gardening";
            ci_Field("Year").Text = "2019";
            ci_Field("City").Text = "London";
            ci_Field("Publisher").Text = "Green Press";
            Shot(ci_source, "dialog-source");
            ci_source.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(ci_source, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
            Pump();
        }
        Check("the source listed, its tag made as Word makes it", ci_sources.FindControl<ListBox>("SourceList")!.ItemCount == 1 &&
              (ci_sources.FindControl<ListBox>("SourceList")!.Items[0] as string)?.EndsWith("[Smi19]") == true);
        ci_sources.FindControl<ListBox>("SourceList")!.SelectedIndex = 0;
        ci_sources.FindControl<TextBox>("PagesBox")!.Text = "23";
        Pump();
        Check("it previews the citation", ci_sources.FindControl<TextBlock>("PreviewText")!.Text == "It will show: (Smith, 2019, p. 23)", ci_sources.FindControl<TextBlock>("PreviewText")!.Text ?? "");
        Shot(ci_sources, "dialog-sources");
        ci_sources.GetType().GetMethod("OnInsert", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(ci_sources, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("cited at the caret, the source the document's", editor.Document.Sources.Count == 1 &&
          editor.Document.Paragraphs[0].Runs.Any(r => r.Citation == new CitationContent("Smi19", "23")));
    Check("the status says what it shows", window.FindControl<TextBlock>("StatusText")!.Text == "Cited Smi19: (Smith, 2019, p. 23)", window.FindControl<TextBlock>("StatusText")!.Text ?? "");

    // Style: MLA, ticked.
    var ci_style = Ci("_Style");
    ci_style.Items.OfType<MenuItem>().First(m => m.Tag as string == "Mla").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    window.GetType().GetMethod("OnCitationStyleMenuOpened", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, new object?[] { ci_style, new Avalonia.Interactivity.RoutedEventArgs() });
    Check("Style > MLA: the document's, and ticked", editor.Document.CitationStyle == CitationStyle.Mla &&
          ci_style.Items.OfType<MenuItem>().Single(m => m.IsChecked).Tag as string == "Mla");
    Check("the citation shows MLA's (Smith 23)", Citations.Shown(editor.Document, editor.Document.Paragraphs[0].Runs.First(r => r.IsCitation).Citation!) == "(Smith 23)");

    // Bibliography: at the end, a heading and the entries.
    editor.SetSelection(editor.Document.Length, editor.Document.Length);
    Press(PhysicalKey.Enter);
    Ci("_Bibliography").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Pump();
    var ci_rows = editor.BibliographyRowsLaid();
    Check("Bibliography: a heading and the source's entry in MLA's form", editor.Document.Paragraphs.Any(p => p.Text == "Bibliography") &&
          ci_rows.Count == 1 && string.Join(" ", ci_rows[0].Lines) == "Smith, John A. *The Art of Gardening*. London: Green Press, 2019.", ci_rows.Count > 0 ? string.Join(" / ", ci_rows[0].Lines) : "(none)");
    Shot(window, "citations-page");

    // Saved as .docx and opened again: the source, the style, the citation and the bibliography.
    var ci_path = Path.Combine(sandbox, "cited.docx");
    window.CurrentTab.FormatConfirmed = true;
    var ci_save = (Task)typeof(MainWindow).GetMethod("WriteDocumentAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, new object?[] { ci_path })!;
    PumpUntil(() => ci_save.IsCompleted);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    var ci_open = (Task<bool>)typeof(MainWindow).GetMethod("OpenPathAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, new object?[] { ci_path })!;
    PumpUntil(() => ci_open.IsCompleted);
    editor = window.CurrentEditor;
    Check("the .docx opened again: its source, MLA, the citation and the bibliography", ci_open.Result && editor.Document.Sources.Count == 1 &&
          editor.Document.CitationStyle == CitationStyle.Mla && editor.Document.Paragraphs.Any(p => p.Runs.Any(r => r.IsCitation)) &&
          editor.Document.Paragraphs.Any(p => p.Runs.Any(r => r.IsBibliography)));
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Web pages (57): Export as Web Page, and a page saved as .html opening again whole.
Console.WriteLine("Web pages (57)");
{
    var wp_file = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_File");
    Check("File > Export as Web Page is on the menu", wp_file.Items.OfType<MenuItem>().Any(m => m.Header?.ToString() == "Export as Web Pa_ge..."));
    Fresh("A heading\nPlain and bold.");
    editor.SetSelection(0, 0);
    editor.ApplyStyle("Heading 1");
    Pump();
    editor.SetSelection(20, 24);
    Press(PhysicalKey.B, RawInputModifiers.Control);
    var wp_path = Path.Combine(sandbox, "garden.html");
    window.CurrentTab.FormatConfirmed = true;
    var wp_save = (Task)typeof(MainWindow).GetMethod("WriteDocumentAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, new object?[] { wp_path })!;
    PumpUntil(() => wp_save.IsCompleted);
    var wp_html = File.ReadAllText(wp_path);
    Check("saved as .html: a web page, its heading an h1, the bold word bold", wp_html.StartsWith("<!DOCTYPE html>") && wp_html.Contains("<h1 id=\"a-heading\"") && wp_html.Contains("<b>bold</b>"));
    Check("and the document kept in it", HtmlWriter.Embedded(wp_html) != null);
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    var wp_open = (Task<bool>)typeof(MainWindow).GetMethod("OpenPathAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, new object?[] { wp_path })!;
    PumpUntil(() => wp_open.IsCompleted);
    editor = window.CurrentEditor;
    Check("opened again: the document as it was, heading and bold", wp_open.Result && editor.Document.Paragraphs[0].Format.StyleName == "Heading 1" &&
          editor.Document.Paragraphs[1].Runs.Any(r => r.Text == "bold" && r.Format.Bold), editor.Document.GetText());
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();

    // Another program's page: its text, as before (there is no reader of other pages' formatting).
    var wp_other = Path.Combine(sandbox, "other.html");
    File.WriteAllText(wp_other, "<html><body><p>Someone else's page.</p></body></html>");
    wp_open = (Task<bool>)typeof(MainWindow).GetMethod("OpenPathAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, new object?[] { wp_other })!;
    PumpUntil(() => wp_open.IsCompleted);
    editor = window.CurrentEditor;
    Check("another program's page opens as its text, as it did", wp_open.Result && editor.Document.GetText().Contains("Someone else's page."));
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Columns in draft view: a hint");
// =========================================================================
{
    var ch_status = window.FindControl<TextBlock>("StatusText")!;
    var ch_template = Templates.BuiltIn.First(t => t.Name == "5e Adventure");
    var ch_start = typeof(MainWindow).GetMethod("StartFromTemplate", Priv, new[] { typeof(DocumentTemplate) })!;

    // In draft view: the template starts, and the status bar says it is in two columns.
    View(EditorViewMode.Draft);
    ch_start.Invoke(window, new object[] { ch_template });
    Pump();
    editor = window.CurrentEditor;
    Check("a two-column template started in draft view: the status bar says so, and where to see them",
          ch_status.Text?.Contains("It is in two columns: draft view runs them as one; View ▸ Page Layout shows them") == true, ch_status.Text ?? "");

    // In page layout view: no need.
    View(EditorViewMode.Page);
    ch_start.Invoke(window, new object[] { ch_template });
    Pump();
    editor = window.CurrentEditor;
    Check("in page layout view, no hint", ch_status.Text?.Contains("columns") == false, ch_status.Text ?? "");

    // Switching to draft view with it open: the hint again.
    View(EditorViewMode.Draft);
    Check("switching to draft view with it open: the hint", ch_status.Text?.StartsWith("Draft view. It is in two columns") == true, ch_status.Text ?? "");

    // An ordinary one-column document: no hint.
    window.Execute(AppCommand.New);
    Pump();
    editor = window.CurrentEditor;
    View(EditorViewMode.Page);
    View(EditorViewMode.Draft);
    Check("one column: no hint", ch_status.Text == "Draft view", ch_status.Text ?? "");

    foreach (var t in window.Tabs) t.Modified = false;
    while (window.Tabs.Count > 1) { window.Execute(AppCommand.CloseDocument); Pump(); }
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("A list in a table cell (35)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    var cl_table = TableOperations.BuildTable(41, 1, 2, CharacterFormat.Default).Paragraphs.ToList();
    var cl_cells = cl_table.Where(p => p.Format.InTable).ToList();
    editor.Document = new TextDocument(new[] { new Paragraph("Tools:") }
        .Concat(new[] { new Paragraph("Spade", CharacterFormat.Default, cl_cells[0].Format), new Paragraph("Rake", CharacterFormat.Default, cl_cells[0].Format),
                        new Paragraph("Dig", CharacterFormat.Default, cl_cells[1].Format) })
        .Append(new Paragraph("After.")).ToList());
    editor.Focus();
    View(EditorViewMode.Page);

    // The two lines of the first cell selected, Format > Bullets.
    var cl_start = editor.Document.StartOfParagraph(1);
    editor.SetSelection(cl_start, editor.Document.StartOfParagraph(2) + 4);
    Pump();
    typeof(MainWindow).GetMethod("OnBulletList", Priv)!.Invoke(window, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    Pump();
    Check("Bullets in a cell make its lines a list, the cell beside it untouched",
          editor.Document.Paragraphs[1].Format.List == ListKind.Bullet && editor.Document.Paragraphs[2].Format.List == ListKind.Bullet &&
          !editor.Document.Paragraphs[3].Format.IsList && editor.Document.Paragraphs[1].Format.InTable,
          string.Join(", ", editor.Document.Paragraphs.Select(p => p.Format.List)));
    Shot(window, "cell-list");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z takes it back", !editor.Document.Paragraphs[1].Format.IsList);
    View(EditorViewMode.Draft);

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// =========================================================================
Console.WriteLine("Odd- and even-page section breaks (27)");
// =========================================================================
{
    window.Execute(AppCommand.New);
    Pump();
    editor.Focus();
    Pump();
    var status = window.FindControl<TextBlock>("StatusText")!;
    window.KeyTextInput("One.");
    Pump();
    var insert = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Insert");
    var breaks = insert.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "Section _Break");
    var kinds = breaks.Items.OfType<MenuItem>().Select(m => m.Header?.ToString()).ToList();
    Check("Insert > Section Break offers Next Page, Continuous, Odd Page and Even Page",
          kinds.SequenceEqual(new[] { "_Next Page", "_Continuous", "_Odd Page", "_Even Page" }), string.Join(", ", kinds));
    breaks.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Odd Page").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Pump();
    window.KeyTextInput("Two.");
    Pump();
    var sections = editor.Document.Sections();
    Check("Odd Page: the next section starts on an odd page, and the status bar says so",
          sections.Count == 2 && sections[1].Start == SectionStart.OddPage && status.Text == "Section break (odd page) inserted",
          $"{sections.Count} sections, {sections.Last().Start}; {status.Text}");
    View(EditorViewMode.Page);
    Check("in page view the section is on page 3, page 2 left blank", editor.PageCount == 3, $"{editor.PageCount} pages");
    Shot(window, "section-odd-page");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z takes the break back", editor.Document.Sections().Count == 1, $"{editor.Document.Sections().Count} sections");
    View(EditorViewMode.Draft);

    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;
}

// Envelopes and labels (60): Tools > Envelopes and Labels; an envelope added and changed, labels as a new document, printing.
Console.WriteLine("Envelopes and labels (60)");
{
    var el_tools = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "_Tools");
    MenuItem El(string header) => el_tools.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == header);
    Check("Tools > Envelopes..., Labels...", el_tools.Items.OfType<MenuItem>().Count(m => m.Header?.ToString() is "E_nvelopes..." or "_Labels...") == 2);
    void ElInvoke(Window dialog, string handler) =>
        dialog.GetType().GetMethod(handler, Priv)!.Invoke(dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    EnvelopesWindow? OpenEnvelopes(string header)
    {
        El(header).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        return window.OwnedWindows.OfType<EnvelopesWindow>().LastOrDefault();
    }

    View(EditorViewMode.Page);
    Fresh("Dear Jane,\nThe letter.");
    var el_dialog = OpenEnvelopes("E_nvelopes...");
    Check("Envelopes: the Envelopes tab, Add to Document, Size 10", el_dialog?.FindControl<TabControl>("Tabs")?.SelectedIndex == 0 &&
          el_dialog.FindControl<Button>("AddButton")!.Content as string == "_Add to Document" &&
          el_dialog.FindControl<ComboBox>("SizeBox")!.SelectedItem as string == "Size 10 (4 1/8 x 9 1/2 in)");
    if (el_dialog != null)
    {
        el_dialog.FindControl<TextBox>("DeliveryBox")!.Text = "Jane Smith\r\n123 Main Street\r\nSpringfield, IL 62701";
        el_dialog.FindControl<TextBox>("ReturnBox")!.Text = "A. Sender\r\n1 Elm Road\r\nOakville, CA 94000";
        Shot(el_dialog, "dialog-envelopes");
        ElInvoke(el_dialog, "OnAdd");
        Pump();
    }
    var el_paragraphs = editor.Document.Paragraphs;
    Check("Add to Document: the envelope first, a section of its own", Envelopes.Find(el_paragraphs) == (0, 6) &&
          el_paragraphs[3].Text == "Jane Smith" && el_paragraphs[7].Text == "Dear Jane,", string.Join(" | ", el_paragraphs.Select(p => p.Text)));
    Check("on a Size 10 page, numbered 0, the letter on page 1", editor.PageCount == 2 &&
          editor.Document.Sections()[0].Format.Setup.PageWidth == 684 && editor.Document.Sections()[0].Format.PageNumberStart == 0, $"{editor.PageCount} pages");
    Check("the status says so", window.FindControl<TextBlock>("StatusText")!.Text!.StartsWith("Envelope added"), window.FindControl<TextBlock>("StatusText")!.Text ?? "");
    Shot(window, "envelope-added");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z takes it away in one step", editor.Document.GetText() == "Dear Jane,\nThe letter." && !editor.Document.Styles.Contains(Envelopes.AddressStyle),
          editor.Document.GetText());
    Press(PhysicalKey.Y, RawInputModifiers.Control);

    // Again: Change Document, the addresses as they are, the return address remembered.
    el_dialog = OpenEnvelopes("E_nvelopes...");
    Check("a document with an envelope: Change Document, its addresses shown", el_dialog?.FindControl<Button>("AddButton")?.Content as string == "_Change Document" &&
          el_dialog.FindControl<TextBox>("DeliveryBox")!.Text!.Replace("\r\n", "\n") == "Jane Smith\n123 Main Street\nSpringfield, IL 62701" &&
          el_dialog.FindControl<TextBox>("ReturnBox")!.Text!.StartsWith("A. Sender"));
    if (el_dialog != null)
    {
        el_dialog.FindControl<TextBox>("DeliveryBox")!.Text = "Bob Brown\r\nElsewhere";
        el_dialog.FindControl<ComboBox>("SizeBox")!.SelectedIndex = EnvelopeSize.Standard.ToList().FindIndex(s => s.Name == "DL");
        el_dialog.FindControl<TextBox>("DeliveryLeftBox")!.Text = "nowhere";
        ElInvoke(el_dialog, "OnAdd");
        Pump();
        Check("a place that is no distance: said, and the dialog stays", el_dialog.IsVisible && el_dialog.FindControl<TextBlock>("EnvelopeNote")!.Text!.Contains("Auto"));
        el_dialog.FindControl<TextBox>("DeliveryLeftBox")!.Text = "Auto";
        ElInvoke(el_dialog, "OnAdd");
        Pump();
    }
    Check("Change Document: the one envelope, changed", Envelopes.Find(editor.Document.Paragraphs) == (0, 5) && editor.Document.Paragraphs[3].Text == "Bob Brown" &&
          Math.Abs(editor.Document.Sections()[0].Format.Setup.PageWidth - 623.7) < 0.1 && editor.Document.Paragraphs.Count(p => p.Text == "Dear Jane,") == 1);

    // Print: the envelope alone, through the Print dialog.
    var el_printed = new List<TextDocument>();
    window.PrintDocument = (document, job) => { el_printed.Add(document); return 1; };
    el_dialog = OpenEnvelopes("E_nvelopes...");
    if (el_dialog != null) { ElInvoke(el_dialog, "OnPrint"); Pump(); }
    var el_print = window.OwnedWindows.OfType<PrintDialogWindow>().LastOrDefault();
    Check("Print: the Print dialog, one page", el_print != null);
    if (el_print != null) { ElInvoke(el_print, "OnPrint"); Pump(); }
    Check("and the envelope printed alone, on its own paper", el_printed.Count == 1 && el_printed[0].PageSetup.PageWidth > 600 &&
          el_printed[0].Paragraphs.Any(p => p.Text == "Bob Brown") && !el_printed[0].Paragraphs.Any(p => p.Text == "Dear Jane,"));
    window.CurrentTab.Modified = false;

    // The selection is the delivery address.
    Fresh("Jane Smith\nMain Street\nDear Jane,");
    editor.SetSelection(0, "Jane Smith\nMain Street".Length);
    el_dialog = OpenEnvelopes("E_nvelopes...");
    Check("a selection is the delivery address", el_dialog?.FindControl<TextBox>("DeliveryBox")?.Text?.Replace("\r\n", "\n") == "Jane Smith\nMain Street");
    Check("and the return address is the one given last", el_dialog?.FindControl<TextBox>("ReturnBox")?.Text?.Replace("\r\n", "\n") == "A. Sender\n1 Elm Road\nOakville, CA 94000");
    el_dialog?.Close();
    Pump();

    // Labels: the Labels tab, the selection as the text, a sheet as a new document.
    var el_tabs = window.Tabs.Count;
    el_dialog = OpenEnvelopes("_Labels...");
    Check("Labels: the Labels tab, New Document, 5160 to begin with", el_dialog?.FindControl<TabControl>("Tabs")?.SelectedIndex == 1 &&
          el_dialog.FindControl<Button>("AddButton")!.Content as string == "_New Document" && el_dialog.FindControl<ComboBox>("ProductBox")!.SelectedIndex == 0 &&
          el_dialog.FindControl<TextBox>("LabelTextBox")!.Text!.StartsWith("Jane Smith"));
    if (el_dialog != null)
    {
        var products = el_dialog.FindControl<ComboBox>("ProductBox")!;
        products.SelectedIndex = LabelProduct.Products.ToList().FindIndex(p => p.Number == "L7163");
        Pump();
        Check("a product chosen shows its details", el_dialog.FindControl<TextBox>("HeightBox")!.Text == Measurement.Inches(108) &&
              el_dialog.FindControl<TextBox>("AcrossBox")!.Text == "2" && el_dialog.FindControl<ComboBox>("PaperBox")!.SelectedIndex == 1);
        el_dialog.FindControl<TextBox>("AcrossBox")!.Text = "1";
        Pump();
        Check("a detail changed makes a custom label", products.SelectedIndex == LabelProduct.Products.Count);
        products.SelectedIndex = 0;
        Pump();
        el_dialog.FindControl<RadioButton>("SingleOption")!.IsChecked = true;
        el_dialog.FindControl<NumericUpDown>("RowBox")!.Value = 11;
        ElInvoke(el_dialog, "OnAdd");
        Pump();
        Check("a single label past the sheet: said, and the dialog stays", el_dialog.IsVisible && el_dialog.FindControl<TextBlock>("LabelNote")!.Text!.Contains("10 rows"));
        el_dialog.FindControl<RadioButton>("FullOption")!.IsChecked = true;
        Shot(el_dialog, "dialog-labels");
        ElInvoke(el_dialog, "OnAdd");
        Pump();
    }
    editor = window.CurrentEditor;
    var el_table = editor.Document.Tables().FirstOrDefault();
    Check("New Document: a new tab, a sheet of 30 labels in a table of exact rows", window.Tabs.Count == el_tabs + 1 && el_table?.RowCount == 10 &&
          el_table.ColumnCount == 5 && editor.Document.Paragraphs.Count(p => p.Text == "Jane Smith") == 30 && el_table.Format.RowHeights.All(h => h == -72));
    Check("on one page", editor.PageCount == 1, $"{editor.PageCount} pages");
    Shot(window, "labels-document");
    window.CurrentTab.Modified = false;
    window.Execute(AppCommand.CloseDocument);
    Pump();
    editor = window.CurrentEditor;

    // On the text screen: a text dialog, each address line a field.
    View(EditorViewMode.Draft);
    Fresh("Letter.");
    View(EditorViewMode.Text);
    El("E_nvelopes...").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    PumpUntil(() => Top() != null);
    var el_box = Top();
    var el_fields = el_box?.Controls.OfType<SharpWriter.TextMode.TextField>().ToList();
    Check("on the text screen: Envelopes, the address a line a field", el_box?.Title == "Envelopes" && el_fields?.Count == 7);
    if (el_fields is { Count: 7 }) { el_fields[0].Text = "Ann Lee"; el_fields[1].Text = "2 Oak Lane"; }
    Shot(window, "screen-envelopes");
    Press(PhysicalKey.Enter);
    PumpUntil(() => Top() == null);
    Check("and Enter adds the envelope", editor.Document.Paragraphs.Any(p => p.Text == "Ann Lee" && p.Format.StyleName == Envelopes.AddressStyle));
    View(EditorViewMode.Draft);
    View(EditorViewMode.Page);
    window.PrintDocument = (document, job) => DocumentPrinter.Print(document, job);
    window.CurrentTab.Modified = false;
}

// Convert and AutoFit (61): Table > Convert > Text to Table and Table to Text, Table > AutoFit.
Console.WriteLine("Convert and AutoFit (61)");
{
    var status = window.FindControl<TextBlock>("StatusText")!;
    var cv_table = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "T_able");
    MenuItem Sub(string header) => cv_table.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == header);
    MenuItem Item(string parent, string header) => Sub(parent).Items.OfType<MenuItem>().First(m => m.Header?.ToString() == header);
    Check("Table > Convert: Text to Table, Table to Text; Table > AutoFit: Contents, Window, Fixed Column Width",
          Sub("Con_vert").Items.OfType<MenuItem>().Select(m => m.Header?.ToString()).SequenceEqual(new[] { "_Text to Table...", "Table to Te_xt..." }) &&
          Sub("Auto_Fit").Items.OfType<MenuItem>().Select(m => m.Header?.ToString()).SequenceEqual(new[] { "AutoFit _Contents", "AutoFit _Window", "_Fixed Column Width" }));
    void Click(MenuItem item) { item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }
    void Ok(Window dialog) { dialog.GetType().GetMethod("OnOk", Priv)!.Invoke(dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() }); Pump(); }

    View(EditorViewMode.Page);
    Fresh("Name\tCrop\tYield\nAda\tBeans\t12\nBob\tKale\nAfter.");
    editor.SetSelection(0, editor.Document.StartOfParagraph(2) + 3);
    Click(Item("Con_vert", "_Text to Table..."));
    var cv_dialog = window.OwnedWindows.OfType<ConvertTableWindow>().LastOrDefault();
    Check("Text to Table: Word's guess, tabs and 3 columns, 3 rows, fixed widths",
          cv_dialog?.FindControl<RadioButton>("TabsOption")?.IsChecked == true && cv_dialog.FindControl<NumericUpDown>("ColumnsBox")!.Value == 3 &&
          cv_dialog.FindControl<TextBlock>("RowsText")!.Text == "3" && cv_dialog.FindControl<RadioButton>("FixedOption")!.IsChecked == true);
    if (cv_dialog != null)
    {
        cv_dialog.FindControl<RadioButton>("ParagraphsOption")!.IsChecked = true;
        Pump();
        Check("Paragraphs instead: one column, a row each", cv_dialog.FindControl<NumericUpDown>("ColumnsBox")!.Value == 1 && cv_dialog.FindControl<TextBlock>("RowsText")!.Text == "3");
        cv_dialog.FindControl<RadioButton>("TabsOption")!.IsChecked = true;
        cv_dialog.FindControl<RadioButton>("ContentsOption")!.IsChecked = true;
        Pump();
        Shot(cv_dialog, "dialog-text-to-table");
        Ok(cv_dialog);
    }
    var cv_region = editor.Document.Tables().FirstOrDefault();
    Check("OK: a table of 3 by 3, fitted to its contents", cv_region is { RowCount: 3, ColumnCount: 3 } && cv_region.Format.Fit == TableFit.Contents &&
          editor.Document.Paragraphs[^1].Text == "After." && status.Text!.StartsWith("Converted to a table of 3 rows and 3 columns"), status.Text ?? "");
    Shot(window, "table-converted");
    Click(Item("Auto_Fit", "AutoFit _Window"));
    Check("AutoFit Window", editor.CurrentTable?.Format.Fit == TableFit.Window && status.Text!.StartsWith("AutoFit to window"));
    Click(Item("Auto_Fit", "_Fixed Column Width"));
    Check("Fixed Column Width", editor.CurrentTable?.Format.Fit == TableFit.Fixed);
    Click(Item("Con_vert", "Table to Te_xt..."));
    cv_dialog = window.OwnedWindows.OfType<ConvertTableWindow>().LastOrDefault();
    Check("Table to Text: Separate text with, tabs first", cv_dialog?.FindControl<TextBlock>("SeparateLabel")?.Text == "Separate text with" &&
          cv_dialog.FindControl<RadioButton>("TabsOption")!.IsChecked == true && !cv_dialog.FindControl<StackPanel>("SizePanel")!.IsVisible);
    if (cv_dialog != null) { Shot(cv_dialog, "dialog-table-to-text"); Ok(cv_dialog); }
    Check("OK: the lines again, tabbed", !editor.Document.Tables().Any() && editor.Document.Paragraphs[0].Text == "Name\tCrop\tYield" && editor.Document.Paragraphs[2].Text == "Bob\tKale\t",
          string.Join(" | ", editor.Document.Paragraphs.Select(p => p.Text)));
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z: the table back", editor.Document.Tables().Count() == 1);

    // On the text screen.
    View(EditorViewMode.Draft);
    Fresh("a,b,c\nd,e");
    editor.SetSelection(0, editor.Document.Length);
    View(EditorViewMode.Text);
    Click(Item("Con_vert", "_Text to Table..."));
    PumpUntil(() => Top() != null);
    var cv_box = Top();
    Check("on the text screen: a text dialog", cv_box?.Title == "Convert Text to Table");
    if (cv_box?.Controls.OfType<SharpWriter.TextMode.TextRadioGroup>().LastOrDefault() is { } cv_cut)
    {
        cv_cut.GetType().GetProperty("Selected")!.SetValue(cv_cut, 2);   // Commas
    }
    Shot(window, "screen-text-to-table");
    Press(PhysicalKey.Enter);
    PumpUntil(() => Top() == null);
    Check("and Enter: commas, 3 columns", editor.Document.Tables().FirstOrDefault() is { RowCount: 2, ColumnCount: 3 },
          $"{editor.Document.Tables().FirstOrDefault()?.RowCount}x{editor.Document.Tables().FirstOrDefault()?.ColumnCount}");
    View(EditorViewMode.Draft);
    View(EditorViewMode.Page);
    window.CurrentTab.Modified = false;
}

// Table styles (61.2): Table > Table Styles, a style chosen and its options, Clear, the text screen.
Console.WriteLine("Table styles (61.2)");
{
    var status = window.FindControl<TextBlock>("StatusText")!;
    var ts_item = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "T_able").Items.OfType<MenuItem>().FirstOrDefault(m => m.Header?.ToString() == "Table St_yles...");
    Check("Table > Table Styles...", ts_item != null);
    void Open() { ts_item!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }
    void Invoke61(Window dialog, string handler) { dialog.GetType().GetMethod(handler, Priv)!.Invoke(dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() }); Pump(); }

    View(EditorViewMode.Page);
    Fresh("Region\tJan\tFeb\nEast\t7\t5\nWest\t6\t4\nAfter.");
    editor.SetSelection(0, editor.Document.StartOfParagraph(2) + 3);
    editor.ConvertTextToTable(TableSeparator.Tabs, '-', 3, TableFit.Fixed);
    Open();
    var ts_dialog = window.OwnedWindows.OfType<TableStylesWindow>().LastOrDefault();
    var ts_list = ts_dialog?.FindControl<ListBox>("StyleList");
    Check("the dialog: Word's gallery, its options as Word's defaults", ts_list?.ItemCount == 105 && ts_dialog!.FindControl<CheckBox>("HeaderBox")!.IsChecked == true &&
          ts_dialog.FindControl<CheckBox>("BandedRowsBox")!.IsChecked == true && ts_dialog.FindControl<CheckBox>("FirstColumnBox")!.IsChecked == true &&
          ts_dialog.FindControl<CheckBox>("TotalBox")!.IsChecked == false, $"{ts_list?.ItemCount}");
    if (ts_dialog != null)
    {
        ts_list!.SelectedItem = "Grid Table 4 - Accent 1";
        ts_dialog.FindControl<CheckBox>("TotalBox")!.IsChecked = true;
        Pump();
        Check("the preview follows the style chosen", ts_dialog.FindControl<TableStylePreview>("Preview")!.Style?.Name == "Grid Table 4 - Accent 1" &&
              ts_dialog.FindControl<TableStylePreview>("Preview")!.Look.TotalRow);
        Shot(ts_dialog, "dialog-table-styles");
        Invoke61(ts_dialog, "OnOk");
    }
    var ts_format = editor.CurrentTable?.Format;
    Check("OK: the table in the style, a total row too", ts_format?.StyleName == "Grid Table 4 - Accent 1" && ts_format.ShownLook.TotalRow && status.Text == "Table style: Grid Table 4 - Accent 1",
          $"{ts_format?.StyleName}; {status.Text}");
    Shot(window, "table-styled");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z: no style again", editor.CurrentTable?.Format.StyleName == null);
    Press(PhysicalKey.Y, RawInputModifiers.Control);
    Open();
    ts_dialog = window.OwnedWindows.OfType<TableStylesWindow>().LastOrDefault();
    Check("opened again: its style chosen", ts_dialog?.FindControl<ListBox>("StyleList")?.SelectedItem as string == "Grid Table 4 - Accent 1" &&
          ts_dialog.FindControl<CheckBox>("TotalBox")!.IsChecked == true);
    if (ts_dialog != null) Invoke61(ts_dialog, "OnClear");
    Check("Clear: the style gone", editor.CurrentTable?.Format.StyleName == null && status.Text!.StartsWith("Table style cleared"));

    // On the text screen.
    View(EditorViewMode.Draft);
    View(EditorViewMode.Text);
    Open();
    PumpUntil(() => Top() != null);
    var ts_box = Top();
    Check("on the text screen: a text dialog, the gallery a list", ts_box?.Title == "Table Styles" && ts_box.Controls.OfType<SharpWriter.TextMode.TextList>().FirstOrDefault()?.Items.Count == 105);
    Shot(window, "screen-table-styles");
    Press(PhysicalKey.Enter);
    PumpUntil(() => Top() == null);
    Check("and Enter: the first, Table Grid", editor.CurrentTable?.Format.StyleName == "Table Grid");
    View(EditorViewMode.Draft);
    View(EditorViewMode.Page);
    window.CurrentTab.Modified = false;
}

// Table formulas (61.3): Table > Formula and Update Formulas.
Console.WriteLine("Table formulas (61.3)");
{
    var status = window.FindControl<TextBlock>("StatusText")!;
    var tf_table = menu.Items.OfType<MenuItem>().First(m => m.Header?.ToString() == "T_able");
    MenuItem? Item(string header) => tf_table.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header?.ToString() == header);
    Check("Table > Formula..., Update Formulas", Item("Form_ula...") != null && Item("Upda_te Formulas") != null);
    void Click(string header) { Item(header)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }

    View(EditorViewMode.Page);
    Fresh("Jan\n7\n5\nx\nAfter.");
    editor.SetSelection(0, editor.Document.StartOfParagraph(3) + 1);
    editor.ConvertTextToTable(TableSeparator.Paragraphs, '-', 1, TableFit.Fixed);
    var last = editor.Document.StartOfParagraph(4);   // the cell under 7 and 5, holding "x"
    editor.SetSelection(last, last + 1);
    Click("Form_ula...");
    var tf_dialog = window.OwnedWindows.OfType<FormulaWindow>().LastOrDefault();
    Check("the dialog: Word's guess, =SUM(ABOVE), and what it will show", tf_dialog?.FindControl<TextBox>("FormulaBox")?.Text == "=SUM(ABOVE)" &&
          tf_dialog.FindControl<TextBlock>("ResultText")!.Text == "Shows: 12", tf_dialog?.FindControl<TextBlock>("ResultText")?.Text ?? "none");
    if (tf_dialog != null)
    {
        tf_dialog.FindControl<ComboBox>("PictureBox")!.SelectedItem = "0.00";
        tf_dialog.FindControl<ComboBox>("FunctionBox")!.SelectedItem = "ROUND";
        Pump();
        Check("Paste function: ROUND() at the end, the format followed", tf_dialog.FindControl<TextBox>("FormulaBox")!.Text == "=SUM(ABOVE)ROUND()");
        tf_dialog.FindControl<TextBox>("FormulaBox")!.Text = "=SUM(ABOVE)";
        Pump();
        Shot(tf_dialog, "dialog-formula");
        tf_dialog.GetType().GetMethod("OnOk", Priv)!.Invoke(tf_dialog, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
        Pump();
    }
    Check("OK: the field in the cell, showing 12.00", editor.Document.Paragraphs[4].Runs.Single().DateField is { Kind: DateFieldKind.Formula, Formula: "SUM(ABOVE)", Result: "12.00" } &&
          status.Text!.StartsWith("Formula =SUM(ABOVE): 12.00"), status.Text ?? "");
    Shot(window, "table-formula");

    // A number changed: the field keeps its result until it is updated, as Word's.
    var seven = editor.Document.StartOfParagraph(2);
    editor.SetSelection(seven, seven + 1);
    window.KeyTextInput("9");
    Pump();
    Check("a number changed: the field as it was", editor.Document.Paragraphs[4].Runs.Single().DateField?.Result == "12.00");
    Click("Upda_te Formulas");
    Check("Update Formulas: worked out again", editor.Document.Paragraphs[4].Runs.Single().DateField?.Result == "14.00" && status.Text == "Formulas updated");
    Press(PhysicalKey.Z, RawInputModifiers.Control);
    Check("Ctrl+Z: the old result", editor.Document.Paragraphs[4].Runs.Single().DateField?.Result == "12.00");
    Press(PhysicalKey.Y, RawInputModifiers.Control);
    Click("Upda_te Formulas");
    Check("again: up to date", status.Text == "The formulas are up to date");
    window.CurrentTab.Modified = false;
}

// Word's Find (62.1): wildcards, special characters, Match prefix and suffix, the Special list.
Console.WriteLine("Word's Find: wildcards and special characters (62.1)");
{
    View(EditorViewMode.Draft);
    Fresh("cattle and battle. The cat sat.");
    editor.SetSelection(0, 0);
    Press(PhysicalKey.H, RawInputModifiers.Control);
    Pump();
    var wf = window.OwnedWindows.OfType<FindReplaceWindow>().LastOrDefault();
    Check("Find and Replace: Use wildcards, Match prefix, Match suffix, Special", wf?.FindControl<CheckBox>("WildcardsBox") != null &&
          wf.FindControl<CheckBox>("PrefixBox") != null && wf.FindControl<CheckBox>("SuffixBox") != null && wf.FindControl<Button>("SpecialButton") != null);
    if (wf != null)
    {
        void Do(string handler) { typeof(FindReplaceWindow).GetMethod(handler, Priv)!.Invoke(wf, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() }); Pump(); }
        var findBox = wf.FindControl<TextBox>("FindBox")!;
        var replaceBox = wf.FindControl<TextBox>("ReplaceBox")!;
        var result = wf.FindControl<TextBlock>("ResultText")!;
        wf.FindControl<CheckBox>("WildcardsBox")!.IsChecked = true;
        Pump();
        Check("with wildcards, Match case and Whole word greyed, as Word's", !wf.FindControl<CheckBox>("MatchCaseBox")!.IsEnabled && !wf.FindControl<CheckBox>("WholeWordBox")!.IsEnabled);
        findBox.Text = "(?)(attle)";
        replaceBox.Text = @"\2-\1";
        Pump();
        Check("a wildcard search counted", result.Text == "2 matches.", result.Text ?? "");
        Do("OnReplaceAll");
        Check("Replace All with Word's groups: \\2-\\1", editor.Text == "attle-c and attle-b. The cat sat.", editor.Text);
        Shot(wf, "find-wildcards");
        editor.PerformUndo();
        wf.FindControl<CheckBox>("WildcardsBox")!.IsChecked = false;

        // Special: ^p into Replace with, the box last typed in.
        findBox.Text = ". ";
        replaceBox.Focus();
        Pump();
        replaceBox.Text = "";
        wf.InsertSpecial("^p");
        Pump();
        Check("Special puts its code in the box last typed in", replaceBox.Text == "^p" && findBox.Text == ". ");
        replaceBox.Text = ".^p";
        Do("OnReplaceAll");
        Check("Replace All with ^p: a new paragraph", editor.Document.Paragraphs.Count == 2 && editor.Document.Paragraphs[1].Text == "The cat sat.", string.Join(" | ", editor.Document.Paragraphs.Select(p => p.Text)));
        editor.PerformUndo();

        // Match prefix: "cat" at a word's start only.
        findBox.Text = "at";
        replaceBox.Text = "";
        wf.FindControl<CheckBox>("SuffixBox")!.IsChecked = true;
        Pump();
        Check("Match suffix: at the end of cat and sat only", result.Text == "2 matches.", result.Text ?? "");
        wf.FindControl<CheckBox>("SuffixBox")!.IsChecked = false;
        findBox.Text = "^$at";
        Pump();
        Check("^$: any letter before at", result.Text == "4 matches.", result.Text ?? "");
        findBox.Text = "^m";
        Pump();
        Check("^m said not to be a character", result.Text!.Contains("page break is not a character"), result.Text ?? "");
        var prefsOf = (Preferences)typeof(MainWindow).GetField("_prefs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        Check("the options remembered", !prefsOf.FindWildcards && !prefsOf.FindSuffix);
        wf.Close();
        Pump();
    }
    window.CurrentTab.Modified = false;
    View(EditorViewMode.Page);
}

// Find and Replace with formatting (62.2): Format..., No Formatting, formatting alone, Replace giving it.
Console.WriteLine("Find and Replace with formatting (62.2)");
{
    View(EditorViewMode.Draft);
    Fresh("A cat, a bold cat, a cat.");
    editor.SetSelection(9, 17);                  // "bold cat"
    editor.ApplyCharacterFormat(f => f with { Bold = true });
    editor.SetSelection(0, 0);
    Press(PhysicalKey.H, RawInputModifiers.Control);
    Pump();
    var ff = window.OwnedWindows.OfType<FindReplaceWindow>().LastOrDefault();
    Check("Find and Replace: Format..., No Formatting", ff?.FindControl<Button>("FormatButton") != null && ff.FindControl<Button>("NoFormattingButton") != null);
    if (ff != null)
    {
        void Do(string handler) { typeof(FindReplaceWindow).GetMethod(handler, Priv)!.Invoke(ff, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() }); Pump(); }
        var findBox = ff.FindControl<TextBox>("FindBox")!;
        var replaceBox = ff.FindControl<TextBox>("ReplaceBox")!;
        var result = ff.FindControl<TextBlock>("ResultText")!;
        foreach (var name in new[] { "WildcardsBox", "PrefixBox", "SuffixBox", "RegexBox", "MatchCaseBox", "WholeWordBox" }) ff.FindControl<CheckBox>(name)!.IsChecked = false;

        // The dialog for Find's formatting: bold.
        findBox.Focus();
        Pump();
        Do("OnFormat");
        var fmt = ff.OwnedWindows.OfType<FindFormatWindow>().LastOrDefault();
        Check("Format... opens Find Format, every box grey to begin with", fmt?.Title == "Find Format" && fmt.FindControl<CheckBox>("BoldBox")!.IsChecked == null);
        if (fmt != null)
        {
            fmt.FindControl<CheckBox>("BoldBox")!.IsChecked = true;
            Shot(fmt, "dialog-find-format");
            fmt.GetType().GetMethod("OnOk", Priv)!.Invoke(fmt, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
            Pump();
        }
        Check("the formatting said under the boxes", ff.FindControl<TextBlock>("FindFormatText")!.Text == "Find format: Font: Bold", ff.FindControl<TextBlock>("FindFormatText")!.Text ?? "");
        findBox.Text = "cat";
        Pump();
        Check("cat in bold: one of three", result.Text == "1 match.", result.Text ?? "");
        findBox.Text = "";
        Pump();
        Check("bold alone: its one stretch", result.Text == "1 match.", result.Text ?? "");
        Do("OnFindNext");
        Check("Find Next selects it", editor.Selection == (9, 8), editor.Selection.ToString());

        // Replace with formatting, nothing typed: the bold text made italic and not bold.
        ff.SetFormat(replacing: true, new FindFormat { Bold = false, Italic = true });
        Shot(ff, "find-formatting");
        Do("OnReplaceAll");
        var runs = editor.Document.Paragraphs[0].Runs;
        Check("Replace All: the words kept, given the formatting", editor.Text == "A cat, a bold cat, a cat." &&
              runs.Any(r => r.Text == "bold cat" && r.Format.Italic && !r.Format.Bold), string.Join(" | ", runs.Select(r => $"{r.Text}:{(r.Format.Bold ? "b" : "")}{(r.Format.Italic ? "i" : "")}")));
        editor.PerformUndo();
        Check("one undo, bold again", editor.Document.Paragraphs[0].Runs.Any(r => r.Text == "bold cat" && r.Format.Bold));

        // Words and formatting: each cat, of any formatting, becomes a dog in red.
        ff.SetFormat(replacing: false, null);
        ff.SetFormat(replacing: true, new FindFormat { Foreground = "#FF0000" });
        findBox.Text = "cat";
        replaceBox.Text = "dog";
        Do("OnReplaceAll");
        Check("Replace All: dog for cat, in red", editor.Text == "A dog, a bold dog, a dog." &&
              editor.Document.Paragraphs[0].Runs.Where(r => r.Text.Contains("dog")).All(r => r.Format.Foreground == "#FF0000"));
        editor.PerformUndo();
        replaceBox.Focus();
        Pump();
        Do("OnNoFormatting");
        Check("No Formatting: Replace's taken away", ff.FindControl<TextBlock>("ReplaceFormatText")!.Text == "");
        replaceBox.Text = "";
        ff.Close();
        Pump();
    }
    window.CurrentTab.Modified = false;
    View(EditorViewMode.Page);
}

// Find in footnotes and endnotes (62.3): counted, Find Next into a note, Replace All through them, one undo.
Console.WriteLine("Find in footnotes and endnotes (62.3)");
{
    View(EditorViewMode.Draft);
    editor.Document = new TextDocument(new[]
    {
        new Paragraph(new[] { new Run("A cat"), Run.ForNote(NoteContent.FromText(NoteKind.Footnote, "The cat is grey.")), new Run(" sat.") }),
    });
    editor.SetSelection(0, 0);
    Pump();
    Press(PhysicalKey.H, RawInputModifiers.Control);
    Pump();
    var fn = window.OwnedWindows.OfType<FindReplaceWindow>().LastOrDefault();
    if (fn != null)
    {
        void Do(string handler) { typeof(FindReplaceWindow).GetMethod(handler, Priv)!.Invoke(fn, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() }); Pump(); }
        var result = fn.FindControl<TextBlock>("ResultText")!;
        fn.SetFormat(false, null);
        fn.SetFormat(true, null);
        fn.FindControl<TextBox>("FindBox")!.Text = "cat";
        Pump();
        Check("the count says how many are in notes", result.Text == "2 matches (1 in notes).", result.Text ?? "");
        Do("OnFindNext");
        Do("OnFindNext");
        Check("Find Next goes on into the footnote, its mark selected", editor.Selection == (5, 1) && result.Text == "In footnote 1: “The cat is grey.”.", $"{editor.Selection} {result.Text}");
        fn.FindControl<TextBox>("ReplaceBox")!.Text = "dog";
        Do("OnReplaceAll");
        var note = editor.Document.Notes().Single().Note;
        Check("Replace All: the footnote too", editor.Text.StartsWith("A dog") && note.Text == "The dog is grey." && result.Text == "Replaced 2 occurrences (1 in notes).",
              $"{note.Text} / {result.Text}");
        editor.PerformUndo();
        Check("one undo puts both back", editor.Text.StartsWith("A cat") && editor.Document.Notes().Single().Note.Text == "The cat is grey.");
        fn.FindControl<TextBox>("ReplaceBox")!.Text = "";
        fn.Close();
        Pump();
    }
    window.CurrentTab.Modified = false;
    View(EditorViewMode.Page);
}

// =========================================================================

Console.WriteLine();
Console.WriteLine($"  screenshots in {shots}");
Console.WriteLine(failures == 0 ? "ALL INPUT CHECKS PASSED" : $"{failures} INPUT CHECK(S) FAILED");

window.Close();
Pump();
try { Directory.Delete(sandbox, recursive: true); } catch { /* best effort */ }

// Something can still hold the folder itself open for a moment after its
// files are gone; let it go and try once more, rather than leave an empty
// folder in %TEMP% on every run.
if (Directory.Exists(sandbox))
{
    GC.Collect();
    GC.WaitForPendingFinalizers();
    Thread.Sleep(200);
    try { Directory.Delete(sandbox, recursive: true); } catch { /* best effort */ }
}
return failures;

/// <summary>Hears what the window would have played.</summary>
sealed class RecordingSound : SharpWriter.Sound.ISoundOutput
{
    public List<SharpWriter.Sound.TypewriterSound> Played { get; } = new();
    public void Play(SharpWriter.Sound.TypewriterSound sound) => Played.Add(sound);
    public void Dispose() { }
}

/// <summary>The synthesiser's output as files a person can listen to.</summary>
static class Wav
{
    public static void Write(string path, short[] samples)
    {
        using var w = new BinaryWriter(File.Create(path));
        var rate = SharpWriter.Sound.TypewriterSynth.SampleRate;
        w.Write("RIFF"u8.ToArray()); w.Write(36 + samples.Length * 2); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(samples.Length * 2);
        foreach (var s in samples) w.Write(s);
    }

    /// <summary>A line typed at a human pace, with the bell near its end and a carriage return after it.</summary>
    public static short[] Typing(string text)
    {
        var bank = new SharpWriter.Sound.TypewriterBank(seed: 7);
        var rng = new Random(7);
        var rate = SharpWriter.Sound.TypewriterSynth.SampleRate;
        var mix = new int[rate * 12];
        var at = rate / 5;

        void Add(SharpWriter.Sound.TypewriterSound sound)
        {
            var samples = bank.Variant(sound, bank.NextVariant(sound));
            for (var i = 0; i < samples.Length && at + i < mix.Length; i++) mix[at + i] += samples[i];
        }

        for (var i = 0; i < text.Length; i++)
        {
            Add(text[i] == ' ' ? SharpWriter.Sound.TypewriterSound.Space : SharpWriter.Sound.TypewriterSound.Key);
            if (i == text.Length - SharpWriter.Sound.MarginBell.WarningCharacters) Add(SharpWriter.Sound.TypewriterSound.Bell);
            at += (int)(rate * (0.09 + rng.NextDouble() * 0.1));
        }
        at += rate / 3;
        Add(SharpWriter.Sound.TypewriterSound.Return);
        at += rate;

        return mix.Take(Math.Min(mix.Length, at)).Select(s => (short)Math.Clamp(s, short.MinValue, short.MaxValue)).ToArray();
    }
}

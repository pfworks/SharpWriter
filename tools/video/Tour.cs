using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SharpWriter;
using SharpWriter.Keyboard;
using SharpWriter.Model;
using SkiaSharp;

namespace video;

/// <summary>
/// The tour: a scene a feature, each driven through the real window with real
/// keys and clicks, captioned. Scenes can be run alone for a quick look
/// (<c>--scenes typing,tables</c>).
/// </summary>
static class Tour
{
    static Recorder R = null!;
    static MainWindow W => R.Window;
    static DocumentEditor E => W.CurrentEditor;

    const RawInputModifiers Ctrl = RawInputModifiers.Control;
    const RawInputModifiers Shift = RawInputModifiers.Shift;
    const RawInputModifiers Alt = RawInputModifiers.Alt;

    public static readonly (string Name, Action Run)[] Scenes =
    {
        ("title", Title),
        ("typing", Typing),
        ("formatting", Formatting),
        ("painter", Painter),
        ("lists", Lists),
        ("tables", Tables),
        ("equations", Equations),
        ("notes", Notes),
        ("pictures", Pictures),
        ("symbols", Symbols),
        ("autocorrect", AutoCorrectScene),
        ("links", Links),
        ("find", Find),
        ("pages", Pages),
        ("headers", Headers),
        ("navigation", Navigation),
        ("tabs", Tabs),
        ("review", Review),
        ("merge", MailMerge),
        ("templates", TemplatesScene),
        ("adventure", Adventure),
        ("statblock", StatBlock),
        ("srd", SrdLibrary),
        ("encounter", Encounter),
        ("dcc", Dcc),
        ("print", Print),
        ("spelling", Spelling),
        ("themes", Themes),
        ("textscreen", TextScreen),
        ("keymaps", Keymaps),
        ("end", End),
    };

    public static void Play(Recorder recorder, IReadOnlyCollection<string>? only)
    {
        R = recorder;
        MainWindow.OpenAddress = _ => true;   // a link followed in the tour opens no browser

        // Changes and comments are marked with a made-up name, never the account's.
        var prefs = (Preferences)typeof(MainWindow).GetField("_prefs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(W)!;
        prefs.UserName = "A. Gardener";
        foreach (var tab in W.Tabs) tab.Editor.Author = prefs.UserName;
        foreach (var (name, run) in Scenes)
        {
            if (only != null && !only.Contains(name)) continue;
            var started = R.Elapsed;
            CloseDialogs();
            run();
            Console.WriteLine($"  {name,-11} {started:m\\:ss} – {R.Elapsed:m\\:ss}");
        }
    }

    // ========================================
    // HELPERS
    // ========================================

    static T Find<T>(string name) where T : Control => W.FindControl<T>(name) ?? throw new InvalidOperationException(name);

    static MenuItem TopMenu(string header) =>
        Find<Menu>("MainMenu").Items.OfType<MenuItem>().First(m => (m.Header as string)?.Replace("_", "") == header);

    /// <summary>An item of an open menu or popup, by its header, wherever it is drawn.</summary>
    static MenuItem Item(string header) =>
        W.GetVisualDescendants().OfType<MenuItem>().Where(m => m.IsEffectivelyVisible)
         .First(m => (m.Header as string)?.Replace("_", "").Trim(' ', '●', '✓') == header);

    /// <summary>Opens a menu with the pointer and chooses from it, through any submenus.</summary>
    static void Menu(string top, params string[] path)
    {
        var menu = TopMenu(top);
        R.Click(menu, hold: 0.1);
        if (!menu.IsSubMenuOpen) { menu.Open(); R.Refresh(); }
        R.Hold(0.4);
        foreach (var header in path)
        {
            var item = Item(header);
            R.MoveTo(R.Locate(item).Frame, 0.3);
            if (item.HasSubMenu)
            {
                item.Open();
                R.Refresh();
                R.Hold(0.35);
            }
            else R.Click(item, hold: 0.4);
        }
    }

    static T WaitFor<T>() where T : Window
    {
        for (var i = 0; i < 50; i++)
        {
            Recorder.Pump();
            if (R.Dialog<T>() is { } d) { R.Refresh(); return d; }
            Thread.Sleep(10);
        }
        throw new InvalidOperationException("no " + typeof(T).Name);
    }

    static Button ButtonIn(Window dialog, string content) =>
        dialog.GetVisualDescendants().OfType<Button>().First(b => (b.Content as string)?.Replace("_", "") == content);

    /// <summary>A fresh document in the window, nothing else open.</summary>
    static void Fresh(EditorViewMode view = EditorViewMode.Page)
    {
        foreach (var t in W.Tabs) t.Modified = false;
        while (W.Tabs.Count > 1) { W.Execute(AppCommand.CloseDocument); Recorder.Pump(); }
        W.CurrentTab.Modified = false;
        W.Execute(AppCommand.CloseDocument);
        Recorder.Pump();
        for (var i = 0; i < 3 && E.ViewMode != view; i++) W.Execute(AppCommand.CycleView);
        R.Handler("OnZoomReset");
        R.Refresh();
    }

    static void Select(string text)
    {
        var at = E.Text.IndexOf(text, StringComparison.Ordinal);
        E.SetSelection(at, at + text.Length);
        R.Refresh();
    }

    static void CaretToEnd() { E.SetSelection(E.Text.Length, E.Text.Length); R.Refresh(); }

    /// <summary>Any dialog still open, closed: a scene starts with the window alone.</summary>
    static void CloseDialogs()
    {
        foreach (var dialog in W.OwnedWindows.ToList()) dialog.Close();
        Recorder.Pump();
        R.Refresh();
    }

    // ========================================
    // THE SCENES
    // ========================================

    static void Title()
    {
        R.Card("#Writer", "A word processor in the spirit of Word for Windows 1.1a", "A tour of its features", 5);
    }

    static void Typing()
    {
        Fresh();
        R.Caption("Writing", "Type, and the words wrap; with Typewriter Sounds on, you hear every key");
        R.Hold(1);
        var styles = Find<ComboBox>("StyleBox");
        R.Click(styles, hold: 0.5);
        R.Click(W.GetVisualDescendants().OfType<ComboBoxItem>().First(i => (i.Content as string) == "Title"), hold: 0.3);
        R.ShowCursor(false);
        R.Type("Community Garden Report\n");
        R.Type("This season the garden grew 42 kinds of vegetable across 18 beds. " +
               "Rainfall was well above the average, and the new water butts paid for themselves by June.\n", 16);
        R.Hold(1.2);
    }

    static void Formatting()
    {
        R.Caption("Formatting", "Bold, italic, underline, fonts, colours and highlighting");
        Select("42");
        R.Hold(0.6);
        R.Key(PhysicalKey.B, Ctrl, 0.6);
        Select("18 beds");
        R.Click(Find<Control>("BtnTextColor"), hold: 0.6);
        var swatch = W.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible && ToolTip.GetTip(b) is string tip && tip.Contains("Blue", StringComparison.OrdinalIgnoreCase));
        if (swatch != null) R.Click(swatch, hold: 0.5);
        else { R.Key(PhysicalKey.Escape); E.ApplyCharacterFormat(f => f with { Foreground = "#1F5FA8" }); R.Refresh(); }
        Select("well above");
        R.Key(PhysicalKey.I, Ctrl, 0.4);
        R.Click(Find<Control>("BtnHighlight"), hold: 0.6);
        var yellow = W.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible && ToolTip.GetTip(b) is string tip && tip.Contains("Yellow", StringComparison.OrdinalIgnoreCase));
        if (yellow != null) R.Click(yellow, hold: 0.5);
        else { R.Key(PhysicalKey.Escape); E.ApplyCharacterFormat(f => f with { Highlight = "#FFF59D" }); R.Refresh(); }
        CaretToEnd();
        R.Hold(1.5);
    }

    static void Lists()
    {
        R.Caption("Styles and lists", "Headings at a key (Ctrl+Alt+1), bullets and numbers that nest with Tab");
        R.ShowCursor(false);
        CaretToEnd();
        R.Key(PhysicalKey.Digit2, Ctrl | Alt, 0.2);
        R.Type("What went well\n");
        R.Key(PhysicalKey.L, Ctrl | Shift, 0.3);
        R.Type("Tomatoes under the new cloches\n");
        R.Key(PhysicalKey.Tab, RawInputModifiers.None, 0.2);
        R.Type("Twelve kilos from one bed\n");
        R.Key(PhysicalKey.Tab, Shift, 0.2);
        R.Type("The shared tool shed\n\n");
        R.Hold(1.2);
    }

    static void Tables()
    {
        R.Caption("Tables", "Insert one with F9; Tab moves from cell to cell");
        CaretToEnd();
        R.Key(PhysicalKey.F9, RawInputModifiers.None, 0.5);
        var dialog = WaitFor<Window>();
        R.Hold(0.8);
        R.Click(ButtonIn(dialog, "Insert"), hold: 0.3);
        R.ShowCursor(false);
        foreach (var cell in new[] { "Bed", "Crop", "Yield (kg)", "1", "Potatoes", "38", "2", "Runner beans", "12" })
        {
            R.Type(cell, 18);
            if (cell != "12") R.Key(PhysicalKey.Tab, RawInputModifiers.None, 0.1);
        }
        R.Caption("Tables", "Merge and split cells, header rows, borders, even tables inside tables");
        E.SetSelection(E.Document.StartOfParagraph(E.Document.Tables().Last().FirstParagraph), E.Document.StartOfParagraph(E.Document.Tables().Last().FirstParagraph));
        Menu("Table", "Header Row");
        CaretToEnd();
        R.Hold(1.5);
    }

    static void Equations()
    {
        R.Caption("Equations", "Write LaTeX (Alt+=) and watch it typeset as you type");
        CaretToEnd();
        R.ShowCursor(false);
        R.Type("Yield per square metre was ");
        R.Key(PhysicalKey.Equal, Alt, 0.5);
        var equation = WaitFor<EquationWindow>();
        R.Type(@"\bar{y} = \frac{1}{n}\sum_{i=1}^{n} y_i", 11, equation.FindControl<TextBox>("LatexBox"));
        R.Hold(1.5);
        R.Click(ButtonIn(R.Dialog<EquationWindow>()!, "OK"), hold: 0.4);
        R.ShowCursor(false);
        R.Type(", well ahead of last year.");
        R.Hold(1.5);
    }

    static void Notes()
    {
        R.Caption("Footnotes and endnotes", "Ctrl+Alt+F: the note gets an editor of its own, and a number that keeps itself right");
        R.Key(PhysicalKey.F, Ctrl | Alt, 0.5);
        WaitFor<NoteWindow>();
        R.Type("Measured on the eighteen beds in use.", 15);
        R.Hold(0.6);
        R.Click(ButtonIn(R.Dialog<NoteWindow>()!, "OK"), hold: 0.6);
        R.CaptionAtTop = true;
        R.Caption("Footnotes and endnotes", "Footnotes sit at the foot of their page, with room kept for them");
        R.Handler("OnFitPage");
        R.Refresh();
        R.Hold(3);
        R.Caption(null);
        R.Hold(0.3);
        R.CaptionAtTop = false;
        R.Handler("OnZoomReset");
        R.Refresh();
    }

    static void Pictures()
    {
        R.Caption("Pictures", "Text wraps round a floated picture, through every paragraph it reaches");
        var at = E.Text.IndexOf("This season", StringComparison.Ordinal);
        E.SetSelection(at, at);
        E.InsertImage(new ImageContent
        {
            Data = Convert.ToBase64String(SamplePicture()), Format = "png", PixelWidth = 480, PixelHeight = 320,
            Width = 150, Height = 100, AltText = "A sketch of the garden",
        });
        R.Refresh();
        R.Hold(1);
        E.SetSelection(at, at + 1);
        R.Refresh();
        var picture = E.TranslatePoint(new Point(0, 0), W)!.Value;
        R.ShowCursor(true);
        Menu("Insert", "Picture Wrapping", "Right, Text Wraps Left");
        E.SetSelection(E.Text.Length, E.Text.Length);
        R.Refresh();
        R.Hold(2.2);
    }

    static void Find()
    {
        R.Caption("Find and Replace", "Whole words, case, and regular expressions with groups");
        R.Key(PhysicalKey.H, Ctrl, 0.5);
        var dialog = WaitFor<FindReplaceWindow>();
        R.Click(dialog.FindControl<CheckBox>("RegexBox")!, hold: 0.3);
        R.Click(dialog.FindControl<TextBox>("FindBox")!, hold: 0.2);
        R.ShowCursor(false);
        R.Type(@"(\d+) kinds", 12, dialog.FindControl<TextBox>("FindBox"));
        R.Hold(0.6);
        R.Click(dialog.FindControl<TextBox>("ReplaceBox")!, hold: 0.2);
        R.ShowCursor(false);
        R.Type("$1 varieties", 12, dialog.FindControl<TextBox>("ReplaceBox"));
        R.Hold(0.5);
        R.Click(ButtonIn(dialog, "Replace All"), hold: 1.6);
        dialog.Close();
        typeof(MainWindow).GetField("_findWindow", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(W, null);
        R.Refresh();
        Select("42 varieties");
        R.Hold(1.5);
        CaretToEnd();
    }

    static void Pages()
    {
        R.Caption("Page Setup", "Paper, margins, orientation and newspaper columns, section by section");
        Menu("File", "Page Setup...");
        var dialog = WaitFor<Window>();
        R.Hold(0.8);
        if (dialog.FindControl<Control>("ColumnsBox") is { } columns)
        {
            switch (columns)
            {
                case ComboBox box: box.SelectedIndex = 1; break;
                case NumericUpDown number: number.Value = 2; break;
                case TextBox text: text.Text = "2"; break;
            }
            R.MoveTo(R.Locate(columns).Frame, 0.4);
            R.Refresh();
            R.Hold(0.4);
        }
        if (dialog.FindControl<CheckBox>("LineBetweenBox") is { } line) R.Click(line, hold: 0.5);
        R.Hold(0.8);
        R.Click(ButtonIn(dialog, "OK"), hold: 0.4);
        R.CaptionAtTop = true;   // the whole page in view: the foot is what the next scene is about
        R.Handler("OnFitPage");
        R.Refresh();
        R.Hold(2.5);
    }

    static void Headers()
    {
        R.Caption("Headers and footers", "Page numbers, totals, dates and the file name, as fields");
        Menu("File", "Header and Footer...");
        var dialog = WaitFor<Window>();
        R.Click(dialog.FindControl<TextBox>("FooterCenter")!, hold: 0.2);
        R.ShowCursor(false);
        R.Type("Page {page} of {pages}", 14, dialog.FindControl<TextBox>("FooterCenter"));
        R.Hold(0.6);
        R.Click(ButtonIn(dialog, "OK"), hold: 0.4);
        R.Refresh();
        R.Hold(2.5);
        // Back to one column, and captions at the foot, for what follows.
        R.CaptionAtTop = false;
        E.ApplyPageSetup(E.PageSetup with { Columns = 1 }, wholeDocument: true);
        R.Handler("OnZoomReset");
        R.Refresh();
    }

    static void Navigation()
    {
        R.Caption("Navigation pane", "Every heading, folding; click one to go there, drag one to move its whole section");
        Menu("View", "Navigation Pane");
        R.Hold(2.2);
        R.Caption("Table of contents", "Insert → Table of Contents: always up to date, Ctrl+click an entry to go to it");
        E.SetSelection(E.Document.StartOfParagraph(1), E.Document.StartOfParagraph(1));
        R.Refresh();
        Menu("Insert", "Table of Contents");
        R.Hold(2.5);
        R.Handler("OnToggleNavigation");
        R.Refresh();
        R.Hold(0.4);
    }

    /// <summary>Clears a text box and types into it, as a person would after selecting what is there.</summary>
    static void Retype(TextBox box, string text, double perSecond = 14)
    {
        R.Click(box, hold: 0.15);
        box.Text = "";
        R.ShowCursor(false);
        R.Type(text, perSecond, box);
    }

    /// <summary>Scrolls the page to the stat block or paragraph wanted, its top near the top of the view.</summary>
    static void Show(Func<Paragraph, bool> which)
    {
        // Two paragraphs above it at the top, so it comes below the caption.
        var index = E.Document.Paragraphs.ToList().FindLastIndex(p => which(p));
        if (index >= 0) E.GoToParagraph(Math.Max(0, index - 2));
        R.Refresh();
    }

    static void Adventure()
    {
        Fresh();
        R.CaptionAtTop = true;   // the page's foot is where the writing goes
        R.Caption("Adventures", "File → New Adventure: a D&D 5e module in two columns, to write over");
        Menu("File", "New Adventure", "D&D 5e (SRD 5.2)");
        R.ShowCursor(false);
        R.Type("The Sunken Chapel", 13);
        R.Hold(0.8);
        R.Caption("Adventures", "Boxed read-aloud text, keyed areas, sidebars and DM notes, from the Adventure menu");
        CaretToEnd();
        Menu("Adventure", "Area Heading");
        R.ShowCursor(false);
        R.Type("A2. The Flooded Nave\n", 14);
        R.Type("Black water fills the nave to the height of the pews. A single candle burns on the altar.", 16);
        R.Key(PhysicalKey.Enter, hold: 0.2);
        Menu("Adventure", "DM Note");
        R.ShowCursor(false);
        R.Type("The water is difficult terrain. Wading past the third row wakes what sleeps there.", 16);
        R.Hold(1.6);
    }

    static void StatBlock()
    {
        R.Caption("Stat blocks", "The 2024 layout; modifiers, saves, XP and proficiency bonus worked out for you");
        R.Key(PhysicalKey.Enter, hold: 0.1);
        Menu("Adventure", "Insert Stat Block...");
        var dialog = WaitFor<StatBlockWindow>();
        R.Hold(0.6);
        Retype(dialog.FindControl<TextBox>("NameBox")!, "Drowned Acolyte");
        Retype(dialog.FindControl<TextBox>("TypeBox")!, "Undead");
        R.Hold(0.6);
        R.Click(dialog.FindControl<TextBox>("ActionsBox")!, hold: 0.2);
        R.ShowCursor(false);
        R.Type("\nGrasping Hands. Melee Attack Roll: +3, reach 5 ft. Hit: 6 (1d8 + 1) Bludgeoning damage.", 22, dialog.FindControl<TextBox>("ActionsBox"));
        R.Hold(1.5);
        R.Click(ButtonIn(dialog, "OK"), hold: 0.5);
        Show(p => p.Runs.Any(r => r.StatBlock?.Name == "Drowned Acolyte"));
        R.Hold(2.6);
    }

    static void SrdLibrary()
    {
        R.Caption("The SRD library", "330 monsters, 339 spells, 258 magic items and the conditions, from the SRD 5.2.1");
        CaretToEnd();
        Menu("Adventure", "SRD Library...");
        var dialog = WaitFor<SrdLibraryWindow>();
        R.Hold(0.8);
        R.ShowCursor(false);
        R.Type("aboleth", 9, dialog.FindControl<TextBox>("SearchBox"));
        R.Hold(1.8);
        R.Caption("The SRD library", "Monsters go in as stat blocks you can change; the licence's credit is added once");
        R.Click(ButtonIn(dialog, "Insert"), hold: 0.5);
        Show(p => p.Runs.Any(r => r.StatBlock?.Name == "Aboleth"));
        R.Hold(2.8);
    }

    static void Encounter()
    {
        R.Caption("Encounter Builder", "Your party against the 2024 XP budgets: Low, Moderate, High");
        Menu("Adventure", "Encounter Builder...");
        var dialog = WaitFor<EncounterWindow>();
        R.Hold(0.4);
        Retype(dialog.FindControl<TextBox>("CountBox")!, "4");
        Retype(dialog.FindControl<TextBox>("LevelBox")!, "3");
        void Pick(string name, int times)
        {
            Retype(dialog.FindControl<TextBox>("SearchBox")!, name, 12);
            R.Hold(0.3);
            for (var n = 0; n < times; n++) R.Click(dialog.FindControl<Button>("AddButton")!, hold: 0.5);
        }
        Pick("bugbear warrior", 2);
        Pick("goblin boss", 2);
        R.Hold(1.8);
        R.Click(ButtonIn(dialog, "Insert Encounter"), hold: 0.5);
        Show(p => p.Text.StartsWith("Encounter (", StringComparison.Ordinal));
        R.Hold(2.6);
    }

    static void Dcc()
    {
        R.Caption("DCC RPG", "Dungeon Crawl Classics too: black and white, boxed text, Judge Notes");
        Menu("File", "New Adventure", "DCC RPG");
        R.ShowCursor(false);
        R.Type("The Pit of the Mad Hermit", 13);
        R.Hold(0.6);
        R.Caption("DCC RPG", "And DCC's one-paragraph stat lines, edited in a dialog of their own");
        CaretToEnd();
        Menu("Adventure", "Insert Stat Line...");
        var dialog = WaitFor<DccStatWindow>();
        R.Hold(0.4);
        Retype(dialog.FindControl<TextBox>("NameBox")!, "Bog Ghouls");
        Retype(dialog.FindControl<TextBox>("AppearingBox")!, "3");
        R.Hold(1.4);
        R.Click(ButtonIn(dialog, "OK"), hold: 0.4);
        Show(p => p.Runs.Any(r => r.StatBlock?.Name == "Bog Ghouls"));
        R.Hold(2.6);
        R.CaptionAtTop = false;
    }

    // ---- the newer scenes (17-27) ------------------------------------------

    /// <summary>Where a character of the text is, in the editor's own coordinates, the selection left as it was.</summary>
    static Point PointOf(int offset)
    {
        var (start, length) = E.Selection;
        E.SetSelection(offset, offset);
        var caret = (Rect)typeof(DocumentEditor).GetMethod("CaretRect", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(E, null)!;
        E.SetSelection(start, start + length);
        return new Point(caret.X + 3, caret.Y + caret.Height / 2);
    }

    /// <summary>The pointer to a point of the text, with a real move, so what the editor shows on hover shows.</summary>
    static void PointAt(int offset)
    {
        var (top, local, frame) = R.Locate(E, PointOf(offset));
        R.MoveTo(frame, 0.5);
        top.MouseMove(local);
        R.Refresh();
    }

    static void Painter()
    {
        R.Caption("Format painter", "Click the brush, then a word: it takes the look of the text you were on");
        Select("42");
        E.SetSelection(E.Selection.Start + 1, E.Selection.Start + 1);
        R.Refresh();
        R.Click(Find<Control>("BtnFormatPainter"), hold: 0.5);
        var at = E.Text.IndexOf("season", StringComparison.Ordinal);
        if (at >= 0) R.Click(E, within: PointOf(at + 2), hold: 1.2);
        R.Caption("Format painter", "Double-click it to paint word after word; Ctrl+Shift+C and Ctrl+Shift+V do it from the keyboard");
        R.Hold(1.6);
    }

    static void Symbols()
    {
        R.Caption("Symbols", "Insert → Symbol: the last ones used, and every character in Unicode, found by name");
        CaretToEnd();
        R.ShowCursor(false);
        R.Type("\nThe frost came early ", 15);
        Menu("Insert", "Symbol", "More Symbols...");
        var dialog = WaitFor<SymbolWindow>();
        R.Hold(0.5);
        R.ShowCursor(false);
        R.Type("snowflake", 9, dialog.FindControl<TextBox>("SearchBox"));
        R.Hold(1.2);
        R.Click(dialog.FindControl<Button>("InsertButton")!, hold: 0.5);
        dialog.Close();
        R.Refresh();
        R.Caption("Symbols", "Or type a code and press Alt+X, as in Word: 2192 becomes →");
        R.ShowCursor(false);
        R.Type(" this year 2192", 12);
        R.Key(PhysicalKey.X, Alt, 1.4);
    }

    static void AutoCorrectScene()
    {
        R.Caption("AutoCorrect", "Curly quotes, dashes, symbols and common slips, put right as you type");
        CaretToEnd();
        R.ShowCursor(false);
        R.Type("\nteh \"new\" beds -- all of them (c) the garden... ", 12);
        R.Hold(1);
        R.Caption("AutoCorrect", "A web or e-mail address becomes a link; Ctrl+Z undoes any correction; Tools → AutoCorrect turns it off");
        R.Type("see www.example.com ", 12);
        R.Hold(1.8);
    }

    static void Links()
    {
        R.Caption("Hyperlinks", "Insert → Hyperlink (Ctrl+K): the words to show and where they go");
        Select("water butts");
        R.Key(PhysicalKey.K, Ctrl, 0.4);
        var dialog = WaitFor<HyperlinkWindow>();
        R.ShowCursor(false);
        R.Type("example.com/water", 12, dialog.FindControl<TextBox>("AddressBox"));
        R.Hold(0.6);
        R.Click(dialog.FindControl<Button>("OkButton")!, hold: 0.5);
        R.Caption("Hyperlinks", "Point at one to see where it goes; Ctrl+click to follow it — web and e-mail only");
        var at = E.Text.IndexOf("water butts", StringComparison.Ordinal);
        if (at >= 0) PointAt(at + 3);
        R.Hold(2.2);
        R.ShowCursor(false);
    }

    static void Review()
    {
        R.Caption("Track changes", "Ctrl+Shift+E: every change marked, by author, to accept or reject");
        LoadReport();
        R.Key(PhysicalKey.E, Ctrl | Shift, 0.4);
        Select("18 beds");
        R.ShowCursor(false);
        R.Type("twenty beds", 12);
        R.Hold(1.2);
        R.Caption("Comments", "Ctrl+Alt+M: a comment on the words, in the pane beside the page, with replies");
        Select("Rainfall");
        R.Key(PhysicalKey.M, Ctrl | Alt, 0.5);
        TextBox? Draft() => W.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Name == "DraftBox" && b.IsEffectivelyVisible);
        if (Draft() != null)
        {
            // The pane draws its box afresh as it changes, its caret at the front:
            // the text is set a letter longer each time, at typing speed.
            const string comment = "Was this the wettest summer on record?";
            R.ShowCursor(false);
            for (var n = 1; n <= comment.Length; n++)
            {
                if (Draft() is not { } box) break;
                box.Text = comment[..n];
                box.CaretIndex = n;
                R.Refresh();
                R.Hold(1.0 / 14);
            }
            R.Hold(0.5);
            if (W.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "PostButton" && b.IsEffectivelyVisible) is { } post)
                R.Click(post, hold: 0.6);
        }
        R.Hold(1.6);
        R.Caption("Track changes", "Review → Accept All, or each change in turn; Word sees them as its own");
        Menu("Review", "Accept All Changes");
        R.Hold(1.4);
        R.Key(PhysicalKey.E, Ctrl | Shift, 0.2);
        if (W.FindControl<Control>("CommentPane") is { IsVisible: true }) R.Handler("OnToggleComments");
        R.Refresh();
    }

    static void MailMerge()
    {
        R.Caption("Mail merge", "A letter with «fields» and a list of people: one letter each, or a PDF each");
        Fresh();
        var people = Path.Combine(Path.GetTempPath(), "sharpwriter-tour-people.csv");
        File.WriteAllText(people, "FirstName,LastName,Town,Amount\nAda,Lovelace,London,£40\nAlan,Turing,Wilmslow,£25\nGrace,Hopper,Arlington,£60\n");
        var letter = TextDocument.FromText("Dear «FirstName» «LastName»,\n\nThank you for your gift of «Amount» to the garden at «Town». It will buy roses for the spring.\n\nWith thanks,\nThe Garden");
        letter.Styles = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 });
        letter.MailMerge = new MailMergeSettings { DataSource = people, Fields = new[] { "FirstName", "LastName", "Town", "Amount" } };
        R.Invoke("LoadDocument", letter, null);
        R.Refresh();
        R.Hold(1);
        R.Handler("OnMailMerge");
        var dialog = WaitFor<MailMergeWindow>();
        R.Hold(1.2);
        foreach (var next in dialog.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "NextButton").Take(1))
        {
            R.Click(next, hold: 1);
            R.Click(next, hold: 1.2);
        }
        R.Hold(0.8);
        dialog.Close();
        R.Refresh();
        File.Delete(people);
    }

    static void TemplatesScene()
    {
        R.Caption("Templates", "File → New from Template: letters, reports, essays — and whole adventure modules");
        R.Handler("OnNewFromTemplate");
        var dialog = WaitFor<TemplatesWindow>();
        var list = dialog.FindControl<ListBox>("TemplateList")!;
        foreach (var name in new[] { "Report", "5e Adventure", "DCC Adventure" })
        {
            var item = list.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault(i => i.DataContext?.ToString()?.Contains(name) == true ||
                                                                                            i.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == name));
            if (item != null) R.Click(item, hold: 1.4);
        }
        R.Caption("Templates", "Each one opens as a new document; the [bracketed] text is selected, to type over");
        R.Click(ButtonIn(dialog, "Create"), hold: 0.6);
        R.Handler("OnFitPage");
        R.Refresh();
        R.Hold(2.4);
        R.Handler("OnZoomReset");
    }

    static void Tabs()
    {
        R.Caption("Several documents", "Each in a tab: Ctrl+N for another, Ctrl+Tab to move between them");
        R.ShowCursor(false);
        R.Key(PhysicalKey.N, Ctrl, 0.4);
        R.Key(PhysicalKey.Digit1, Ctrl | Alt, 0.1);
        R.Type("Letter to the council\nDear Councillor,\n", 15);
        R.Key(PhysicalKey.N, Ctrl, 0.4);
        R.Type("Shopping: twine, netting, seed trays", 15);
        R.Hold(0.5);
        R.Key(PhysicalKey.Tab, Ctrl, 0.8);
        R.Key(PhysicalKey.Tab, Ctrl, 0.8);
        R.Caption("Several documents", "The Window menu lists them all; Move to New Window gives one a window of its own");
        Menu("Window", "Move to New Window");
        var moved = MainWindow.OpenWindows.LastOrDefault(w => w != W);
        if (moved != null)
        {
            var first = W;
            moved.SoundOutput = R;
            R.Window = moved;
            R.Refresh();
            R.Hold(2.5);
            R.Window = first;
            foreach (var t in moved.Tabs) t.Modified = false;
            moved.Close();
            R.Refresh();
        }
        R.Hold(0.5);
    }

    static void Print()
    {
        R.Caption("Print Preview and printing", "Two-sided, several pages to a sheet, any scale, colour or greyscale");
        Fresh();
        LoadReport();
        R.Key(PhysicalKey.F5, RawInputModifiers.None, 0.6);
        var preview = WaitFor<Window>();
        R.Hold(2.5);
        R.Click(ButtonIn(preview, "Close"), hold: 0.3);
        CloseDialogs();
        R.Key(PhysicalKey.P, Ctrl, 0.5);
        var print = WaitFor<Window>();
        if (print.FindControl<ComboBox>("PrinterBox") is { } printers)
        {
            var pdf = printers.Items.Cast<object?>().FirstOrDefault(i => i?.ToString()?.Contains("PDF", StringComparison.OrdinalIgnoreCase) == true);
            if (pdf != null) printers.SelectedItem = pdf; else printers.IsVisible = false;
        }
        R.Refresh();
        R.Hold(1);
        if (print.FindControl<ComboBox>("PerSheetBox") is { } perSheet) { R.MoveTo(R.Locate(perSheet).Frame, 0.4); perSheet.SelectedIndex = 2; R.Refresh(); R.Hold(0.4); }
        if (print.FindControl<ComboBox>("DuplexBox") is { } duplex && duplex.IsEnabled) { duplex.SelectedIndex = 1; R.Refresh(); }
        R.Hold(1.8);
        ButtonIn(print, "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        R.Refresh();
        R.Caption("Exporting", "PDF, Word (.docx), Rich Text and LaTeX — and Word and RTF files open, formatted");
        R.Hold(0.4);
        Menu("File");
        R.MoveTo(R.Locate(Item("Export as PDF...")).Frame, 0.4);
        R.Hold(0.3);
        R.MoveTo(R.Locate(Item("Export as LaTeX...")).Frame, 0.5);
        R.Hold(1.2);
        TopMenu("File").Close();
        R.Refresh();
        R.Hold(0.4);
    }

    static void Spelling()
    {
        R.Caption("Spelling", "Red underlines and right-click suggestions, from Windows' own dictionaries");
        CaretToEnd();
        R.ShowCursor(false);
        // A slip AutoCorrect does not know, or it would be put right before it could be underlined.
        R.Type("\nWe will plnat the seedlings next week.", 15);
        R.Handler("OnToggleSpellCheck");
        R.Refresh();
        R.Hold(1.2);
        var at = E.Text.IndexOf("plnat", StringComparison.Ordinal);
        if (at >= 0)
        {
            E.SetSelection(at + 3, at + 3);
            var caret = (Rect)typeof(DocumentEditor).GetMethod("CaretRect", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(E, null)!;
            R.Click(E, MouseButton.Right, new Point(caret.X + 2, caret.Y + caret.Height / 2), hold: 0.8);
            var suggestion = W.GetVisualDescendants().OfType<MenuItem>().FirstOrDefault(m => m.IsEffectivelyVisible && (m.Header as string)?.Replace("_", "") == "plant") ??
                             W.GetVisualDescendants().OfType<MenuItem>().FirstOrDefault(m => m.IsEffectivelyVisible && m.FontWeight == Avalonia.Media.FontWeight.SemiBold);
            if (suggestion != null) R.Click(suggestion, hold: 1.2);
            else R.Key(PhysicalKey.Escape);
        }
        R.Handler("OnToggleSpellCheck");
        R.Refresh();
        R.Hold(0.5);
    }

    static void Themes()
    {
        LoadReport();
        R.ShowCursor(false);
        foreach (var (id, name, words) in new[]
        {
            ("modern-dark", "Modern Dark", "A dark page; colours turned for it on screen only"),
            ("dos", "DOS Blue", "CGA's sixteen colours"),
            ("amber", "Amber Phosphor", "A monochrome monitor, scanlines and glow"),
            ("green", "Green Phosphor", "Every colour a shade of green"),
            ("mac", "Classic Mac (beta)", "One bit: black and white"),
            ("next", "NeXT Greyscale (beta)", "Four greys"),
            ("atari", "Atari ST (beta)", "GEM's four colours"),
            ("amiga", "Amiga Workbench (beta)", "Workbench 1.3's blue, white, black and orange"),
            ("modern", "Modern", "And back to the default — or Match Windows, light or dark"),
        })
        {
            R.Invoke("ApplyTheme", id, false);
            R.Caption($"Themes: {name}", words);
            R.Refresh();
            R.Hold(2.4);
        }
    }

    static void TextScreen()
    {
        R.Invoke("ApplyTheme", "dos", false);
        R.Caption("The text screen", "F6: an 80 × 25 character screen, as word processors were in 1989");
        for (var i = 0; i < 3 && E.ViewMode != EditorViewMode.Text; i++) W.Execute(AppCommand.CycleView);
        R.Refresh();
        R.Hold(2);
        R.Caption("The text screen", "Real menus, drawn in boxes: Alt and a letter, or F10");
        R.Key(PhysicalKey.F, Alt, 0.7);
        R.Key(PhysicalKey.ArrowRight, RawInputModifiers.None, 0.5);
        R.Key(PhysicalKey.ArrowRight, RawInputModifiers.None, 0.5);
        R.Key(PhysicalKey.ArrowDown, RawInputModifiers.None, 0.5);
        R.Key(PhysicalKey.Escape, RawInputModifiers.None, 0.2);
        R.Key(PhysicalKey.Escape, RawInputModifiers.None, 0.3);
        R.Caption("The text screen", "Every dialog has a text version, Find included");
        R.Key(PhysicalKey.F, Ctrl, 0.5);
        R.Type("garden", 10);
        R.Key(PhysicalKey.Enter, RawInputModifiers.None, 1.2);
        R.Key(PhysicalKey.Escape, RawInputModifiers.None, 0.3);
        R.Invoke("ApplyTheme", "amber", false);
        R.Caption("The text screen", "On a phosphor theme, the curve of the glass");
        R.Refresh();
        R.Hold(2.5);
        R.Invoke("ApplyTheme", "modern", false);
        for (var i = 0; i < 3 && E.ViewMode != EditorViewMode.Page; i++) W.Execute(AppCommand.CycleView);
        CaretToEnd();
        R.Refresh();
    }

    static void Keymaps()
    {
        R.Caption("Keyboards", "F1–F10 on four layers; hold Shift, Ctrl or Alt to see each");
        R.Hold(1.5);
        var keys = Find<FunctionKeyBar>("FunctionKeys");
        foreach (var layer in new[] { FunctionKeyLayer.Shift, FunctionKeyLayer.Ctrl, FunctionKeyLayer.Alt, FunctionKeyLayer.Plain })
        {
            keys.Layer = layer;
            R.Refresh();
            R.Hold(0.9);
        }
        R.Caption("Keyboards", "Standard, Emacs or WordStar keys — Shift+F7 — and F1 for the reference");
        R.Key(PhysicalKey.F7, Shift, 0.6);
        R.Key(PhysicalKey.F7, Shift, 0.6);
        keys.Layer = FunctionKeyLayer.Plain;
        R.Key(PhysicalKey.F1, RawInputModifiers.None, 0.5);
        WaitFor<Window>();
        R.Hold(2.5);
        R.Key(PhysicalKey.Escape, RawInputModifiers.None, 0.3);
        R.Key(PhysicalKey.F7, Shift, 0.3);
        keys.Layer = FunctionKeyLayer.Plain;
        R.Refresh();
        R.Hold(0.5);
    }

    static void End()
    {
        R.Caption(null);
        R.Hold(0.3);
        R.Card("#Writer", "Help → User Manual has the rest",
               "Word and RTF in and out · PDF and LaTeX · autosave and crash recovery\nsections, columns, headers and footers · adventures for 5e and DCC · undo for everything", 6);
    }

    // ========================================
    // MATERIAL
    // ========================================

    /// <summary>The report the scenes built, as a document, for scenes that start fresh.</summary>
    static void LoadReport()
    {
        var body = CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 };
        var styles = StyleSheet.CreateDefault(body);
        Paragraph Styled(string style, string text) =>
            new(new[] { new Run(text, styles.Get(style).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(style)));
        Paragraph Para(params Run[] runs) => new(runs, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Normal")));
        var document = new TextDocument(new List<Paragraph>
        {
            Styled("Title", "Community Garden Report"),
            Para(new Run("This season the garden grew ", body), new Run("42 varieties", body with { Bold = true }),
                 new Run(" of vegetable across ", body), new Run("18 beds", body with { Bold = true, Foreground = "#1F5FA8" }),
                 new Run(". Rainfall was ", body), new Run("well above", body with { Italic = true, Highlight = "#FFF59D" }),
                 new Run(" the average, and the new water butts paid for themselves by June.", body)),
            Styled("Heading 2", "What went well"),
            new(new[] { new Run("Tomatoes under the new cloches", body) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Normal")) with { List = ListKind.Bullet }),
            new(new[] { new Run("The shared tool shed", body) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Normal")) with { List = ListKind.Bullet }),
            Para(new Run("Yield per square metre was ", body), Run.ForEquation(new EquationContent { Latex = @"\bar{y} = \frac{1}{n}\sum_{i=1}^{n} y_i" }, body),
                 new Run(", well ahead of last year.", body)),
        }) { Styles = styles };
        document.PageSetup = PageSetup.Default;
        R.Invoke("LoadDocument", document, null);
        R.Refresh();
    }

    static byte[] SamplePicture()
    {
        using var bitmap = new SKBitmap(480, 320);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var sky = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 320),
                new[] { new SKColor(0x9C, 0xD3, 0xF0), new SKColor(0xE8, 0xF6, 0xFC) }, SKShaderTileMode.Clamp) };
            canvas.DrawRect(0, 0, 480, 320, sky);
            using var sun = new SKPaint { Color = new SKColor(0xF7, 0xC9, 0x48), IsAntialias = true };
            canvas.DrawCircle(390, 70, 38, sun);
            using var hill = new SKPaint { Color = new SKColor(0x6B, 0xA3, 0x4A), IsAntialias = true };
            using var path = new SKPath();
            path.MoveTo(0, 230); path.CubicTo(140, 170, 300, 260, 480, 200); path.LineTo(480, 320); path.LineTo(0, 320); path.Close();
            canvas.DrawPath(path, hill);
            using var stem = new SKPaint { Color = new SKColor(0x2E, 0x6B, 0x2A), StrokeWidth = 6, IsAntialias = true };
            using var bloom = new SKPaint { Color = new SKColor(0xE0, 0x4E, 0x5A), IsAntialias = true };
            foreach (var x in new[] { 110f, 200f, 290f }) { canvas.DrawLine(x, 300, x, 230, stem); canvas.DrawCircle(x, 222, 16, bloom); }
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}

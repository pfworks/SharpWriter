using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SharpWriter;
using SharpWriter.Keyboard;
using SharpWriter.Model;
using SkiaSharp;

namespace manual;

/// <summary>
/// The manual's screenshots, of the real window on Avalonia's headless
/// platform: no OS window exists, so nothing appears on screen or takes the
/// keyboard. Settings go to a throwaway directory, never the user's own.
/// Each picture is a PNG in the given directory, named as the manual cites it.
/// </summary>
static class Shots
{
    const BindingFlags Priv = BindingFlags.NonPublic | BindingFlags.Instance;

    static string _out = "";
    static MainWindow _window = null!;
    static DocumentEditor Editor => _window.CurrentEditor;

    public static void Take(string directory)
    {
        _out = directory;
        Directory.CreateDirectory(directory);

        var sandbox = Path.Combine(Path.GetTempPath(), "sharpwriter-manual-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(sandbox);
        Environment.SetEnvironmentVariable(AppPaths.OverrideVariable, sandbox);

        // The look the manual shows: a serif body, page layout, no squiggles.
        new Preferences
        {
            FontFamily = "Georgia",
            FontSize = 12,
            ViewMode = "Page",
            SpellCheckEnabled = false,
        }.Save();

        Headless.Start();

        try
        {
            _window = new MainWindow { Width = 1100, Height = 760 };
            _window.Show();
            Pump();

            MainWindowShots();
            DocumentShots();
            DialogShots();
            TabShots();
            TextScreenShots();
            ThemeShots();
        }
        finally
        {
            foreach (var w in MainWindow.OpenWindows.ToList())
            {
                foreach (var t in w.Tabs) t.Modified = false;
                w.Close();
            }
            Pump();
            try { Directory.Delete(sandbox, recursive: true); } catch { }
        }
    }

    // ========================================
    // DRIVING THE WINDOW
    // ========================================

    static void Pump() => Dispatcher.UIThread.RunJobs();

    static void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        _window.KeyPressQwerty(key, modifiers);
        _window.KeyReleaseQwerty(key, modifiers);
        Pump();
    }

    /// <summary>A part of the window, and <paramref name="below"/> DIPs of what is under it: cut from a shot of the whole.</summary>
    static void ShotOf(Control part, string name, double below = 0)
    {
        Pump();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Pump();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Pump();
        using var frame = _window.CaptureRenderedFrame();
        if (frame == null || part.TranslatePoint(new Point(0, 0), _window) is not { } at) return;
        using var stream = new MemoryStream();
        frame.Save(stream);
        stream.Position = 0;
        using var whole = SkiaSharp.SKBitmap.Decode(stream);
        var scale = whole.Width / _window.ClientSize.Width;
        var rect = new SkiaSharp.SKRectI((int)(at.X * scale), (int)(at.Y * scale),
                                         (int)Math.Min(whole.Width, (at.X + part.Bounds.Width) * scale),
                                         (int)Math.Min(whole.Height, (at.Y + part.Bounds.Height + below) * scale));
        using var cut = new SkiaSharp.SKBitmap();
        if (!whole.ExtractSubset(cut, rect)) return;
        using var image = SkiaSharp.SKImage.FromBitmap(cut);
        using var png = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var file = File.Create(Path.Combine(_out, name + ".png"));
        png.SaveTo(file);
        Console.WriteLine($"  shot {name}");
    }

    static void Shot(TopLevel what, string name)
    {
        // A modifier pressed by a simulated key is never seen released: the
        // legend would stay on that layer.
        if (what == _window && _window.FindControl<FunctionKeyBar>("FunctionKeys") is { } keys) keys.Layer = FunctionKeyLayer.Plain;
        Pump();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Pump();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Pump();
        using var frame = what.CaptureRenderedFrame();
        frame?.Save(Path.Combine(_out, name + ".png"));
        Console.WriteLine($"  shot {name}");
    }

    static void Invoke(string method, params object?[] args) =>
        typeof(MainWindow).GetMethods(Priv).First(m => m.Name == method && m.GetParameters().Length == args.Length &&
            m.GetParameters().Zip(args).All(p => p.Second == null || p.First.ParameterType.IsInstanceOfType(p.Second)))
        .Invoke(_window, args);

    static void Click(string handler) => Invoke(handler, _window, new RoutedEventArgs());

    static void Theme(string id) => Invoke("ApplyTheme", id, false);

    static void View(EditorViewMode mode)
    {
        for (var i = 0; i < 3 && Editor.ViewMode != mode; i++) _window.Execute(AppCommand.CycleView);
        Pump();
    }

    /// <summary>A dialog the window has opened: shot, then closed.</summary>
    static void Dialog<T>(string name, Action<T>? prepare = null) where T : Window
    {
        Pump();
        var dialog = _window.OwnedWindows.OfType<T>().LastOrDefault();
        if (dialog == null) { Console.WriteLine($"  MISSING {name}"); return; }
        prepare?.Invoke(dialog);
        Pump();
        Shot(dialog, name);
        dialog.Close();
        Pump();
    }

    /// <summary>A document, alone in the window: any others are closed without asking.</summary>
    static void Show(TextDocument document)
    {
        foreach (var t in _window.Tabs) t.Modified = false;
        while (_window.Tabs.Count > 1) { _window.Execute(AppCommand.CloseDocument); Pump(); }
        Load(document);
    }

    /// <summary>A document in the tab in front, as if opened from a file.</summary>
    static void Load(TextDocument document)
    {
        Invoke("LoadDocument", document, null);
        Pump();
        Editor.SetSelection(0, 0);
        Pump();
    }

    // ========================================
    // THE SAMPLE DOCUMENTS
    // ========================================

    /// <summary>A short report that shows most of what a document can hold.</summary>
    static TextDocument Report(bool picture = true)
    {
        var b = new Builder();
        b.Styled("Title", "Community Garden Report");
        b.Para(b.R("Spring season · prepared for the allotment committee", f => f with { Italic = true }));
        b.Styled("Heading 1", "Summary");
        var summary = new List<Run>
        {
            b.R("This season the garden grew "), b.R("forty-two", f => f with { Bold = true }),
            b.R(" kinds of vegetable across "), b.R("eighteen beds", f => f with { Foreground = "#1F5FA8", Bold = true }),
            b.R(". Rainfall was "), b.R("well above", f => f with { Italic = true, Highlight = "#FFF59D" }),
            b.R(" the average, and the new water butts paid for themselves by June."),
        };
        if (picture) summary.Insert(0, b.Picture(ImageWrap.Right));
        b.Para(summary.ToArray());
        b.Styled("Heading 2", "What went well");
        b.List(ListKind.Bullet, "Tomatoes under the new cloches", "The shared tool shed", "Saturday work mornings");
        b.Styled("Heading 2", "Next steps");
        b.List(ListKind.Number, "Mend the north fence", "Order seed potatoes", "Plan the autumn open day");
        b.Styled("Heading 2", "Harvest by bed");
        b.Table(new[] { "Bed", "Crop", "Yield (kg)" },
                new[] { "1", "Potatoes", "38" }, new[] { "2", "Runner beans", "12" }, new[] { "3", "Courgettes", "21" });
        b.Para(b.R("Yield per square metre was "), b.Equation(@"\bar{y} = \frac{1}{n}\sum_{i=1}^{n} y_i"),
               b.R(", well ahead of last year."), b.Note("Measured on the eighteen beds in use; the two fallow beds are left out."));
        return b.Build();
    }

    // ========================================
    // THE SHOTS
    // ========================================

    static void MainWindowShots()
    {
        Show(Report());
        View(EditorViewMode.Page);
        Shot(_window, "window-page");

        View(EditorViewMode.Draft);
        Shot(_window, "window-draft");

        // The window split: draft above, page layout below, further down the report.
        Click("OnToggleSplit");
        _window.CurrentTab.FocusPane(1);
        Pump();
        View(EditorViewMode.Page);
        _window.CurrentTab.FocusPane(0);
        Pump();
        Shot(_window, "split-window");
        Click("OnToggleSplit");
        View(EditorViewMode.Page);

        // The navigation pane, beside the same report, the caret under a sub-heading.
        Click("OnToggleNavigation");
        var under = Editor.Text.IndexOf("Order seed", StringComparison.Ordinal);
        if (under >= 0) Editor.SetSelection(under, under);
        Pump();
        Shot(_window, "navigation-pane");
        Click("OnToggleNavigation");
    }

    static void DocumentShots()
    {
        // A page with its footnote at the foot, the whole sheet in view.
        var notes = new Builder();
        notes.Styled("Heading 1", "Notes on the page");
        for (var i = 0; i < 3; i++)
            notes.Para(notes.R("Allotments have a long history in the town, and the records the society kept show how each plot changed hands. " +
                               "The oldest dates from 1919."));
        notes.Para(notes.R("Footnotes are numbered on their own"), notes.Note("Footnotes sit at the foot of the page their reference is on."),
                   notes.R(" and endnotes in roman numerals"), notes.Note("Endnotes gather after the last of the text.", NoteKind.Endnote),
                   notes.R("."));
        Show(notes.Build());
        View(EditorViewMode.Page);
        Click("OnFitPage");
        Shot(_window, "notes-page");
        Click("OnZoomReset");

        // Two people's tracked changes, and their comments in the pane.
        var review = new Builder();
        review.Styled("Heading 1", "The garden report");
        review.Para(review.R("The society's garden grew forty kinds of rose this year, and the committee agreed to plant more of the old varieties next spring."));
        review.Para(review.R("Members are asked to bring their own tools to the work days, which start at nine."));
        Show(review.Build());
        View(EditorViewMode.Page);
        int At(string s) => Editor.Text.IndexOf(s, StringComparison.Ordinal);
        Editor.TrackChanges = true;
        Editor.Author = "Sam Field";
        Editor.SetSelection(At("forty"), At("forty") + 5);
        Editor.InsertText("fifty");
        Editor.SetSelection(At(" of the old varieties"), At(" of the old varieties") + " of the old varieties".Length);
        Editor.DeleteSelectionOr(-1);
        Editor.Author = "Jo Marsh";
        Editor.SetSelection(At("nine"), At("nine") + 4);
        Editor.InsertText("ten");
        Editor.SetSelection(At("kinds of rose"), At("kinds of rose") + "kinds of rose".Length);
        var counted = Editor.AddComment("Counted at the June show?");
        if (counted is { } id)
        {
            Editor.Author = "Sam Field";
            Editor.ReplyToComment(id, "Yes, by the judges.");
        }
        Editor.Author = "Jo Marsh";
        Editor.SetSelection(At("own tools"), At("own tools") + "own tools".Length);
        Editor.AddComment("Can the society lend some?");
        Editor.SetSelection(At("Members"), At("Members"));
        Click("OnToggleComments");
        Pump();                // laid out with the pane open, so the fit is to what it leaves
        Click("OnFitWidth");   // the pane takes room: the page's whole width in what is left
        Pump();
        Shot(_window, "review");
        Click("OnToggleComments");
        Click("OnZoomReset");
        Editor.TrackChanges = false;

        // A table of contents, at the top of the report.
        var contents = Report(picture: false);
        Show(contents);
        Editor.SetSelection(Editor.Document.StartOfParagraph(1), Editor.Document.StartOfParagraph(1));
        Editor.InsertContents(new TocContent());
        Editor.SetSelection(0, 0);
        View(EditorViewMode.Page);
        Click("OnZoomReset");
        Pump();
        Shot(_window, "contents");

        // Text wrapping round a floated picture.
        var wrap = new Builder();
        wrap.Styled("Heading 1", "Pictures and wrapping");
        for (var i = 0; i < 4; i++)
        {
            var runs = new List<Run> { wrap.R("A picture floated left lets the text run down its right-hand side, through as many paragraphs as it reaches, " +
                                              "just as Word does. The picture is still one character in the text, so selecting, deleting and undoing it work as usual.") };
            if (i == 0) runs.Insert(0, wrap.Picture(ImageWrap.Left));
            wrap.Para(runs.ToArray());
        }
        Show(wrap.Build());
        View(EditorViewMode.Page);
        Shot(_window, "picture-wrap");

        // Two newspaper columns.
        var columns = new Builder();
        columns.Styled("Heading 1", "Two columns");
        for (var i = 0; i < 7; i++)
            columns.Para(columns.R("Columns are set per section in Page Setup. Text runs down the first column to the foot of the page, then on into the next. " +
                                   "A continuous section break balances the columns above it."));
        Show(columns.Build());
        Editor.ApplyPageSetup(Editor.PageSetup with { Columns = 2, LineBetween = true }, wholeDocument: true);
        Pump();
        Click("OnFitPage");
        Shot(_window, "columns");
        Click("OnZoomReset");

        // An adventure: its styles, boxed text, a sidebar and a DM note, in two columns.
        Show(AdventureSample());
        View(EditorViewMode.Page);
        Click("OnFitPage");
        Shot(_window, "adventure");
        Click("OnZoomReset");

        // The adventure templates, a whole page each.
        foreach (var (name, shot) in new[] { ("5e Adventure", "template-5e"), ("DCC Adventure", "template-dcc"), ("Pathfinder 1e Adventure", "template-pf1"), ("Pathfinder 2e Adventure (Remaster)", "template-pf2") })
        {
            Show(Templates.BuiltIn.First(t => t.Name == name).Make(PageSetup.Default, CharacterFormat.Default));
            View(EditorViewMode.Page);
            Click("OnFitPage");
            Shot(_window, shot);
            Click("OnZoomReset");
        }
    }

    /// <summary>A short 5e adventure page, written with the adventure styles.</summary>
    static TextDocument AdventureSample()
    {
        var system = AdventureSystem.Dnd5e;
        var document = system.NewDocument(PageSetup.Default);
        var styles = document.Styles;
        Paragraph P(string style, string text) =>
            new(new List<Run> { new(text, styles.Get(style).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(style)));

        var paragraphs = new List<Paragraph>
        {
            P("Title", "The Sunken Chapel"),
            new(new List<Run> { new("An adventure for four to five characters of 3rd level.", styles.Get(StyleSheet.NormalStyle).Character) },
                document.Paragraphs[1].Format),   // centred, and ending the one-column opening section
            P("Heading 1", "Introduction"),
            P(StyleSheet.NormalStyle, "Beneath the marsh village of Hollow Fen lies a chapel swallowed by the bog a century ago. " +
                                      "Since the spring floods, lights have been seen moving in the reeds at night, and two fishers have not come home."),
            P(AdventureStyles.DmNote, "If the party has no cleric, the village priest offers a potion of healing to each character before they set out."),
            P("Heading 1", "The Chapel"),
            P(AdventureStyles.Area, "C1. Flooded Nave"),
            P(AdventureStyles.ReadAloud, "Black water fills the nave to the height of the pews. Rotten hymn books float among the reeds, " +
                                         "and at the far end a single candle burns on the altar, its flame perfectly still."),
            P(StyleSheet.NormalStyle, "The water is 3 feet deep and counts as difficult terrain. Anyone who wades past the third row of pews " +
                                      "disturbs the bones beneath and wakes what lies there."),
            new(new List<Run> { Run.ForStatBlock(StatBlockContent.Sample with
            {
                Name = "Drowned Acolyte", Size = "Medium", Type = "Undead", Alignment = "Neutral Evil",
                ArmorClass = 12, HitPoints = 22, HitDice = "4d8 + 4", Speed = "30 ft., Swim 30 ft.",
                Str = 13, Dex = 10, Con = 12, Int = 6, Wis = 8, Cha = 5, SaveProficiencies = new[] { Ability.Wis },
                Skills = "", Gear = "", Immunities = "Poison; Exhaustion, Poisoned", Senses = "Darkvision 60 ft.; Passive Perception 9",
                Languages = "Understands Common but can't speak", ChallengeRating = "1/2",
                Traits = new[] { new StatEntry("Waterlogged", "The acolyte has Resistance to Fire damage.") },
                Actions = new[] { new StatEntry("Grasping Hands", "Melee Attack Roll: +3, reach 5 ft. Hit: 6 (1d8 + 1) Bludgeoning damage, and the target has the Grappled condition (escape DC 11).") },
                BonusActions = Array.Empty<StatEntry>(),
            }, styles.Get(StyleSheet.NormalStyle).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(StyleSheet.NormalStyle))),
            P(AdventureStyles.Area, "C2. Vestry"),
            P(AdventureStyles.ReadAloud, "A narrow stair climbs out of the water to a dry room hung with mouldering vestments."),
            P(AdventureStyles.SidebarHeading, "Running the Marsh Lights"),
            P(AdventureStyles.Sidebar, "The lights are will-o'-wisps bound to the chapel. They do not leave the marsh, and they flee if the candle on the altar is put out."),
            P(StyleSheet.NormalStyle, "The vestry holds the priest's journal, which tells how the chapel sank."),
            new(new List<Run>(), StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get(StyleSheet.NormalStyle))),
        };
        return new TextDocument(paragraphs) { Styles = styles, Adventure = document.Adventure, FinalSection = document.FinalSection };
    }

    static void DialogShots()
    {
        Show(Report());
        View(EditorViewMode.Page);

        // Find and Replace, with a pattern.
        _window.Execute(AppCommand.Replace);
        Dialog<FindReplaceWindow>("dialog-find", d =>
        {
            d.FindControl<CheckBox>("RegexBox")!.IsChecked = true;
            d.FindControl<TextBox>("FindBox")!.Text = @"(\d+) kinds";
            d.FindControl<TextBox>("ReplaceBox")!.Text = "$1 varieties";
        });
        typeof(MainWindow).GetField("_findWindow", Priv)?.SetValue(_window, null);
        Pump();

        // Find Format (Phase 62.2): bold, from Find and Replace's Format... button.
        _window.Execute(AppCommand.Replace);
        Pump();
        if (_window.OwnedWindows.OfType<FindReplaceWindow>().LastOrDefault() is { } finder)
        {
            typeof(FindReplaceWindow).GetMethod("OnFormat", Priv)!.Invoke(finder, new object?[] { null, new RoutedEventArgs() });
            Pump();
            if (finder.OwnedWindows.OfType<FindFormatWindow>().LastOrDefault() is { } format)
            {
                format.FindControl<CheckBox>("BoldBox")!.IsChecked = true;
                Pump();
                Shot(format, "dialog-find-format");
                format.Close();
                Pump();
            }
            finder.Close();
            Pump();
        }
        typeof(MainWindow).GetField("_findWindow", Priv)?.SetValue(_window, null);
        Pump();

        _window.Execute(AppCommand.PageSetup);
        Dialog<Window>("dialog-page-setup");
        _window.Execute(AppCommand.HeaderFooter);
        Dialog<Window>("dialog-header-footer", d =>
        {
            if (d.FindControl<TextBox>("FooterCenter") is { } centre) centre.Text = "Page {page} of {pages}";
            if (d.FindControl<TextBox>("HeaderRight") is { } right) right.Text = "{name}";
        });

        _window.Execute(AppCommand.Print);
        Dialog<Window>("dialog-print", d =>
        {
            // Never a real printer's name in the manual: the PDF printer, if there is one.
            if (d.FindControl<ComboBox>("PrinterBox") is { } printers)
            {
                var pdf = printers.Items.Cast<object?>().FirstOrDefault(i => i?.ToString()?.Contains("PDF", StringComparison.OrdinalIgnoreCase) == true);
                if (pdf != null) printers.SelectedItem = pdf;
                else printers.IsVisible = false;
            }
        });

        _window.Execute(AppCommand.PrintPreview);
        Dialog<Window>("dialog-print-preview");

        _window.Execute(AppCommand.InsertTable);
        Dialog<Window>("dialog-insert-table");

        Editor.SetSelection(Editor.Text.Length, Editor.Text.Length);
        Click("OnInsertEquation");
        Dialog<EquationWindow>("dialog-equation", d =>
        {
            d.FindControl<TextBox>("LatexBox")!.Text = @"x = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}";
            Pump();
        });

        Press(PhysicalKey.F, RawInputModifiers.Control | RawInputModifiers.Alt);
        Dialog<NoteWindow>("dialog-footnote", d =>
        {
            var noteEditor = d.FindControl<DocumentEditor>("NoteEditor")!;
            noteEditor.Document = new TextDocument(new[]
            {
                new Paragraph(new[]
                {
                    new Run("Smith, ", CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 10 }),
                    new Run("A History of Allotments", CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 10, Italic = true }),
                    new Run(", 1987, p. 12.", CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 10 }),
                }),
            });
        });

        // Picture Size, with the picture selected.
        var pictureAt = -1;
        for (var i = 0; i < Editor.Text.Length; i++)
            if (Editor.Text[i] == Run.ObjectReplacement && Editor.Document.EquationAt(i) == null && Editor.Document.NoteAt(i) == null) { pictureAt = i; break; }
        if (pictureAt >= 0)
        {
            Editor.SetSelection(pictureAt, pictureAt + 1);
            Pump();
            Click("OnImageSize");
            Dialog<Window>("dialog-picture-size");
        }

        Click("OnInsertStatBlock");
        Dialog<StatBlockWindow>("dialog-stat-block");

        Click("OnSrdLibrary");
        Dialog<SrdLibraryWindow>("dialog-srd-library", d => d.FindControl<TextBox>("SearchBox")!.Text = "dragon");

        Click("OnEncounterBuilder");
        Dialog<EncounterWindow>("dialog-encounter", d =>
        {
            d.FindControl<TextBox>("CountBox")!.Text = "4";
            d.FindControl<TextBox>("LevelBox")!.Text = "3";
            var add = typeof(EncounterWindow).GetMethod("OnAdd", Priv)!;
            foreach (var (name, times) in new[] { ("bugbear warrior", 2), ("goblin boss", 1) })
            {
                d.FindControl<TextBox>("SearchBox")!.Text = name;
                Pump();
                for (var n = 0; n < times; n++) add.Invoke(d, new object?[] { null, new RoutedEventArgs() });
            }
        });

        // Version History, with three versions kept (each with a comment, so each is kept), on dates the same every build.
        var saved = new DateTime(2026, 10, 30, 9, 15, 0, DateTimeKind.Local);
        foreach (var (days, comment) in new[] { (0, "First draft"), (2, "After the playtest"), (5, "Sent to the editor") })
            DocumentHistory.Record(Editor.Document, "A. Gardener", comment, saved.AddDays(days).AddHours(days));
        Click("OnVersionHistory");
        Dialog<VersionsWindow>("dialog-versions");
        Editor.Document.History = Array.Empty<DocumentVersion>();

        // The Font dialog, on the first word, small caps and a wavy red underline ticked to show in its preview.
        Editor.SetSelection(0, Math.Min(5, Editor.Document.Length));
        Click("OnFontDialog");
        Dialog<FontWindow>("dialog-font", d =>
        {
            d.FindControl<CheckBox>("SmallCapsBox")!.IsChecked = true;
            d.FindControl<ComboBox>("UnderlineBox")!.SelectedIndex = Array.FindIndex(FontWindow.Underlines, u => u.Style == UnderlineStyle.Wavy);
        });
        Editor.SetSelection(0, 0);

        // The ruler over a paragraph with a hanging indent and a stop of each kind; then the Tabs dialog on it.
        {
            var georgia = CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 };
            var stops = new TabStops(new[]
            {
                new TabStop(144), new TabStop(252, TabAlignment.Center), new TabStop(360, TabAlignment.Decimal, TabLeader.Dots),
                new TabStop(432, TabAlignment.Right),
            });
            var heads = new TabStops(stops.Select(t => t with { Leader = TabLeader.None, Alignment = t.Alignment == TabAlignment.Decimal ? TabAlignment.Right : t.Alignment }));
            var note = ParagraphFormat.Default with { IndentLeft = 54, FirstLineIndent = -54, SpaceBefore = 10 };
            Show(new TextDocument(new[]
            {
                new Paragraph("Item\tName\tKept\tPrice\tQty", georgia with { Bold = true }, ParagraphFormat.Default with { Tabs = heads }),
                new Paragraph("1.\tApples\tFresh\t3.50\t12", georgia, ParagraphFormat.Default with { Tabs = stops }),
                new Paragraph("2.\tPears\tStored\t12.75\t6", georgia, ParagraphFormat.Default with { Tabs = stops }),
                new Paragraph("3.\tQuinces\tPreserved\t110.00\t140", georgia, ParagraphFormat.Default with { Tabs = stops }),
                new Paragraph("Note:\tPrices are by the crate, and quinces by the box of six, delivered on the first Saturday of the month.", georgia, note),
            }));
            Pump();
            var row = Editor.Document.StartOfParagraph(2) + 2;
            Editor.SetSelection(row, row);   // in a row of the list, its four stops on the ruler
            Pump();
            ShotOf(_window.FindControl<Border>("RulerBorder")!, "ruler", below: 190);
            Click("OnTabsDialog");
            Dialog<TabsWindow>("dialog-tabs", d =>
            {
                d.FindControl<ListBox>("StopList")!.SelectedIndex = 2;
            });

            // The Paragraph dialog on the note, a hanging indent, spaced exactly; then Borders and Shading, ruled double above and below and shaded.
            var noteAt = Editor.Document.StartOfParagraph(4) + 2;
            Editor.SetSelection(noteAt, noteAt);
            Editor.ApplyParagraphFormat(f => f with { LineRule = LineSpacingRule.Exactly, LinePoints = 16 });
            Click("OnParagraphDialog");
            Dialog<ParagraphWindow>("dialog-paragraph");
            Editor.ApplyParagraphFormat(f => f with { Box = new ParagraphBox { Edges = BoxEdges.TopBottom, Style = BorderStyle.Double, BorderWidth = 0.75, Border = "#1F5FA8", Fill = "#EEF4FB" } });
            Click("OnBordersDialog");
            Dialog<BordersWindow>("dialog-borders");

            // A style of the user's own, made from the note, in the Styles dialog; then being modified.
            var noteStyle = StyleSheet.FromFormatting("Price Note", Editor.CurrentFormat, Editor.CurrentParagraphFormat, new ParagraphStyle { NextStyle = StyleSheet.NormalStyle });
            var restyled = StyleSheet.Redefine(Editor.Document.Styles.With(noteStyle), Editor.Document.Paragraphs, "Price Note", noteStyle);
            Editor.RestyleDocument(restyled.Paragraphs.Select((p, i) => i == 4 ? new Paragraph(p.Runs, p.Format with { StyleName = "Price Note" }) : p).ToList(),
                                   new DocumentState(restyled.Sheet, Editor.Document.Adventure, Editor.Document.Comments, Editor.Document.FinalSection));
            Editor.SetSelection(noteAt, noteAt);
            Click("OnStylesDialog");
            Dialog<StylesWindow>("dialog-styles", d => d.FindControl<ListBox>("StyleList")!.SelectedItem = "Price Note");
            _ = StyleWindow.ShowAsync(_window, Editor.Document.Styles.Get("Price Note"), Editor.Document.Styles, "Price Note", Editor, _ => new ColorPickerFlyout("Automatic"));
            Dialog<StyleWindow>("dialog-style");

            // Formatting marks shown, over a short worksheet with its answers hidden.
            var sheet = CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 13 };
            Show(new TextDocument(new[]
            {
                new Paragraph("Garden quiz", sheet with { Bold = true, FontSize = 16 }),
                new Paragraph(new[] { new Run("1.\tWhich month are seed potatoes chitted?  ", sheet), new Run("February", sheet with { Hidden = true, Foreground = "#C00000" }) },
                              ParagraphFormat.Default with { IndentLeft = 27, FirstLineIndent = -27, SpaceAfter = 6 }),
                new Paragraph(new[] { new Run("2.\tName two crops for a shady bed." + TextDocument.LineBreak + "(Two will do.)  ", sheet), new Run("Lettuce and chard", sheet with { Hidden = true, Foreground = "#C00000" }) },
                              ParagraphFormat.Default with { IndentLeft = 27, FirstLineIndent = -27, SpaceAfter = 6 }),
                new Paragraph("", sheet),
            }));
            Click("OnToggleMarks");
            Pump();
            ShotOf((Control)Editor.Parent!, "formatting-marks", below: 0);
            Click("OnToggleMarks");
            Pump();

            // Captions under two pictures and a table, and a table of figures listing the pictures'.
            var figureSheet = StyleSheet.CreateDefault(sheet with { FontSize = 12 });
            var figureBody = figureSheet.Get(StyleSheet.NormalStyle).Character;
            var captionStyle = figureSheet.Get(Captions.CaptionStyle);
            Run Sketch() => Run.ForImage(new ImageContent
            {
                Data = Convert.ToBase64String(SamplePicture()), Format = "png", PixelWidth = 480, PixelHeight = 320,
                Width = 120, Height = 80, Wrap = ImageWrap.None, AltText = "A sketch of the garden",
            }, figureBody);
            var figures = new TextDocument(new[]
            {
                new Paragraph(new[] { Run.ForToc(new TocContent { Title = "Figures", Caption = "Figure", Levels = 1 }, figureBody) }),
                new Paragraph(new[] { new Run("The garden through the year, as drawn by the allotment's children.", figureBody) },
                              ParagraphFormat.Default with { SpaceBefore = 14, SpaceAfter = 6 }),
                new Paragraph(new[] { Sketch() }),
                Captions.Make("Figure", PageNumberFormat.Decimal, "The garden in May", captionStyle),
                new Paragraph(new[] { Sketch() }),
                Captions.Make("Figure", PageNumberFormat.Decimal, "The same bed in August", captionStyle),
            }) { Styles = figureSheet, PageSetup = PageSetup.Default };
            Show(figures);
            View(EditorViewMode.Page);
            ShotOf((Control)Editor.Parent!, "captions", below: 0);
            // The Caption dialog, for a third picture after the second caption.
            var afterSecond = Editor.Document.StartOfParagraph(5);
            Editor.SetSelection(afterSecond, afterSecond);
            Click("OnInsertCaption");
            Dialog<CaptionWindow>("dialog-caption", d => d.FindControl<TextBox>("WordsBox")!.Text = "Seed heads in October");

            // An index: a few marked paragraphs, a page break, the index in Word's two columns; then the Mark Index Entry dialog.
            Run Marked(string entry, string? see = null) => Run.ForIndexMark(new IndexMarkContent(entry, see), figureBody);
            Run Words(string text) => new(text, figureBody);
            var indexed = new TextDocument(new[]
            {
                new Paragraph(new[] { Words("Apples"), Marked("Apples"), Words(" grow best against a south wall; the green ones"), Marked("Apples:Green"), Words(" keep longest.") }),
                new Paragraph(new[] { Words("Pears"), Marked("Pears", "See Fruit trees"), Words(" are grown the same way as apples"), Marked("Apples:Training"), Words(".") }),
                new Paragraph(new[] { Words("Carrots"), Marked("Carrots"), Words(" want light soil, and beetroot"), Marked("Beetroot"), Words(" a little lime.") }),
                new Paragraph(new[] { Words("Fruit trees"), Marked("Fruit trees"), Words(" are pruned in winter"), Marked("Pruning:Winter"), Words("; plums"), Marked("Plums"), Words(" in summer"), Marked("Pruning:Summer"), Words(".") }),
                new Paragraph(new[] { Words("Index") }, ParagraphFormat.Default with { SpaceBefore = 14, SpaceAfter = 6 }),
                new Paragraph(new[] { Run.ForIndex(new IndexContent(), figureBody) }),
            }) { Styles = figureSheet, PageSetup = PageSetup.Default };
            Show(indexed);
            View(EditorViewMode.Page);
            ShotOf((Control)Editor.Parent!, "index", below: 0);
            Editor.SetSelection(0, "Apples".Length);
            Click("OnMarkIndexEntry");
            Dialog<MarkIndexWindow>("dialog-mark-index", d => d.FindControl<TextBox>("SubBox")!.Text = "Green");

            // Citations (Phase 58): a few cited paragraphs and the bibliography below in APA; then the Sources and Create Source dialogs.
            var gardenSources = new[]
            {
                new Source { Tag = "Smi19", Type = SourceType.Book, Authors = new[] { new Person("Smith", "John", "A.") }, Title = "The Art of Gardening", Year = "2019", City = "London", Publisher = "Green Press" },
                new Source { Tag = "Tay20", Type = SourceType.JournalArticle, Authors = new[] { new Person("Taylor", "Emma", "R.") }, Title = "Pollinators in Decline",
                             JournalName = "Journal of Ecology", Year = "2020", Volume = "45", Issue = "3", Pages = "112-130" },
                new Source { Tag = "Wil18", Type = SourceType.BookSection, Authors = new[] { new Person("Wilson", "Mark") }, Editors = new[] { new Person("Clarke", "Ruth") },
                             Title = "Composting Basics", BookTitle = "The Gardener's Handbook", Year = "2018", City = "Boston", Publisher = "Leaf Publishing", Pages = "45-67" },
                new Source { Tag = "Roy22", Type = SourceType.InternetSite, Corporate = "Royal Horticultural Society", Title = "Pruning Roses", InternetSiteTitle = "RHS",
                             Year = "2022", Month = "June", Day = "5", YearAccessed = "2024", MonthAccessed = "March", DayAccessed = "3", Url = "https://www.rhs.org.uk/pruning" },
            };
            Run Cite(string tag, string pages = "") => Run.ForCitation(new CitationContent(tag, pages), figureBody);
            var cited = new TextDocument(new[]
            {
                new Paragraph(new[] { Words("A south wall gives fruit the warmth it needs "), Cite("Smi19", "23"), Words(", and bees do the rest "), Cite("Tay20"), Words(".") }),
                new Paragraph(new[] { Words("Compost is made in layers "), Cite("Wil18"), Words("; roses are pruned in late winter "), Cite("Roy22"), Words(".") }),
                new Paragraph(new[] { Words("Bibliography") }, ParagraphFormat.Default with { SpaceBefore = 14, SpaceAfter = 6 }),
                new Paragraph(new[] { Run.ForBibliography(new BibliographyContent(), figureBody) }, ParagraphFormat.Default with { SpaceAfter = 6 }),
            }) { Styles = figureSheet, PageSetup = PageSetup.Default, Sources = gardenSources };
            Show(cited);
            View(EditorViewMode.Page);
            ShotOf((Control)Editor.Parent!, "citations", below: 0);
            Editor.SetSelection(Editor.Document.Paragraphs[0].Length, Editor.Document.Paragraphs[0].Length);
            Click("OnInsertCitation");
            Dialog<SourcesWindow>("dialog-sources", d => { d.FindControl<ListBox>("SourceList")!.SelectedIndex = 1; d.FindControl<TextBox>("PagesBox")!.Text = "114"; });
            Click("OnManageSources");
            Pump();
            if (_window.OwnedWindows.OfType<SourcesWindow>().LastOrDefault() is { } manager)
            {
                typeof(SourcesWindow).GetMethod("OnEdit", Priv)!.Invoke(manager, new object?[] { null, new RoutedEventArgs() });
                Pump();
                if (manager.OwnedWindows.OfType<SourceWindow>().LastOrDefault() is { } edit) { Shot(edit, "dialog-source"); edit.Close(); Pump(); }
                manager.Close();
                Pump();
            }

            // The thesaurus (Phase 59): "happy" looked up, glad chosen.
            Thesaurus.Shared.Wait();
            Show(new TextDocument(new[] { new Paragraph(new[] { Words("A happy gardener is a busy one.") }) }) { Styles = figureSheet, PageSetup = PageSetup.Default });
            Editor.SetSelection(5, 5);
            Click("OnThesaurus");
            Dialog<ThesaurusWindow>("dialog-thesaurus", d => d.FindControl<ListBox>("SynonymList")!.SelectedItem = "glad");

            // Envelopes and labels (Phase 60): the dialog's two tabs, an envelope before a letter, a sheet of labels.
            const string delivery = "Ms Rosa Gardener\n12 Orchard Lane\nAppleton, WI 54911";
            const string sender = "Allotment Society\n3 Shed Row\nGreenfield, IN 46140";
            Show(new TextDocument(new[] { new Paragraph(new[] { Words("Dear Ms Gardener,") }) }) { Styles = figureSheet, PageSetup = PageSetup.Default });
            Click("OnEnvelopes");
            Dialog<EnvelopesWindow>("dialog-envelopes", d =>
            {
                d.FindControl<TextBox>("DeliveryBox")!.Text = delivery.Replace("\n", Environment.NewLine);
                d.FindControl<TextBox>("ReturnBox")!.Text = sender.Replace("\n", Environment.NewLine);
            });
            var envelopeSheet = Envelopes.WithStyles(figureSheet);
            Show(new TextDocument(Envelopes.AddTo(new[] { new Paragraph(new[] { Words("Dear Ms Gardener,") }) },
                new EnvelopeOptions { Delivery = delivery, Return = sender }, envelopeSheet)) { Styles = envelopeSheet, PageSetup = PageSetup.Default });
            View(EditorViewMode.Page);
            ShotOf((Control)Editor.Parent!, "envelope", below: 0);
            Click("OnLabels");
            Dialog<EnvelopesWindow>("dialog-labels", d => d.FindControl<TextBox>("LabelTextBox")!.Text = delivery.Replace("\n", Environment.NewLine));
            Show(Labels.Document(new LabelOptions { Text = delivery }, figureSheet));
            View(EditorViewMode.Page);
            ShotOf((Control)Editor.Parent!, "labels", below: 0);

            // Convert Text to Table (Phase 61): three tabbed lines, Word's guess shown.
            Show(new TextDocument(new[] { "Bed\tCrop\tSown", "1\tRunner beans\tMay", "2\tKale\tJune" }
                .Select(t => new Paragraph(new[] { Words(t) })).ToList()) { Styles = figureSheet, PageSetup = PageSetup.Default });
            Editor.SetSelection(0, Editor.Document.Length);
            Click("OnConvertTextToTable");
            Dialog<ConvertTableWindow>("dialog-text-to-table");

            // Table Styles (Phase 61.2): the same lines as a table, Grid Table 4 - Accent 1 chosen.
            Editor.SetSelection(0, Editor.Document.Length);
            Editor.ConvertTextToTable(TableSeparator.Tabs, '-', 3, TableFit.Fixed);
            Click("OnTableStyles");
            Dialog<TableStylesWindow>("dialog-table-styles", d => d.FindControl<ListBox>("StyleList")!.SelectedItem = "Grid Table 4 - Accent 1");

            // Formula (Phase 61.3): beds and yields, the caret under the numbers.
            Show(new TextDocument(new[] { "Bed\tYield (kg)", "1\t12", "2\t9", "Total\t" }
                .Select(t => new Paragraph(new[] { Words(t) })).ToList()) { Styles = figureSheet, PageSetup = PageSetup.Default });
            Editor.SetSelection(0, Editor.Document.Length);
            Editor.ConvertTextToTable(TableSeparator.Tabs, '-', 2, TableFit.Fixed);
            Editor.SetSelection(Editor.Document.StartOfParagraph(8), Editor.Document.StartOfParagraph(8));
            Click("OnFormula");
            Dialog<FormulaWindow>("dialog-formula");

            // Numbered headings and a legal list, a contents above them; then the gallery and Define New.
            Paragraph Styled(string style, string text) =>
                new(new[] { new Run(text, figureSheet.Get(style).Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, figureSheet.Get(style)));
            Show(new TextDocument(new[]
            {
                new Paragraph(new[] { Run.ForToc(new TocContent { Levels = 2 }, figureBody) }),
                Styled("Heading 1", "The plot"), Styled(StyleSheet.NormalStyle, "Twelve beds, a shed and a water butt."),
                Styled("Heading 2", "Beds"), Styled(StyleSheet.NormalStyle, "Dig"), Styled(StyleSheet.NormalStyle, "Manure"), Styled(StyleSheet.NormalStyle, "Rake level"),
                Styled("Heading 2", "Paths"), Styled("Heading 1", "The year"), Styled(StyleSheet.NormalStyle, "Sow in spring."),
            }) { Styles = figureSheet, PageSetup = PageSetup.Default });
            View(EditorViewMode.Page);
            Editor.SetSelection(Editor.Document.StartOfParagraph(4), Editor.Document.StartOfParagraph(6) + Editor.Document.Paragraphs[6].Length);
            Editor.ApplyListDefinition(ListLibrary.Legal);
            Editor.SetSelection(Editor.Document.StartOfParagraph(5), Editor.Document.StartOfParagraph(5));
            Editor.ChangeListLevel(+1);
            Editor.ApplyListDefinition(ListLibrary.NumberedHeadings);
            Editor.SetSelection(0, 0);
            Pump();
            ShotOf((Control)Editor.Parent!, "numbered-headings", below: 0);
            Editor.SetSelection(Editor.Document.StartOfParagraph(4), Editor.Document.StartOfParagraph(4));
            Click("OnMultilevelList");
            Dialog<ListGalleryWindow>("dialog-multilevel-list", d => d.FindControl<ListBox>("SchemeList")!.SelectedIndex = 4);
            _ = ListDefineWindow.ShowAsync(_window, ListLibrary.Legal, () => Task.FromResult<(string, string?)?>(null));
            Dialog<ListDefineWindow>("dialog-define-list", d => d.FindControl<ListBox>("LevelList")!.SelectedIndex = 1);

            // A drop cap three lines tall, and its dialog.
            Show(new TextDocument(new[]
            {
                new Paragraph(new[] { new Run("Once upon a time there was a garden at the edge of the town, where the beans grew taller than the shed and the marrows " +
                                              "were as fat as pigs; and every summer the gardener, who was old and slow, sat in the shade of the apple tree and watched it all " +
                                              "grow without him, as gardens do.", figureBody) },
                              ParagraphFormat.Default with { DropCap = new DropCap(DropCapKind.Dropped, 3, 2) }),
            }) { Styles = figureSheet, PageSetup = PageSetup.Default });
            View(EditorViewMode.Page);
            Editor.SetSelection(Editor.Document.Length, Editor.Document.Length);
            Pump();
            ShotOf((Control)Editor.Parent!, "drop-cap", below: 0);
            Editor.SetSelection(3, 3);
            Click("OnDropCap");
            Dialog<DropCapWindow>("dialog-drop-cap");

            // Insert > Date and Time, on a day that stays the same every build.
            var realClock = SharpWriter.Model.DateFields.Clock;
            SharpWriter.Model.DateFields.Clock = () => new DateTime(2026, 4, 18, 10, 30, 0);
            Click("OnInsertDateTime");
            Dialog<DateTimeWindow>("dialog-date-time", d =>
            {
                d.FindControl<ListBox>("FormatList")!.SelectedIndex = 1;
                d.FindControl<CheckBox>("UpdateBox")!.IsChecked = true;
            });
            SharpWriter.Model.DateFields.Clock = realClock;

            // A watermark and a page border (Phase 53), and their dialogs.
            var marked = new TextDocument(new[]
            {
                new Paragraph(new[] { new Run("Quarterly Report", figureBody with { FontSize = 20, Bold = true }) }),
                new Paragraph(new[] { new Run("The garden's figures for the spring, before the committee has seen them.", figureBody) }),
            }) { Styles = figureSheet, PageSetup = PageSetup.Default };
            marked.FinalSection = marked.FinalSection with
            {
                Watermark = new SharpWriter.Model.Watermark { Text = "DRAFT" },
                PageBorder = new SharpWriter.Model.PageBorder { Style = BorderStyle.Double, Width = 1.5, Colour = "#0070C0" },
            };
            Show(marked);
            View(EditorViewMode.Page);
            Editor.Zoom = 0.5;
            Pump();
            ShotOf((Control)Editor.Parent!, "watermark-page", below: 0);
            Editor.Zoom = 1;
            Pump();
            Click("OnWatermark");
            Dialog<WatermarkWindow>("dialog-watermark");
            Click("OnPageBorders");
            Dialog<PageBordersWindow>("dialog-page-borders");

            // Line numbers (Phase 54): a poem numbered every line, its title left out, and the dialog.
            var poem = new TextDocument(new[]
            {
                new Paragraph(new[] { new Run("The Gardener's Year", figureBody with { Bold = true }) }, ParagraphFormat.Default with { SuppressLineNumbers = true }),
                new Paragraph(new[] { new Run("In March the beds are turned and fed,", figureBody) }),
                new Paragraph(new[] { new Run("in April seed goes in the row;", figureBody) }),
                new Paragraph(new[] { new Run("by June the beans are overhead,", figureBody) }),
                new Paragraph(new[] { new Run("and all that summer, watch them grow.", figureBody) }),
                new Paragraph(new[] { new Run("") }),
                new Paragraph(new[] { new Run("September fills the barrow twice;", figureBody) }),
                new Paragraph(new[] { new Run("October clears the ground for frost.", figureBody) }),
            }) { Styles = figureSheet, PageSetup = PageSetup.Default };
            poem.FinalSection = poem.FinalSection with { LineNumbers = new SharpWriter.Model.LineNumbering() };
            Show(poem);
            View(EditorViewMode.Page);
            Editor.SetSelection(0, 0);
            Pump();
            ShotOf((Control)Editor.Parent!, "line-numbers", below: 0);
            Click("OnLineNumbers");
            Dialog<LineNumbersWindow>("dialog-line-numbers");

            // Hyphenation (Phase 55): a justified paragraph, its long words broken, and the dialog.
            var hyphenated = new TextDocument(new[]
            {
                new Paragraph(new[] { new Run("The committee's comprehensive reorganization of the allotments necessitated considerable experimentation, " +
                                              "unquestionably complicating the arrangements between neighbouring gardeners and characteristically " +
                                              "overwhelming the volunteers responsible for the watering rota throughout the summer.", figureBody) },
                              ParagraphFormat.Default with { Alignment = ParagraphAlignment.Justify }),
            }) { Styles = figureSheet, PageSetup = PageSetup.Default with { MarginLeft = 216, MarginRight = 216 }, Hyphenation = HyphenationSettings.Default with { Automatic = true } };
            Show(hyphenated);
            View(EditorViewMode.Page);
            Editor.SetSelection(0, 0);
            Pump();
            ShotOf((Control)Editor.Parent!, "hyphenation", below: 0);
            Click("OnHyphenation");
            Dialog<HyphenationWindow>("dialog-hyphenation", d => d.FindControl<CheckBox>("AutoBox")!.IsChecked = true);

            // The Sort dialog, for a few paragraphs of names and numbers split by tabs.
            Load(TextDocument.FromText("Plums\t9\nApples\t100\nFigs\t30\nPears\t12"));
            Editor.SelectAll();
            Click("OnSort");
            Dialog<SortWindow>("dialog-sort", d =>
            {
                d.FindControl<ComboBox>("Field1")!.SelectedIndex = 2;
                d.FindControl<ComboBox>("Type1")!.SelectedIndex = 1;
                d.FindControl<ComboBox>("Order1")!.SelectedIndex = 1;
            });

            // Paste Special, for a copy made in #Writer: its forms, Unformatted Text chosen.
            Load(TextDocument.FromText("Roses want sun and a rich soil."));
            Editor.SetSelection(0, 5);
            var copied = Editor.CopyAsync();
            for (var wait = 0; wait < 200 && !copied.IsCompleted; wait++) { Pump(); System.Threading.Thread.Sleep(5); }
            Click("OnPasteSpecial");
            for (var wait = 0; wait < 60 && !_window.OwnedWindows.OfType<PasteSpecialWindow>().Any(); wait++) { Pump(); System.Threading.Thread.Sleep(5); }
            Dialog<PasteSpecialWindow>("dialog-paste-special", d => d.FindControl<ListBox>("FormList")!.SelectedIndex = 2);
        }

        // The dice roller after a few rolls, with dice that come up the same every build.
        var throws = new Queue<int>(new[] { 6, 1, 5, 3, 17, 9, 4, 3, 11 });
        var realThrow = Dice.Throw;
        Dice.Throw = sides => Math.Min(throws.Count > 0 ? throws.Dequeue() : 1, sides);
        Click("OnDiceRoller");
        Dialog<DiceWindow>("dialog-dice", d =>
        {
            foreach (var roll in new[] { "4d6dl1", "adv+5", "2d6+1", "d24+2" }) d.Roll(roll);
        });
        Dice.Throw = realThrow;
        DiceWindow.History.Clear();

        Editor.Document.Properties = new SharpWriter.Model.DocumentProperties
        {
            Title = "The Garden", Subject = "Roses and how to grow them", Author = "A. Gardener", Keywords = "roses, soil, pruning",
            Description = "Notes for the spring.", Created = new DateTime(2026, 10, 19, 9, 30, 0), Modified = new DateTime(2026, 10, 26, 14, 5, 0), LastModifiedBy = "A. Gardener",
        };
        Click("OnProperties");
        Dialog<PropertiesWindow>("dialog-properties");

        // A link being made: words selected, Ctrl+K, an address typed.
        var linked = TextDocument.FromText("Read the growing guide before you prune.");
        linked.MapCharacterFormat(0, linked.Length, f => f with { FontFamily = "Georgia", FontSize = 12 });
        Load(linked);
        Editor.SetSelection(9, 22);
        Click("OnInsertHyperlink");
        Dialog<HyperlinkWindow>("dialog-hyperlink", d => d.FindControl<TextBox>("AddressBox")!.Text = "www.example.com/roses");

        // And one to a heading in the document.
        var guide = new TextDocument(new[]
        {
            new Paragraph("See the pruning guide below."),
            new Paragraph("Pruning Roses").WithFormat(StyleSheet.ApplyTo(ParagraphFormat.Default, StyleSheet.CreateDefault().Get("Heading 1"))),
            new Paragraph("Cut above an outward-facing bud."),
        }) { Styles = StyleSheet.CreateDefault() };
        Load(guide);
        Editor.SetSelection(8, 21);
        Click("OnInsertHyperlink");
        Dialog<HyperlinkWindow>("dialog-hyperlink-place", d => d.FindControl<ComboBox>("PlaceBox")!.SelectedIndex = 0);

        // A cross-reference to the same heading, going in after "See".
        Load(guide);
        Editor.SetSelection(4, 4);
        Click("OnInsertCrossRef");
        Dialog<CrossRefWindow>("dialog-cross-reference", d => d.FindControl<ListBox>("HeadingList")!.SelectedIndex = 0);

        // Mail merge, with a list attached and a letter using it.
        var people = Path.Combine(Path.GetTempPath(), "sharpwriter-manual-people.csv");
        File.WriteAllText(people, "FirstName,LastName,Town,Amount\nAda,Lovelace,London,£40\nAlan,Turing,\"Milton Keynes, Bucks\",£25\nGrace,Hopper,Arlington,£60\n");
        var letter = TextDocument.FromText("Dear «FirstName» «LastName»,\n\nThank you for your gift of «Amount» to the garden at «Town». It will buy roses for the spring.\n\nWith thanks,\nThe Garden");
        letter.Styles = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 });
        letter.MailMerge = new MailMergeSettings { DataSource = people, Fields = new[] { "FirstName", "LastName", "Town", "Amount" } };
        Show(letter);
        Click("OnMailMerge");
        Dialog<MailMergeWindow>("dialog-mail-merge");
        File.Delete(people);

        Click("OnNewFromTemplate");
        Dialog<TemplatesWindow>("dialog-templates", d => d.FindControl<ListBox>("TemplateList")!.SelectedIndex = 4);   // Report

        Click("OnAutoCorrectOptions");
        Dialog<AutoCorrectWindow>("dialog-autocorrect");

        Click("OnMoreSymbols");
        Dialog<SymbolWindow>("dialog-symbol", d => d.FindControl<TextBox>("SearchBox")!.Text = "arrow");

        _window.Execute(AppCommand.WordCount);
        Dialog<Window>("dialog-word-count");
        _window.Execute(AppCommand.GoTo);
        Dialog<Window>("dialog-goto");
        _window.Execute(AppCommand.Help);
        Dialog<Window>("dialog-keyboard");
    }

    static void TabShots()
    {
        Show(Report(picture: false));
        _window.Execute(AppCommand.New);
        Pump();
        var letter = new Builder();
        letter.Styled("Heading 1", "Letter to the council");
        letter.Para(letter.R("Dear Councillor,"));
        letter.Para(letter.R("Thank you for visiting the garden on Saturday."));
        Load(letter.Build());
        _window.CurrentTab.Modified = true;

        _window.Execute(AppCommand.New);
        Pump();
        var list = new Builder();
        list.Para(list.R("Shopping: twine, netting, seed trays"));
        Load(list.Build());

        _window.Execute(AppCommand.PreviousDocument);
        Pump();
        Invoke("UpdateTitle");
        Shot(_window, "tabs");
        foreach (var t in _window.Tabs) t.Modified = false;
    }

    static void TextScreenShots()
    {
        Show(Report(picture: false));
        Theme("dos");
        View(EditorViewMode.Text);
        Shot(_window, "text-screen");

        Press(PhysicalKey.F, RawInputModifiers.Alt);
        Shot(_window, "text-menu");
        Press(PhysicalKey.Escape);
        Press(PhysicalKey.Escape);

        Press(PhysicalKey.H, RawInputModifiers.Control);
        Shot(_window, "text-find");
        Press(PhysicalKey.Escape);

        View(EditorViewMode.Page);
        Theme("modern");
    }

    static void ThemeShots()
    {
        Show(Report());
        var themes = new[] { "modern", "modern-dark", "dos", "amber", "green", "mac", "next", "atari", "amiga" };
        _window.Width = 900;
        _window.Height = 600;
        foreach (var theme in themes)
        {
            Theme(theme);
            View(EditorViewMode.Page);
            Shot(_window, "theme-" + theme);
        }
        Theme("modern");
        _window.Width = 1100;
        _window.Height = 760;
    }

    // ========================================
    // BUILDING A DOCUMENT
    // ========================================

    /// <summary>
    /// A document put together paragraph by paragraph, in Georgia with the
    /// default styles, the way the app would hold it after typing.
    /// </summary>
    sealed class Builder
    {
        static readonly CharacterFormat BodyFont = CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 };
        readonly StyleSheet _styles = StyleSheet.CreateDefault(BodyFont);
        readonly List<Paragraph> _paragraphs = new();
        int _tables;

        CharacterFormat Body => _styles.Get(StyleSheet.NormalStyle).Character;
        ParagraphFormat Normal => StyleSheet.ApplyTo(ParagraphFormat.Default, _styles.Get(StyleSheet.NormalStyle));

        public Run R(string text, Func<CharacterFormat, CharacterFormat>? format = null) =>
            new(text, format == null ? Body : format(Body));

        public void Styled(string style, string text)
        {
            var s = _styles.Get(style);
            _paragraphs.Add(new Paragraph(new[] { new Run(text, s.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, s)));
        }

        public void Para(params Run[] runs) => _paragraphs.Add(new Paragraph(runs, Normal));

        public void List(ListKind kind, params string[] items)
        {
            foreach (var item in items)
                _paragraphs.Add(new Paragraph(new[] { R(item) }, Normal with { List = kind }));
        }

        public void Table(string[] header, params string[][] rows)
        {
            var cells = rows.Prepend(header).SelectMany(r => r).ToList();
            var table = TableOperations.BuildTable(++_tables, rows.Length + 1, header.Length, Body, new TableFormat { HeaderRows = 1 });
            var built = table.Paragraphs.Skip(1).ToList();   // the first is the one a table merges into
            for (var i = 0; i < cells.Count && i < built.Count; i++)
                built[i] = new Paragraph(new[] { i < header.Length ? R(cells[i], f => f with { Bold = true }) : R(cells[i]) }, built[i].Format);
            _paragraphs.AddRange(built);
        }

        public Run Equation(string latex) => Run.ForEquation(new EquationContent { Latex = latex }, Body);

        public Run Note(string text, NoteKind kind = NoteKind.Footnote) =>
            Run.ForNote(NoteContent.FromText(kind, text, BodyFont with { FontSize = 10 }), Body);

        public Run Picture(ImageWrap wrap) => Run.ForImage(new ImageContent
        {
            Data = Convert.ToBase64String(SamplePicture()),
            Format = "png",
            PixelWidth = 480,
            PixelHeight = 320,
            Width = 150,
            Height = 100,
            Wrap = wrap,
            AltText = "A sketch of the garden",
        }, Body);

        public TextDocument Build()
        {
            var document = new TextDocument(_paragraphs.Count == 0 ? new[] { new Paragraph("", Body) } : _paragraphs) { Styles = _styles };
            document.PageSetup = PageSetup.Default;
            return document;
        }
    }

    /// <summary>A small picture for the samples: sky, a hill, a sun and three flowers.</summary>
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
            foreach (var x in new[] { 110f, 200f, 290f })
            {
                canvas.DrawLine(x, 300, x, 230, stem);
                canvas.DrawCircle(x, 222, 16, bloom);
            }
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}

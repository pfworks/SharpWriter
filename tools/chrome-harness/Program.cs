using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

// Renders real windows so chrome changes can be looked at. Nothing is shown:
// constructing a Window is enough to lay out, and nothing steals focus.
class Program
{
    [STAThread]
    static int Main()
    {
        AppBuilder.Configure<SharpWriter.App>().UsePlatformDetect().SetupWithoutStarting();

        PictureDialog();
        SplitDialog();
        SectionDialogs();
        PrintDialog();
        EquationDialog();
PathfinderDialog();
        NoteDialog();
        FontDialog();
        return 0;
    }

    /// <summary>The Font dialog (39): a superscript, wavy-underlined Georgia in its preview.</summary>
    static void FontDialog()
    {
        var look = new DocumentEditor { Foreground = Avalonia.Media.Brushes.Black, PageBackground = Avalonia.Media.Brushes.White };
        var dialog = new FontWindow();
        typeof(FontWindow).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(dialog, new object?[] { CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 16, Underline = true,
                UnderlineStyle = UnderlineStyle.Wavy, UnderlineColour = "#C00000", SmallCaps = true }, look });
        Render(dialog, 560, "font-dialog");
        Render(dialog, 560, "font-dialog");
    }

    /// <summary>A footnote being edited: its own editor, with formatting in it.</summary>
    static void NoteDialog()
    {
        var look = new DocumentEditor { Foreground = Avalonia.Media.Brushes.Black, PageBackground = Avalonia.Media.Brushes.White };
        var note = new NoteContent
        {
            Kind = NoteKind.Footnote,
            Paragraphs = new[] { new Paragraph(new[] { new Run("Smith, ", CharacterFormat.Default with { FontSize = 11 }),
                                                       new Run("A History of Footnotes", CharacterFormat.Default with { FontSize = 11, Italic = true }),
                                                       new Run(", 2019, p. 12.", CharacterFormat.Default with { FontSize = 11 }) }) },
        };
        var dialog = new NoteWindow();
        typeof(NoteWindow).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(dialog, new object?[] { NoteKind.Footnote, note, "3", look, CharacterFormat.Default });
        Render(dialog, 560, "note-dialog");
        Render(dialog, 560, "note-dialog");
    }

    /// <summary>The Pathfinder stat block dialog (37): a second-edition creature, its lines beside the block they make.</summary>
    static void PathfinderDialog()
    {
        var dialog = new PathfinderStatWindow();
        var look = new DocumentEditor();
        typeof(PathfinderStatWindow).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(dialog, new object?[] { StatBlockContent.Pathfinder2Sample with { Name = "Goblin Warrior" }, false, look, CharacterFormat.Default with { FontFamily = "Cambria", FontSize = 10 } });
        Render(dialog, 860, "pathfinder-stat-dialog");
        Render(dialog, 860, "pathfinder-stat-dialog");
    }
    /// <summary>The equation dialog: an equation with its preview, then LaTeX that will not typeset.</summary>
    static void EquationDialog()
    {
        var dialog = new EquationWindow();
        typeof(EquationWindow).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(dialog, new object?[] { new EquationContent { Latex = @"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}" } });
        // Twice: before its template is applied the window measures its wrap
        // panels unbounded, one long row. Shown, it is templated first.
        Render(dialog, 620, "equation-dialog");
        Render(dialog, 620, "equation-dialog");

        dialog.FindControl<TextBox>("LatexBox")!.Text = @"\frac{1}{";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Render(dialog, 620, "equation-dialog-error");
        Console.WriteLine($"    broken LaTeX: OK enabled {dialog.FindControl<Button>("OkButton")!.IsEnabled}, " +
                          $"error \"{dialog.FindControl<TextBlock>("ErrorText")!.Text}\"");
    }

    /// <summary>
    /// Print with its layout options: as it opens on the default printer, and
    /// with four pages to a sheet, which takes scale away. Never printed.
    /// </summary>
    static void PrintDialog()
    {
        var dialog = new PrintDialogWindow();
        typeof(PrintDialogWindow).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(dialog, new object?[] { 12 });
        Render(dialog, 480, "print-dialog");
        Console.WriteLine($"    printer: {dialog.FindControl<ComboBox>("PrinterBox")!.SelectedItem}, " +
                          $"two-sided offered: {dialog.FindControl<ComboBox>("DuplexBox")!.IsEnabled}, " +
                          $"colour offered: {dialog.FindControl<ComboBox>("ColorBox")!.IsEnabled}");

        dialog.FindControl<ComboBox>("PerSheetBox")!.SelectedIndex = 2;
        dialog.FindControl<RadioButton>("RangeBox")!.IsChecked = true;
        dialog.FindControl<TextBox>("FromBox")!.Text = "2";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();   // TextChanged arrives through the dispatcher
        Render(dialog, 480, "print-dialog-four-up");
        Console.WriteLine($"    four to a sheet: scale offered {dialog.FindControl<ComboBox>("ScaleBox")!.IsEnabled}, " +
                          $"percent {dialog.FindControl<TextBox>("PercentBox")!.IsEnabled}; " +
                          $"summary \"{dialog.FindControl<TextBlock>("SummaryText")!.Text}\"");
    }

    /// <summary>
    /// Page Setup with more than one section, which offers what to apply to,
    /// and Header and Footer for a second section, which offers the previous
    /// section's — the parts sections added.
    /// </summary>
    static void SectionDialogs()
    {
        var page = new PageSetupWindow();
        typeof(PageSetupWindow).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(page, new object?[] { PageSetup.Default });
        page.FindControl<Control>("ApplyToPanel")!.IsVisible = true;
        Render(page, 420, "pagesetup-sections");

        var first = new SectionFormat { Header = new PageFurniture { Left = "Report" } };
        var second = new SectionRegion(1, 3, 5, SectionFormat.Default with { HeaderLinked = true, PageNumberStart = 5 },
                                       first.Header, PageFurniture.Empty, SectionStart.NextPage);
        var furniture = new HeaderFooterWindow();
        typeof(HeaderFooterWindow).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(furniture, new object?[] { second, 2 });
        Render(furniture, 520, "headerfooter-section-2");
        Console.WriteLine($"    header slots editable while linked: {furniture.FindControl<Control>("HeaderSlots")!.IsEnabled}");
        Console.WriteLine($"    restarts at: {furniture.FindControl<RadioButton>("RestartNumberingBox")!.IsChecked} " +
                          $"{furniture.FindControl<NumericUpDown>("StartNumberBox")!.Value}, " +
                          $"number editable: {furniture.FindControl<NumericUpDown>("StartNumberBox")!.IsEnabled}");

        // The first section has nothing to continue from.
        var only = new SectionRegion(0, 0, 5, SectionFormat.Default, PageFurniture.Empty, PageFurniture.Empty, SectionStart.NextPage);
        var single = new HeaderFooterWindow();
        typeof(HeaderFooterWindow).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(single, new object?[] { only, 1 });
        Console.WriteLine($"    first section's first choice: {single.FindControl<RadioButton>("ContinueNumberingBox")!.Content}, " +
                          $"number editable: {single.FindControl<NumericUpDown>("StartNumberBox")!.IsEnabled}");
    }

    /// <summary>
    /// Split Cells on a cell merged three rows tall: once as it opens (the
    /// merge's own shape), and once asked for two rows, which it must refuse
    /// and explain.
    /// </summary>
    static void SplitDialog()
    {
        var cell = new TableCellRef { Row = 1, Column = 0, RowSpan = 3 };

        foreach (var (name, rows) in new[] { ("split-dialog", (string?)null), ("split-dialog-refused", "2") })
        {
            var dialog = new SplitCellsWindow();
            typeof(SplitCellsWindow)
                .GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(dialog, new object?[]
                {
                    cell,
                    new Func<int, int, bool>((r, c) =>
                        r * c > 1 && (3 % r == 0 || r % 3 == 0)),
                });

            if (rows != null)
            {
                dialog.FindControl<TextBox>("RowsBox")!.Text = rows;

                // Typing would raise TextChanged; an unshown window does not.
                typeof(SplitCellsWindow)
                    .GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(dialog, null);
            }

            Render(dialog, 340, name);
            Console.WriteLine($"    Split enabled: {dialog.FindControl<Button>("SplitButton")!.IsEnabled}");
        }
    }

    static void Render(Window dialog, int width, string name)
    {
        dialog.Measure(new Size(width, 600));
        dialog.Arrange(new Rect(0, 0, width, 600));

        var content = (Control)dialog.Content!;
        var w = (int)Math.Ceiling(Math.Max(content.DesiredSize.Width, width));
        var h = (int)Math.Ceiling(content.DesiredSize.Height);

        content.Measure(new Size(w, h));
        content.Arrange(new Rect(0, 0, w, h));

        using var bmp = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        bmp.Render(content);

        var path = Path.Combine(AppContext.BaseDirectory, name + ".png");
        bmp.Save(path);
        Console.WriteLine($"  {name}.png  {w}x{h}  ->  {path}");
    }

    static void PictureDialog()
    {
        var image = new ImageContent
        {
            Data = Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }),
            Format = "png",
            PixelWidth = 400,
            PixelHeight = 300,
            Width = 216,
            Height = 162,
            AltText = "chart",
            Wrap = ImageWrap.Left,
        };

        var dialog = new ImageSizeWindow();

        // Load is private: the dialog is normally driven by ShowAsync.
        typeof(ImageSizeWindow)
            .GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(dialog, new object?[] { image });

        dialog.Measure(new Size(380, 520));
        dialog.Arrange(new Rect(0, 0, 380, 520));

        var content = (Control)dialog.Content!;
        var w = (int)Math.Ceiling(Math.Max(content.DesiredSize.Width, 380));
        var h = (int)Math.Ceiling(content.DesiredSize.Height);

        content.Measure(new Size(w, h));
        content.Arrange(new Rect(0, 0, w, h));

        using var bmp = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        bmp.Render(content);

        var path = Path.Combine(AppContext.BaseDirectory, "picture-dialog.png");
        bmp.Save(path);
        Console.WriteLine($"  picture-dialog.png  {w}x{h}  ->  {path}");
    }
}

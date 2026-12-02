using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Format ▸ Paragraph ▸ Paragraph: Word's dialog. Alignment; the left and
/// right indents and a first-line or hanging one; space before and after and
/// the line spacing, by Word's rules; the line and page breaks; a preview.
/// It shows the first paragraph of the selection; OK changes only what was
/// changed, on every paragraph the selection touches (<see cref="ParagraphLook.Apply"/>).
/// </summary>
public partial class ParagraphWindow : DialogWindowBase
{
    private static readonly string[] Alignments = { "Left", "Centred", "Right", "Justified" };
    private static readonly string[] Specials = { "(none)", "First line", "Hanging" };

    private ParagraphFormat _shown = ParagraphFormat.Default;
    private TabStops? _tabs;
    private CharacterFormat _lettering = CharacterFormat.Default;
    private bool _loading;

    public ParagraphWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The format chosen, or null for Cancel. <paramref name="lettering"/> is the paragraph's text's, for the preview.</summary>
    public static Task<ParagraphFormat?> ShowAsync(Window owner, ParagraphFormat shown, CharacterFormat lettering, DocumentEditor look)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, shown);

        var dialog = new ParagraphWindow();
        dialog.Load(shown, lettering, look);
        return dialog.ShowDialog<ParagraphFormat?>(owner);
    }

    private void Load(ParagraphFormat shown, CharacterFormat lettering, DocumentEditor look)
    {
        _loading = true;
        _shown = shown;
        _tabs = shown.Tabs;
        _lettering = lettering;

        AlignBox.ItemsSource = Alignments;
        AlignBox.SelectedIndex = (int)shown.Alignment;
        LeftBox.Text = Measurement.Inches(shown.IndentLeft);
        RightBox.Text = Measurement.Inches(shown.IndentRight);
        SpecialBox.ItemsSource = Specials;
        SpecialBox.SelectedIndex = shown.FirstLineIndent > 0.01 ? 1 : shown.FirstLineIndent < -0.01 ? 2 : 0;
        ByBox.Text = SpecialBox.SelectedIndex == 0 ? "" : Measurement.Inches(Math.Abs(shown.FirstLineIndent));
        BeforeBox.Text = ParagraphLook.Points(shown.SpaceBefore);
        AfterBox.Text = ParagraphLook.Points(shown.SpaceAfter);
        LineBox.ItemsSource = ParagraphLook.LineChoices;
        var (choice, amount) = ParagraphLook.DescribeLine(shown);
        LineBox.SelectedItem = choice;
        AtBox.Text = amount;
        WidowBox.IsChecked = shown.WidowControl;
        KeepNextBox.IsChecked = shown.KeepWithNext;
        KeepLinesBox.IsChecked = shown.KeepTogether;
        SuppressLinesBox.IsChecked = shown.SuppressLineNumbers;
        NoHyphensBox.IsChecked = shown.NoHyphenation;
        PageBreakBox.IsChecked = shown.BreakBefore == BreakKind.Page;

        Preview.Background = look.PageBackground ?? look.Background;
        Preview.Foreground = look.Foreground;
        Preview.DisplayColours = look.DisplayColours;
        Preview.ScreenColours = look.ScreenColours;
        Preview.ViewMode = EditorViewMode.Draft;
        Preview.ShowMarginGuides = false;
        Preview.Zoom = 0.6;

        _loading = false;
        Changed();
        Opened += (_, _) => LeftBox.Focus();
    }

    /// <summary>What the dialog is set to; a box that does not read as a length keeps what it had.</summary>
    internal ParagraphFormat Chosen
    {
        get
        {
            var special = SpecialBox.SelectedIndex;
            var by = Measurement.Parse(ByBox.Text) ?? Math.Abs(_shown.FirstLineIndent);
            var format = _shown with
            {
                Alignment = (ParagraphAlignment)Math.Max(0, AlignBox.SelectedIndex),
                IndentLeft = Math.Max(0, Measurement.Parse(LeftBox.Text) ?? _shown.IndentLeft),
                IndentRight = Math.Max(0, Measurement.Parse(RightBox.Text) ?? _shown.IndentRight),
                FirstLineIndent = special == 1 ? Math.Max(0, by) : special == 2 ? -Math.Max(0, by) : 0,
                SpaceBefore = Math.Max(0, Measurement.ParsePoints(BeforeBox.Text) ?? _shown.SpaceBefore),
                SpaceAfter = Math.Max(0, Measurement.ParsePoints(AfterBox.Text) ?? _shown.SpaceAfter),
                WidowControl = WidowBox.IsChecked == true,
                KeepWithNext = KeepNextBox.IsChecked == true,
                KeepTogether = KeepLinesBox.IsChecked == true,
                SuppressLineNumbers = SuppressLinesBox.IsChecked == true,
                NoHyphenation = NoHyphensBox.IsChecked == true,
                BreakBefore = PageBreakBox.IsChecked == true ? BreakKind.Page
                            : _shown.BreakBefore == BreakKind.Page ? BreakKind.None : _shown.BreakBefore,
                Tabs = _tabs,
            };
            return ParagraphLook.WithLine(format, LineBox.SelectedItem as string ?? "Single", AtBox.Text ?? "");
        }
    }

    private void Changed()
    {
        if (_loading) return;
        var chosen = Chosen;
        ByBox.IsEnabled = SpecialBox.SelectedIndex > 0;
        AtBox.IsEnabled = LineBox.SelectedItem is "At least" or "Exactly" or "Multiple";

        // The paragraph between two of grey, as Word's preview has it.
        var grey = _lettering with { Foreground = "#A0A0A0", Underline = false, Strikethrough = false };
        var sample = string.Join(" ", Enumerable.Repeat("Sample text, as the paragraph will be laid out.", 4));
        var plain = ParagraphFormat.Default with { SpaceAfter = 4 };
        Preview.Document = new TextDocument(new[]
        {
            new Paragraph("The paragraph before, as it is.", grey, plain),
            new Paragraph(sample, _lettering, chosen with { BreakBefore = BreakKind.None, Box = null }),
            new Paragraph("The paragraph after, as it is.", grey, plain),
        });
    }

    private void OnTyped(object? sender, TextChangedEventArgs e) => Changed();
    private void OnPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        // A choice that takes an amount starts with the usual one.
        if (sender == LineBox && string.IsNullOrWhiteSpace(AtBox.Text) || sender == LineBox && LineBox.SelectedItem is "Single" or "1.5 lines" or "Double")
            AtBox.Text = LineBox.SelectedItem switch { "At least" or "Exactly" => ParagraphLook.Points(12), "Multiple" => "3", _ => "" };
        if (sender == SpecialBox)
            ByBox.Text = SpecialBox.SelectedIndex == 0 ? "" : string.IsNullOrWhiteSpace(ByBox.Text) ? Measurement.Inches(36) : ByBox.Text;
        Changed();
    }
    private void OnChecked(object? sender, RoutedEventArgs e) => Changed();

    private async void OnTabs(object? sender, RoutedEventArgs e)
    {
        var stops = await TabsWindow.ShowAsync(this, _tabs);
        if (stops == null) return;
        _tabs = stops.Count == 0 ? null : stops;
        Changed();
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<ParagraphFormat?> ShowTextAsync(ITextScreenHost host, ParagraphFormat shown)
    {
        var box = new TextDialog("Paragraph", 64, 21);
        box.Add(TextLabel.Literal("Alignment", 2, 1, bright: true));
        var align = box.Add(new TextRadioGroup(new[] { "_Left", "C_entred", "_Right", "_Justified" }, (int)shown.Alignment) { Column = 2, Row = 2, Across = true });

        box.Add(TextLabel.Literal("Indents (in)", 2, 4, bright: true));
        box.Add(new TextLabel("Le_ft:") { Column = 2, Row = 5 });
        var left = box.Add(new TextField(Measurement.Inches(shown.IndentLeft)) { Column = 10, Row = 5, Width = 8 });
        box.Add(new TextLabel("Ri_ght:") { Column = 2, Row = 6 });
        var right = box.Add(new TextField(Measurement.Inches(shown.IndentRight)) { Column = 10, Row = 6, Width = 8 });
        box.Add(new TextLabel("First _line:") { Column = 21, Row = 5 });
        var first = box.Add(new TextField(Measurement.Inches(shown.FirstLineIndent)) { Column = 33, Row = 5, Width = 8 });
        box.Add(TextLabel.Literal("negative hangs", 43, 5));

        box.Add(TextLabel.Literal("Spacing (pt)", 2, 8, bright: true));
        box.Add(new TextLabel("_Before:") { Column = 2, Row = 9 });
        var before = box.Add(new TextField(ParagraphLook.Points(shown.SpaceBefore)) { Column = 10, Row = 9, Width = 8 });
        box.Add(new TextLabel("_After:") { Column = 2, Row = 10 });
        var after = box.Add(new TextField(ParagraphLook.Points(shown.SpaceAfter)) { Column = 10, Row = 10, Width = 8 });
        var (choice, amount) = ParagraphLook.DescribeLine(shown);
        box.Add(new TextLabel("Line _spacing:") { Column = 21, Row = 9 });
        var line = box.Add(new TextRadioGroup(ParagraphLook.LineChoices, Array.IndexOf(ParagraphLook.LineChoices, choice)) { Column = 36, Row = 9 });
        box.Add(new TextLabel("A_t:") { Column = 50, Row = 9 });
        var at = box.Add(new TextField(amount) { Column = 54, Row = 9, Width = 8 });

        var widow = box.Add(new TextCheck("_Widow/Orphan control", shown.WidowControl) { Column = 2, Row = 12 });
        var keepNext = box.Add(new TextCheck("Keep with ne_xt", shown.KeepWithNext) { Column = 2, Row = 13 });
        var keepLines = box.Add(new TextCheck("_Keep lines together", shown.KeepTogether) { Column = 2, Row = 14 });
        var pageBreak = box.Add(new TextCheck("_Page break before", shown.BreakBefore == BreakKind.Page) { Column = 2, Row = 15 });
        var suppress = box.Add(new TextCheck("_Suppress line numbers", shown.SuppressLineNumbers) { Column = 2, Row = 16 });
        var noHyphens = box.Add(new TextCheck("_Don't hyphenate", shown.NoHyphenation) { Column = 2, Row = 17 });

        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;

        var format = shown with
        {
            Alignment = (ParagraphAlignment)align.Selected,
            IndentLeft = Math.Max(0, Measurement.Parse(left.Text) ?? shown.IndentLeft),
            IndentRight = Math.Max(0, Measurement.Parse(right.Text) ?? shown.IndentRight),
            FirstLineIndent = Measurement.Parse(first.Text.Replace("\"", "")) ?? shown.FirstLineIndent,
            SpaceBefore = Math.Max(0, Measurement.ParsePoints(before.Text) ?? shown.SpaceBefore),
            SpaceAfter = Math.Max(0, Measurement.ParsePoints(after.Text) ?? shown.SpaceAfter),
            WidowControl = widow.IsChecked,
            KeepWithNext = keepNext.IsChecked,
            KeepTogether = keepLines.IsChecked,
            SuppressLineNumbers = suppress.IsChecked,
            NoHyphenation = noHyphens.IsChecked,
            BreakBefore = pageBreak.IsChecked ? BreakKind.Page : shown.BreakBefore == BreakKind.Page ? BreakKind.None : shown.BreakBefore,
        };
        return ParagraphLook.WithLine(format, ParagraphLook.LineChoices[Math.Max(0, line.Selected)], at.Text);
    }
}

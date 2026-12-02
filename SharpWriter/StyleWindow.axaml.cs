using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// One style, new or being modified, as Word's Modify Style: its name, the
/// style after it, its outline level, and its lettering, paragraph and
/// borders through the Font, Paragraph and Borders and Shading dialogs, with
/// a preview and the style in words. OK gives back the style.
/// </summary>
public partial class StyleWindow : DialogWindowBase
{
    private const string Same = "(the same style)";

    private ParagraphStyle _style = new();
    private StyleSheet _sheet = StyleSheet.CreateDefault();
    private string? _current;   // the name it had, when it is being modified
    private DocumentEditor? _look;
    private Func<string, ColorPickerFlyout>? _pickerFor;
    private bool _loading;

    public StyleWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// A style edited: <paramref name="current"/> is the name it has (null for
    /// a new one). Null for Cancel.
    /// </summary>
    public static Task<ParagraphStyle?> ShowAsync(Window owner, ParagraphStyle style, StyleSheet sheet, string? current,
                                                  DocumentEditor look, Func<string, ColorPickerFlyout> pickerFor)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(owner, host, style, sheet, current, look, pickerFor);

        var dialog = new StyleWindow { _pickerFor = pickerFor, _look = look };
        dialog.Load(style, sheet, current);
        return dialog.ShowDialog<ParagraphStyle?>(owner);
    }

    internal static IReadOnlyList<string> Levels { get; } =
        new[] { "Body text" }.Concat(Enumerable.Range(1, 9).Select(n => $"Level {n}")).ToList();

    private void Load(ParagraphStyle style, StyleSheet sheet, string? current)
    {
        _loading = true;
        _style = style;
        _sheet = sheet;
        _current = current;
        TitleText.Text = Title = current == null ? "New Style" : "Modify Style";

        NameBox.Text = style.Name;
        NameBox.IsReadOnly = current != null && StyleSheet.IsBuiltIn(current);
        NextBox.ItemsSource = new[] { Same }.Concat(sheet.Names.Where(n => !string.Equals(n, current, StringComparison.OrdinalIgnoreCase))).ToList();
        NextBox.SelectedItem = style.NextStyle == null || string.Equals(style.NextStyle, current, StringComparison.OrdinalIgnoreCase) ? Same : style.NextStyle;
        if (NextBox.SelectedItem == null) NextBox.SelectedIndex = 0;
        LevelBox.ItemsSource = Levels;
        LevelBox.SelectedIndex = Math.Clamp(style.OutlineLevel, 0, 9);

        if (_look != null)
        {
            Preview.Background = _look.PageBackground ?? _look.Background;
            Preview.Foreground = _look.Foreground;
            Preview.DisplayColours = _look.DisplayColours;
            Preview.ScreenColours = _look.ScreenColours;
        }
        Preview.ViewMode = EditorViewMode.Draft;
        Preview.ShowMarginGuides = false;
        Preview.Zoom = 0.75;

        _loading = false;
        Changed();
        Opened += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    /// <summary>What the dialog is set to.</summary>
    internal ParagraphStyle Chosen => _style with
    {
        Name = (NameBox.Text ?? "").Trim(),
        NextStyle = NextBox.SelectedItem is string next && next != Same ? next : null,
        OutlineLevel = Math.Max(0, LevelBox.SelectedIndex),
    };

    private void Changed()
    {
        if (_loading) return;
        var chosen = Chosen;
        var problem = _sheet.NameProblem(chosen.Name, _current);
        ProblemText.Text = problem ?? "";
        ProblemText.IsVisible = problem != null;
        OkButton.IsEnabled = problem == null;
        DescriptionText.Text = StyleSheet.Describe(chosen);

        var body = _sheet.Get(StyleSheet.NormalStyle);
        var grey = body.Character with { Foreground = "#A0A0A0" };
        Preview.Document = new TextDocument(new[]
        {
            new Paragraph("The paragraph before, in Normal.", grey, body.Paragraph),
            new Paragraph(chosen.Name.Length > 0 ? chosen.Name + ": the style as it will be." : "The style as it will be.", chosen.Character, chosen.Paragraph with { BreakBefore = BreakKind.None }),
            new Paragraph("The paragraph after.", grey, body.Paragraph),
        });
    }

    private void OnTyped(object? sender, TextChangedEventArgs e) => Changed();
    private void OnPicked(object? sender, SelectionChangedEventArgs e) => Changed();

    private async void OnFont(object? sender, RoutedEventArgs e)
    {
        if (_look == null || _pickerFor == null) return;
        if (await FontWindow.ShowAsync(this, _style.Character, _look, _pickerFor) is { } lettering)
        {
            _style = _style with { Character = lettering };
            Changed();
        }
    }

    private async void OnParagraph(object? sender, RoutedEventArgs e)
    {
        if (_look == null) return;
        if (await ParagraphWindow.ShowAsync(this, _style.Paragraph, _style.Character, _look) is { } paragraph)
        {
            _style = _style with { Paragraph = paragraph };
            Changed();
        }
    }

    private async void OnBorders(object? sender, RoutedEventArgs e)
    {
        if (_look == null || _pickerFor == null) return;
        if (await BordersWindow.ShowAsync(this, _style.Paragraph.Box, _look, _pickerFor) is { } box)
        {
            _style = _style with { Paragraph = _style.Paragraph with { Box = box.HasBorder || box.Fill.Length > 0 ? box : null } };
            Changed();
        }
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        if (!OkButton.IsEnabled) return;
        Close(Chosen);
    }

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task<ParagraphStyle?> ShowTextAsync(Window owner, ITextScreenHost host, ParagraphStyle start, StyleSheet sheet, string? current,
                                                             DocumentEditor look, Func<string, ColorPickerFlyout> pickerFor)
    {
        var style = start;
        var box = new TextDialog(current == null ? "New Style" : "Modify Style", 60, 15);
        box.Add(new TextLabel("_Name:") { Column = 2, Row = 1 });
        var name = box.Add(new TextField(style.Name) { Column = 18, Row = 1, Width = 30 });
        box.Add(new TextLabel("Ne_xt paragraph:") { Column = 2, Row = 3 });
        var next = box.Add(new TextField(style.NextStyle ?? "") { Column = 18, Row = 3, Width = 30 });
        box.Add(new TextLabel("Outline _level:") { Column = 2, Row = 5 });
        var level = box.Add(new TextField(style.OutlineLevel.ToString()) { Column = 18, Row = 5, Width = 4 });
        box.Add(TextLabel.Literal("0 for body text, 1 to 9 for headings", 24, 5));
        var described = box.Add(TextLabel.Literal(Clip(StyleSheet.Describe(style)), 2, 7));
        var problem = box.Add(TextLabel.Literal("", 2, 9));

        static string Clip(string text) => text.Length > 54 ? text[..53] + "…" : text;
        box.Buttons(("OK", "ok", true, false), ("_Font", "font", false, false), ("_Paragraph", "paragraph", false, false), ("Cancel", "cancel", false, true));
        box.OnButton = id =>
        {
            async Task Sub()
            {
                if (id == "font" && await FontWindow.ShowAsync(owner, style.Character, look, pickerFor) is { } lettering) style = style with { Character = lettering };
                if (id == "paragraph" && await ParagraphWindow.ShowAsync(owner, style.Paragraph, style.Character, look) is { } paragraph) style = style with { Paragraph = paragraph };
                described.Text = Clip(StyleSheet.Describe(style));
            }
            if (id is "font" or "paragraph") { _ = Sub(); return false; }
            if (id == "ok" && sheet.NameProblem(name.Text, current) is { } why) { problem.Text = Clip(why); return false; }
            return true;
        };
        if (await host.ShowTextDialogAsync(box) != "ok") return null;

        var nextName = next.Text.Trim();
        return style with
        {
            Name = name.Text.Trim(),
            NextStyle = nextName.Length > 0 && sheet.Contains(nextName) ? sheet.Get(nextName).Name : null,
            OutlineLevel = int.TryParse(level.Text.Trim(), out var n) ? Math.Clamp(n, 0, 9) : style.OutlineLevel,
        };
    }
}

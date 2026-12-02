using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Writes or edits a Pathfinder stat block (Phase 37): its name; first
/// edition's CR, or second edition's level and traits; then its lines as text,
/// with the block beside them as it will appear. On a text screen, the lines
/// are a list, each edited in the field beneath it.
/// </summary>
public partial class PathfinderStatWindow : DialogWindowBase
{
    private StatBlockContent _original = StatBlockContent.Pathfinder2Sample;
    private CharacterFormat _format = CharacterFormat.Default;
    private bool _loading;

    public PathfinderStatWindow() => InitializeComponent();

    protected override void CancelDialog() => Close(null);

    /// <summary>The block written, or null. <paramref name="existing"/> to edit one, null for a new one of <paramref name="kind"/>.</summary>
    public static Task<StatBlockContent?> ShowAsync(Window owner, StatBlockKind kind, StatBlockContent? existing, DocumentEditor look, CharacterFormat format)
    {
        var start = existing ?? (kind == StatBlockKind.Pathfinder1 ? StatBlockContent.Pathfinder1Sample : StatBlockContent.Pathfinder2Sample);
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, start, existing == null);

        var dialog = new PathfinderStatWindow();
        dialog.Load(start, existing == null, look, format);
        return dialog.ShowDialog<StatBlockContent?>(owner);
    }

    private static string TitleFor(StatBlockContent start, bool isNew) =>
        (isNew ? "Insert " : "") + (start.Kind == StatBlockKind.Pathfinder1 ? "Pathfinder 1e" : "Pathfinder 2e") + " Stat Block" + (isNew ? "" : ": " + start.Name);

    /// <summary>
    /// A block from what the fields say: a CR or level that does not read keeps
    /// the one it had; traits are split at commas.
    /// </summary>
    internal static StatBlockContent Build(StatBlockContent start, string name, string level, string traits, string body)
    {
        var block = start with { Name = name.Trim(), Body = StatBlockContent.ParseBody(body) };
        if (start.Kind == StatBlockKind.Pathfinder1)
            return block with { ChallengeRating = StatBlockContent.Pathfinder1ExperienceFor(level) > 0 ? level.Trim() : start.ChallengeRating };
        var levelText = level.Trim().Replace(StatBlockContent.Minus, '-');
        return block with
        {
            CreatureLevel = int.TryParse(levelText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, -1, 30) : start.CreatureLevel,
            Tags = traits.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0).ToList(),
        };
    }

    private static string LevelOf(StatBlockContent block) =>
        block.Kind == StatBlockKind.Pathfinder1 ? block.ChallengeRating : block.CreatureLevel.ToString(CultureInfo.InvariantCulture);

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    private static async Task<StatBlockContent?> ShowTextAsync(ITextScreenHost host, StatBlockContent start, bool isNew)
    {
        var first = start.Kind == StatBlockKind.Pathfinder1;
        var box = new TextDialog(TitleFor(start, isNew), 78, 24);
        box.Add(new TextLabel("_Name:") { Column = 2, Row = 1 });
        var name = box.Add(new TextField(start.Name) { Column = 9, Row = 1, Width = 34 });
        box.Add(new TextLabel(first ? "C_R:" : "_Level:") { Column = 45, Row = 1 });
        var level = box.Add(new TextField(LevelOf(start)) { Column = 53, Row = 1, Width = 6 });
        TextField? traits = null;
        if (!first)
        {
            box.Add(new TextLabel("T_raits:") { Column = 2, Row = 2 });
            traits = box.Add(new TextField(string.Join(", ", start.Tags)) { Column = 11, Row = 2, Width = 64 });
        }

        // The lines: chosen in the list, edited in the field under it.
        var lines = StatBlockContent.BodyText(start.Body).Split('\n').ToList();
        box.Add(TextLabel.Literal("**bold**  # heading  --- rule  > ability", 2, 3));
        var list = box.Add(new TextList(lines) { Column = 2, Row = 4, Width = 74, Height = 12 });
        box.Add(new TextLabel("L_ine:") { Column = 2, Row = 17 });
        var line = box.Add(new TextField(lines.Count > 0 ? lines[0] : "") { Column = 9, Row = 17, Width = 67 });
        var editing = 0;
        void ShowLines(int select)
        {
            list.Items = lines.ToList();
            if (lines.Count > 0) list.Select(Math.Clamp(select, 0, lines.Count - 1));
        }
        list.SelectionChanged += i => { editing = i; line.Text = i < lines.Count ? lines[i] : ""; };
        line.TextChanged += text =>
        {
            if (editing < lines.Count && lines[editing] != text) { lines[editing] = text; list.Items = lines.ToList(); list.Select(editing); }
        };

        box.Add(new TextButton("_Add line", "add") { Column = 2, Row = 19 });
        box.Add(new TextButton("_Delete line", "delete") { Column = 16, Row = 19 });
        var buttons = box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        name.TextChanged += _ => buttons[0].Enabled = name.Text.Trim().Length > 0;
        box.OnButton = id =>
        {
            switch (id)
            {
                case "add":
                    lines.Insert(Math.Min(editing + 1, lines.Count), "");
                    ShowLines(editing + 1);
                    box.Focus(line);
                    return false;
                case "delete":
                    if (lines.Count > 0) lines.RemoveAt(editing);
                    ShowLines(editing);
                    return false;
                default:
                    return true;
            }
        };

        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        return Build(start, name.Text, level.Text, traits?.Text ?? "", string.Join("\n", lines));
    }

    // ========================================
    // THE WINDOW
    // ========================================

    private void Load(StatBlockContent start, bool isNew, DocumentEditor look, CharacterFormat format)
    {
        _loading = true;
        _original = start;
        _format = format;
        TitleText.Text = TitleFor(start, isNew);
        Title = TitleText.Text;

        var first = start.Kind == StatBlockKind.Pathfinder1;
        NameBox.Text = start.Name;
        LevelLabel.Text = first ? "CR" : "Level";
        LevelBox.Text = LevelOf(start);
        TraitsLabel.IsVisible = TraitsBox.IsVisible = !first;
        TraitsBox.Text = string.Join(", ", start.Tags);
        BodyBox.Text = StatBlockContent.BodyText(start.Body);

        Preview.Background = look.PageBackground ?? look.Background;
        Preview.Foreground = look.Foreground;
        Preview.DisplayColours = look.DisplayColours;
        Preview.ScreenColours = look.ScreenColours;
        PreviewScroller.Background = Preview.Background;
        Preview.ViewMode = EditorViewMode.Draft;
        Preview.ShowMarginGuides = false;

        foreach (var box in new[] { NameBox, LevelBox, TraitsBox, BodyBox }) box.TextChanged += (_, _) => Changed();
        _loading = false;
        Changed();
        Opened += (_, _) => NameBox.Focus();
    }

    internal StatBlockContent Current => Build(_original, NameBox.Text ?? "", LevelBox.Text ?? "", TraitsBox.Text ?? "", BodyBox.Text ?? "");

    private void Changed()
    {
        if (_loading) return;
        var block = Current;
        OkButton.IsEnabled = block.Name.Length > 0;
        Preview.Document = new TextDocument(new[]
        {
            new Paragraph(new[] { Run.ForStatBlock(block, _format) }, ParagraphFormat.Default),
            new Paragraph("", _format),
        });
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        if (!OkButton.IsEnabled) return;
        Close(Current);
    }
}

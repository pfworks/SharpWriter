using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Writes or edits a DCC stat line (15.2): its fields in the order the line
/// reads, and the line beneath as it will appear. On a text screen, the same
/// fields a line each.
/// </summary>
public partial class DccStatWindow : DialogWindowBase
{
    /// <summary>DCC's alignments, by their letters.</summary>
    public static readonly IReadOnlyList<string> Alignments = new[] { "L", "N", "C" };

    private StatBlockContent _original = StatBlockContent.DccSample;
    private CharacterFormat _format = CharacterFormat.Default;
    private bool _loading;

    public DccStatWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The stat line written, or null. <paramref name="existing"/> to edit one, null for a new one (from a sample goblin).</summary>
    public static Task<StatBlockContent?> ShowAsync(Window owner, StatBlockContent? existing, DocumentEditor look, CharacterFormat format)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, existing);

        var dialog = new DccStatWindow();
        dialog.Load(existing, look, format);
        return dialog.ShowDialog<StatBlockContent?>(owner);
    }

    private static string TitleFor(StatBlockContent? existing) => existing == null ? "Insert DCC Stat Line" : "DCC Stat Line: " + existing.Name;

    /// <summary>
    /// A stat line from what the fields say. A number that does not read keeps
    /// the one it had; an alignment that is not L, N or C keeps its own.
    /// </summary>
    internal static StatBlockContent Build(StatBlockContent start, string name, string appearing, string attacks, string init, string ac,
                                           string hd, string hp, string mv, string act, string special, string fort, string reflex, string will, string alignment)
    {
        static int Int(string text, int fallback) =>
            int.TryParse(text.Trim().Replace(StatBlockContent.Minus, '-').TrimStart('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, -50, 99) : fallback;
        var letter = alignment.Trim().ToUpperInvariant();
        return start with
        {
            Kind = StatBlockKind.Line,
            Name = name.Trim(), Appearing = appearing.Trim(), Attacks = attacks.Trim(),
            Initiative = Int(init, start.Initiative ?? 0), ArmorClass = Int(ac, start.ArmorClass),
            HitDice = hd.Trim(), HitPointsText = hp.Trim(), Speed = mv.Trim(), ActionDice = act.Trim(), Special = special.Trim(),
            Fort = Int(fort, start.Fort), Ref = Int(reflex, start.Ref), Will = Int(will, start.Will),
            Alignment = Alignments.Contains(letter) ? letter : start.Alignment,
        };
    }

    private static string Signed(int value) => StatBlockContent.DccSigned(value);

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    private static async Task<StatBlockContent?> ShowTextAsync(ITextScreenHost host, StatBlockContent? existing)
    {
        var start = existing ?? StatBlockContent.DccSample;
        var box = new TextDialog(TitleFor(existing), 76, 16);
        TextField Field(string label, string text, int column, int row, int labelWidth, int width)
        {
            box.Add(new TextLabel(label) { Column = column, Row = row });
            return box.Add(new TextField(text) { Column = column + labelWidth, Row = row, Width = width });
        }

        var name = Field("_Name:", start.Name, 2, 1, 8, 36);
        var appearing = Field("N_umber:", start.Appearing, 48, 1, 9, 12);
        var attacks = Field("_Atk:", start.Attacks, 2, 3, 8, 62);
        var init = Field("_Init:", Signed(start.Initiative ?? 0), 2, 5, 8, 6);
        var ac = Field("A_C:", start.ArmorClass.ToString(CultureInfo.InvariantCulture), 20, 5, 5, 5);
        var hd = Field("_HD:", start.HitDice, 34, 5, 5, 10);
        var hp = Field("h_p:", start.HitPointsText.Length > 0 ? start.HitPointsText : start.HitPoints.ToString(CultureInfo.InvariantCulture), 52, 5, 5, 16);
        var mv = Field("_MV:", start.Speed, 2, 7, 8, 12);
        var act = Field("Ac_t:", start.ActionDice, 26, 7, 6, 10);
        var special = Field("_SP:", start.Special, 2, 9, 8, 62);
        var fort = Field("_Fort:", Signed(start.Fort), 2, 11, 8, 5);
        var reflex = Field("_Ref:", Signed(start.Ref), 18, 11, 6, 5);
        var will = Field("_Will:", Signed(start.Will), 32, 11, 7, 5);
        var alignment = box.Add(new TextRadioGroup(new[] { "_L", "N", "_C" }, Math.Max(0, Alignments.ToList().IndexOf(start.Alignment))) { Column = 50, Row = 11, Across = true });
        var buttons = box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        name.TextChanged += _ => buttons[0].Enabled = name.Text.Trim().Length > 0;

        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        return Build(start, name.Text, appearing.Text, attacks.Text, init.Text, ac.Text, hd.Text, hp.Text, mv.Text, act.Text, special.Text,
                     fort.Text, reflex.Text, will.Text, Alignments[alignment.Selected]);
    }

    // ========================================
    // THE WINDOW
    // ========================================

    private void Load(StatBlockContent? existing, DocumentEditor look, CharacterFormat format)
    {
        _loading = true;
        _original = existing ?? StatBlockContent.DccSample;
        _format = format;
        TitleText.Text = TitleFor(existing);
        Title = TitleText.Text;

        var block = _original;
        NameBox.Text = block.Name;
        AppearingBox.Text = block.Appearing;
        AttacksBox.Text = block.Attacks;
        InitBox.Text = Signed(block.Initiative ?? 0);
        AcBox.Text = block.ArmorClass.ToString(CultureInfo.InvariantCulture);
        HdBox.Text = block.HitDice;
        HpBox.Text = block.HitPointsText.Length > 0 ? block.HitPointsText : block.HitPoints.ToString(CultureInfo.InvariantCulture);
        MvBox.Text = block.Speed;
        ActBox.Text = block.ActionDice;
        SpecialBox.Text = block.Special;
        FortBox.Text = Signed(block.Fort);
        RefBox.Text = Signed(block.Ref);
        WillBox.Text = Signed(block.Will);
        AlignmentBox.ItemsSource = Alignments;
        AlignmentBox.SelectedItem = Alignments.Contains(block.Alignment) ? block.Alignment : "N";

        Preview.Background = look.PageBackground ?? look.Background;
        Preview.Foreground = look.Foreground;
        Preview.DisplayColours = look.DisplayColours;
        Preview.ScreenColours = look.ScreenColours;
        PreviewScroller.Background = Preview.Background;
        Preview.ViewMode = EditorViewMode.Draft;
        Preview.ShowMarginGuides = false;

        foreach (var box in new[] { NameBox, AppearingBox, AttacksBox, InitBox, AcBox, HdBox, HpBox, MvBox, ActBox, SpecialBox, FortBox, RefBox, WillBox })
            box.TextChanged += (_, _) => Changed();
        AlignmentBox.SelectionChanged += (_, _) => Changed();
        _loading = false;
        Changed();
        Opened += (_, _) => NameBox.Focus();
    }

    internal StatBlockContent Current => Build(_original, NameBox.Text ?? "", AppearingBox.Text ?? "", AttacksBox.Text ?? "", InitBox.Text ?? "",
        AcBox.Text ?? "", HdBox.Text ?? "", HpBox.Text ?? "", MvBox.Text ?? "", ActBox.Text ?? "", SpecialBox.Text ?? "",
        FortBox.Text ?? "", RefBox.Text ?? "", WillBox.Text ?? "", AlignmentBox.SelectedItem as string ?? "");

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

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OnOk(this, e); e.Handled = true; }
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        if (!OkButton.IsEnabled) return;
        Close(Current);
    }
}

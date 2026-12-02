using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Writes or edits a stat block (14.2): its fields on the left, and on the
/// right the block as the document will show it, redrawn as they change. On a
/// text screen, the same fields a line each, each section's entries on one
/// line separated by " // ".
/// </summary>
public partial class StatBlockWindow : DialogWindowBase
{
    public static readonly IReadOnlyList<string> Sizes = new[] { "Tiny", "Small", "Medium", "Large", "Huge", "Gargantuan" };

    /// <summary>How a section's entries are separated on the text screen's one line.</summary>
    internal const string EntrySeparator = " // ";

    private StatBlockContent _original = new();
    private readonly TextBox[] _scores = new TextBox[6];
    private readonly CheckBox[] _saves = new CheckBox[6];
    private CharacterFormat _format = CharacterFormat.Default;
    private bool _loading;

    public StatBlockWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// The stat block written, or null if cancelled. <paramref name="existing"/>
    /// to edit one, null for a new one (which starts from a sample to write
    /// over); <paramref name="look"/> is the main editor, whose colours the
    /// preview takes; <paramref name="format"/> is the text it is set in.
    /// </summary>
    public static Task<StatBlockContent?> ShowAsync(Window owner, StatBlockContent? existing, DocumentEditor look, CharacterFormat format)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, existing);

        var dialog = new StatBlockWindow();
        dialog.Load(existing, look, format);
        return dialog.ShowDialog<StatBlockContent?>(owner);
    }

    private static string TitleFor(StatBlockContent? existing) => existing == null ? "Insert Stat Block" : "Stat Block: " + existing.Name;

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    /// <summary>Every field a line, the abilities across two, and a section's entries on one line apiece.</summary>
    private static async Task<StatBlockContent?> ShowTextAsync(ITextScreenHost host, StatBlockContent? existing)
    {
        var start = existing ?? StatBlockContent.Sample;
        var box = new TextDialog(TitleFor(existing), 78, 24);

        TextField Field(string label, string text, int column, int row, int labelWidth, int width)
        {
            box.Add(new TextLabel(label) { Column = column, Row = row });
            return box.Add(new TextField(text) { Column = column + labelWidth, Row = row, Width = width });
        }
        string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        string Entries(IEnumerable<StatEntry> entries) => StatBlockContent.EntriesText(entries).Replace("\n", EntrySeparator);

        var name = Field("_Name:", start.Name, 2, 1, 7, 44);
        var rating = Field("C_R:", start.ChallengeRating, 56, 1, 5, 6);
        var size = Field("Si_ze:", start.Size, 2, 2, 7, 11);
        var type = Field("_Type:", start.Type, 21, 2, 6, 22);
        var alignment = Field("Ali_gnment:", start.Alignment, 50, 2, 11, 14);
        var ac = Field("_AC:", Number(start.ArmorClass), 2, 3, 7, 4);
        var hp = Field("_HP:", Number(start.HitPoints), 14, 3, 4, 5);
        var dice = Field("Dic_e:", start.HitDice, 25, 3, 6, 9);
        var speed = Field("S_peed:", start.Speed, 42, 3, 7, 26);
        var initiative = Field("_Initiative:", start.Initiative is { } i ? Number(i) : "", 2, 4, 12, 4);
        box.Add(TextLabel.Literal("(blank: the Dexterity modifier)", 19, 4));

        var scores = new TextField[6];
        var saves = new TextCheck[6];
        foreach (var ability in Enum.GetValues<Ability>())
        {
            var k = (int)ability;
            var (column, row) = (2 + k % 3 * 25, 5 + k / 3);
            scores[k] = Field(ability.ToString().ToUpperInvariant() + ":", Number(start.Score(ability)), column, row, 5, 4);
            saves[k] = box.Add(new TextCheck("save", start.SaveProficiencies.Contains(ability)) { Column = column + 10, Row = row });
        }

        var skills = Field("S_kills:", start.Skills, 2, 7, 17, 57);
        var vulnerabilities = Field("_Vulnerabilities:", start.Vulnerabilities, 2, 8, 17, 57);
        var resistances = Field("Re_sistances:", start.Resistances, 2, 9, 17, 57);
        var immunities = Field("I_mmunities:", start.Immunities, 2, 10, 17, 57);
        var gear = Field("_Gear:", start.Gear, 2, 11, 17, 57);
        var senses = Field("Se_nses:", start.Senses, 2, 12, 17, 57);
        var languages = Field("_Languages:", start.Languages, 2, 13, 17, 57);
        var traits = Field("T_raits:", Entries(start.Traits), 2, 14, 17, 57);
        var actions = Field("A_ctions:", Entries(start.Actions), 2, 15, 17, 57);
        var bonus = Field("_Bonus actions:", Entries(start.BonusActions), 2, 16, 17, 57);
        var reactions = Field("Reactions:", Entries(start.Reactions), 2, 17, 17, 57);
        var legendaryIntro = Field("Legendary uses:", start.LegendaryIntro, 2, 18, 17, 57);
        var legendary = Field("Legendary:", Entries(start.LegendaryActions), 2, 19, 17, 57);
        box.Add(TextLabel.Literal("Entries: Name. What it does. // Next. And so on.", 2, 20));
        var buttons = box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));

        void Check() => buttons[0].Enabled = name.Text.Trim().Length > 0;
        name.TextChanged += _ => Check();
        Check();

        if (await host.ShowTextDialogAsync(box) != "ok") return null;

        static IReadOnlyList<StatEntry> Read(TextField field) =>
            StatBlockContent.ParseEntries(field.Text.Replace(EntrySeparator.Trim(), "\n"));
        return Build(start, name.Text, size.Text, type.Text, alignment.Text, ac.Text, initiative.Text, hp.Text, dice.Text, speed.Text,
            scores.Select(s => s.Text).ToArray(), saves.Select(s => s.IsChecked).ToArray(),
            skills.Text, vulnerabilities.Text, resistances.Text, immunities.Text, gear.Text, senses.Text, languages.Text, rating.Text,
            Read(traits), Read(actions), Read(bonus), Read(reactions), legendaryIntro.Text, Read(legendary));
    }

    /// <summary>
    /// A stat block from what the fields say. A number that does not read keeps
    /// the one it had; an unknown size or challenge rating likewise.
    /// </summary>
    internal static StatBlockContent Build(
        StatBlockContent start, string name, string size, string type, string alignment, string ac, string initiative,
        string hp, string dice, string speed, string[] scores, bool[] saves,
        string skills, string vulnerabilities, string resistances, string immunities, string gear, string senses, string languages,
        string rating, IReadOnlyList<StatEntry> traits, IReadOnlyList<StatEntry> actions, IReadOnlyList<StatEntry> bonus,
        IReadOnlyList<StatEntry> reactions, string legendaryIntro, IReadOnlyList<StatEntry> legendary)
    {
        static int Int(string text, int fallback, int min, int max) =>
            int.TryParse(text.Trim().Replace(StatBlockContent.Minus, '-').TrimStart('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                ? Math.Clamp(n, min, max) : fallback;
        var knownSize = Sizes.FirstOrDefault(s => string.Equals(s, size.Trim(), StringComparison.OrdinalIgnoreCase));
        var knownRating = StatBlockContent.Ratings.FirstOrDefault(r => r == rating.Trim());

        return start with
        {
            Name = name.Trim(),
            Size = knownSize ?? start.Size,
            Type = type.Trim(),
            Alignment = alignment.Trim(),
            ArmorClass = Int(ac, start.ArmorClass, 0, 99),
            Initiative = initiative.Trim().Length == 0 ? null : Int(initiative, start.InitiativeBonus, -20, 40),
            HitPoints = Int(hp, start.HitPoints, 0, 9999),
            HitDice = dice.Trim(),
            Speed = speed.Trim(),
            Str = Int(scores[0], start.Str, 1, 30),
            Dex = Int(scores[1], start.Dex, 1, 30),
            Con = Int(scores[2], start.Con, 1, 30),
            Int = Int(scores[3], start.Int, 1, 30),
            Wis = Int(scores[4], start.Wis, 1, 30),
            Cha = Int(scores[5], start.Cha, 1, 30),
            SaveProficiencies = Enum.GetValues<Ability>().Where(a => saves[(int)a]).ToList(),
            Skills = skills.Trim(), Vulnerabilities = vulnerabilities.Trim(), Resistances = resistances.Trim(),
            Immunities = immunities.Trim(), Gear = gear.Trim(), Senses = senses.Trim(), Languages = languages.Trim(),
            ChallengeRating = knownRating ?? start.ChallengeRating,
            Traits = traits, Actions = actions, BonusActions = bonus, Reactions = reactions,
            LegendaryIntro = legendaryIntro.Trim(), LegendaryActions = legendary,
        };
    }

    // ========================================
    // THE WINDOW
    // ========================================

    private void Load(StatBlockContent? existing, DocumentEditor look, CharacterFormat format)
    {
        _loading = true;
        _original = existing ?? StatBlockContent.Sample;
        _format = format;
        TitleText.Text = TitleFor(existing);
        Title = TitleText.Text;

        SizeBox.ItemsSource = Sizes;
        RatingBox.ItemsSource = StatBlockContent.Ratings;
        foreach (var ability in Enum.GetValues<Ability>())
        {
            var k = (int)ability;
            var label = new TextBlock { Text = ability.ToString().ToUpperInvariant(), FontWeight = Avalonia.Media.FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center };
            _scores[k] = new TextBox { HorizontalContentAlignment = HorizontalAlignment.Center };
            _saves[k] = new CheckBox { Content = "Save", HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var (control, row) in new (Control, int)[] { (label, 0), (_scores[k], 1), (_saves[k], 2) })
            {
                Grid.SetColumn(control, k);
                Grid.SetRow(control, row);
                AbilityGrid.Children.Add(control);
            }
        }

        Show(_original);

        // The preview: the main editor's colours, the block alone in a draft page.
        Preview.Background = look.PageBackground ?? look.Background;
        Preview.Foreground = look.Foreground;
        Preview.DisplayColours = look.DisplayColours;
        Preview.ScreenColours = look.ScreenColours;
        PreviewScroller.Background = Preview.Background;
        Preview.ViewMode = EditorViewMode.Draft;
        Preview.ShowMarginGuides = false;

        foreach (var box in Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(this).OfType<TextBox>()) box.TextChanged += (_, _) => Changed();
        foreach (var check in _saves) check.IsCheckedChanged += (_, _) => Changed();
        SizeBox.SelectionChanged += (_, _) => Changed();
        RatingBox.SelectionChanged += (_, _) => Changed();
        _loading = false;
        Changed();

        Opened += (_, _) => NameBox.Focus();
    }

    private void Show(StatBlockContent block)
    {
        NameBox.Text = block.Name;
        RatingBox.SelectedItem = StatBlockContent.Ratings.Contains(block.ChallengeRating) ? block.ChallengeRating : "1/8";
        SizeBox.SelectedItem = Sizes.Contains(block.Size) ? block.Size : "Medium";
        TypeBox.Text = block.Type;
        AlignmentBox.Text = block.Alignment;
        AcBox.Text = block.ArmorClass.ToString(CultureInfo.InvariantCulture);
        HpBox.Text = block.HitPoints.ToString(CultureInfo.InvariantCulture);
        InitiativeBox.Text = block.Initiative?.ToString(CultureInfo.InvariantCulture) ?? "";
        DiceBox.Text = block.HitDice;
        SpeedBox.Text = block.Speed;
        foreach (var ability in Enum.GetValues<Ability>())
        {
            _scores[(int)ability].Text = block.Score(ability).ToString(CultureInfo.InvariantCulture);
            _saves[(int)ability].IsChecked = block.SaveProficiencies.Contains(ability);
        }
        SkillsBox.Text = block.Skills;
        VulnerabilitiesBox.Text = block.Vulnerabilities;
        ResistancesBox.Text = block.Resistances;
        ImmunitiesBox.Text = block.Immunities;
        GearBox.Text = block.Gear;
        SensesBox.Text = block.Senses;
        LanguagesBox.Text = block.Languages;
        TraitsBox.Text = StatBlockContent.EntriesText(block.Traits);
        ActionsBox.Text = StatBlockContent.EntriesText(block.Actions);
        BonusBox.Text = StatBlockContent.EntriesText(block.BonusActions);
        ReactionsBox.Text = StatBlockContent.EntriesText(block.Reactions);
        LegendaryIntroBox.Text = block.LegendaryIntro;
        LegendaryBox.Text = StatBlockContent.EntriesText(block.LegendaryActions);
    }

    /// <summary>The stat block as the fields now say.</summary>
    internal StatBlockContent Current => Build(_original,
        NameBox.Text ?? "", SizeBox.SelectedItem as string ?? "", TypeBox.Text ?? "", AlignmentBox.Text ?? "",
        AcBox.Text ?? "", InitiativeBox.Text ?? "", HpBox.Text ?? "", DiceBox.Text ?? "", SpeedBox.Text ?? "",
        _scores.Select(s => s.Text ?? "").ToArray(), _saves.Select(s => s.IsChecked == true).ToArray(),
        SkillsBox.Text ?? "", VulnerabilitiesBox.Text ?? "", ResistancesBox.Text ?? "", ImmunitiesBox.Text ?? "",
        GearBox.Text ?? "", SensesBox.Text ?? "", LanguagesBox.Text ?? "", RatingBox.SelectedItem as string ?? "",
        StatBlockContent.ParseEntries(TraitsBox.Text ?? ""), StatBlockContent.ParseEntries(ActionsBox.Text ?? ""),
        StatBlockContent.ParseEntries(BonusBox.Text ?? ""), StatBlockContent.ParseEntries(ReactionsBox.Text ?? ""),
        LegendaryIntroBox.Text ?? "", StatBlockContent.ParseEntries(LegendaryBox.Text ?? ""));

    /// <summary>A field changed: the preview redrawn, and OK only with a name.</summary>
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
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { OnOk(this, e); e.Handled = true; }
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        if (!OkButton.IsEnabled) return;
        Close(Current);
    }
}

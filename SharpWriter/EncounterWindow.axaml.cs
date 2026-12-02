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

/// <summary>What the encounter builder hands back: the party, the monsters, and whether to put their stat blocks in too.</summary>
public sealed record EncounterResult(IReadOnlyList<PartyGroup> Party, IReadOnlyList<EncounterMonster> Monsters, bool InsertStatBlocks);

/// <summary>
/// The encounter builder (14.4): the party, monsters from the document's own
/// stat blocks and the SRD library, and the 2024 rules' XP budgets — Low,
/// Moderate, High — with where the monsters' XP falls among them, as it changes.
/// </summary>
public partial class EncounterWindow : DialogWindowBase
{
    /// <summary>A monster that can be added, and where it is from.</summary>
    internal sealed record Candidate(StatBlockContent Monster, bool InDocument)
    {
        public string LineFor(EncounterRules rules) => $"{Monster.Name} — {rules.Strength(Monster)}" + (InDocument ? " (in the document)" : "");
    }

    /// <summary>The system's way of weighing the encounter: 5e's, or Pathfinder's.</summary>
    private EncounterRules _rules = EncounterRules.Dnd5e;

    private IReadOnlyList<Candidate> _all = Array.Empty<Candidate>();
    private IReadOnlyList<Candidate> _shown = Array.Empty<Candidate>();
    private readonly List<EncounterMonster> _picked = new();

    public EncounterWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeys, RoutingStrategies.Tunnel);
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// The encounter to insert, or null. <paramref name="inDocument"/> are the
    /// document's own stat blocks, offered first; <paramref name="library"/>,
    /// if there is one, the SRD's monsters; <paramref name="party"/> where the
    /// builder last left the party.
    /// </summary>
    public static Task<EncounterResult?> ShowAsync(Window owner, IReadOnlyList<StatBlockContent> inDocument, SrdLibrary? library, IReadOnlyList<PartyGroup>? party,
                                                   EncounterRules? rules = null)
    {
        rules ??= EncounterRules.Dnd5e;
        var candidates = Candidates(inDocument, library);
        var start = party is { Count: > 0 } ? party : new[] { new PartyGroup(4, 1) };
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, candidates, start, rules);

        var dialog = new EncounterWindow { _rules = rules };
        dialog.Load(candidates, start);
        return dialog.ShowDialog<EncounterResult?>(owner);
    }

    /// <summary>The document's stat blocks first, each once, then the library's monsters not among them.</summary>
    internal static IReadOnlyList<Candidate> Candidates(IReadOnlyList<StatBlockContent> inDocument, SrdLibrary? library)
    {
        var own = inDocument.GroupBy(b => b.Name).Select(g => new Candidate(g.First(), true)).ToList();
        var names = own.Select(c => c.Monster.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var srd = library?.Entries.Where(e => e.Monster != null && !names.Contains(e.Name)).Select(e => new Candidate(e.Monster!, false)) ?? Enumerable.Empty<Candidate>();
        return own.OrderBy(c => c.Monster.Name).Concat(srd.OrderBy(c => c.Monster.Name)).ToList();
    }

    /// <summary>Candidates whose name has every word searched for, the document's first; all of them for an empty search.</summary>
    internal static IReadOnlyList<Candidate> Find(IReadOnlyList<Candidate> all, string search)
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return all.Where(c => words.All(w => c.Monster.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
                  .OrderBy(c => !c.InDocument).ThenBy(c => !c.Monster.Name.StartsWith(search.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Adds one of a monster: to its line if it is there already.</summary>
    internal static void Add(List<EncounterMonster> picked, StatBlockContent monster)
    {
        var at = picked.FindIndex(m => m.Monster.Equals(monster));
        if (at >= 0) picked[at] = picked[at] with { Count = picked[at].Count + 1 };
        else picked.Add(new EncounterMonster(monster, 1));
    }

    /// <summary>One fewer of a line; none takes it out.</summary>
    internal static void Remove(List<EncounterMonster> picked, int at)
    {
        if (at < 0 || at >= picked.Count) return;
        if (picked[at].Count > 1) picked[at] = picked[at] with { Count = picked[at].Count - 1 };
        else picked.RemoveAt(at);
    }

    internal static string PickedLine(EncounterMonster m, EncounterRules rules, IReadOnlyList<PartyGroup> party) =>
        $"{m.Count} × {m.Monster.Name} — {(rules.Experience(m, party) * m.Count).ToString("N0", CultureInfo.InvariantCulture)} XP" +
        (rules.HasLairs && m.InLair && m.Monster.LairExperience != null ? " (in its lair)" : "");

    /// <summary>A party from what the fields say: a group with a count but no readable level is level 1; levels are 1–20.</summary>
    internal static IReadOnlyList<PartyGroup> ReadParty(string count, string level, string count2, string level2)
    {
        static int Int(string text, int fallback, int min, int max) =>
            int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, min, max) : fallback;
        var party = new List<PartyGroup> { new(Int(count, 0, 0, 20), Int(level, 1, 1, 20)) };
        if (Int(count2, 0, 0, 20) > 0) party.Add(new PartyGroup(Int(count2, 0, 0, 20), Int(level2, 1, 1, 20)));
        return party.Where(g => g.Count > 0).ToList();
    }

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    /// <summary>
    /// The party in two lines of fields; the search and its matches on the
    /// left, Enter adding one; the encounter on the right, Enter taking one
    /// away; the budgets and the difficulty beneath, as they change.
    /// </summary>
    private static async Task<EncounterResult?> ShowTextAsync(ITextScreenHost host, IReadOnlyList<Candidate> all, IReadOnlyList<PartyGroup> start, EncounterRules rules)
    {
        var box = new TextDialog("Encounter Builder", 78, 24);
        string N(int n) => n.ToString(CultureInfo.InvariantCulture);
        box.Add(new TextLabel("_Party:") { Column = 2, Row = 1 });
        var count = box.Add(new TextField(N(start[0].Count)) { Column = 10, Row = 1, Width = 4 });
        box.Add(TextLabel.Literal("characters of level", 15, 1));
        var level = box.Add(new TextField(N(start[0].Level)) { Column = 35, Row = 1, Width = 4 });
        box.Add(new TextLabel("_and:") { Column = 41, Row = 1 });
        var count2 = box.Add(new TextField(start.Count > 1 ? N(start[1].Count) : "0") { Column = 47, Row = 1, Width = 4 });
        box.Add(TextLabel.Literal("more of level", 52, 1));
        var level2 = box.Add(new TextField(start.Count > 1 ? N(start[1].Level) : "1") { Column = 66, Row = 1, Width = 4 });

        box.Add(new TextLabel("_Search:") { Column = 2, Row = 3 });
        var search = box.Add(new TextField("") { Column = 11, Row = 3, Width = 25 });
        box.Add(TextLabel.Literal("In the encounter", 40, 3, bright: true));
        var candidates = box.Add(new TextList(Array.Empty<string>()) { Column = 2, Row = 4, Width = 35, Height = 12 });
        var picked = box.Add(new TextList(Array.Empty<string>()) { Column = 40, Row = 4, Width = 35, Height = 12 });
        box.Add(TextLabel.Literal("Enter adds one. * in the document", 2, 16));
        box.Add(TextLabel.Literal("Enter takes one away.", 40, 16));
        var budgetLabel = box.Add(TextLabel.Literal("", 2, 18));
        var verdict = box.Add(TextLabel.Literal("", 2, 19, bright: true));
        var insertBlocks = box.Add(new TextCheck("Also insert stat _blocks the document does not have", true) { Column = 2, Row = 20 });
        var buttons = box.Buttons(("Insert", "insert", true, false), ("Close", "cancel", false, true));

        IReadOnlyList<Candidate> shown = Array.Empty<Candidate>();
        var chosen = new List<EncounterMonster>();
        IReadOnlyList<PartyGroup> Party() => ReadParty(count.Text, level.Text, count2.Text, level2.Text);

        void Totals()
        {
            var budgets = rules.Budgets(Party());
            var total = rules.Experience(chosen, Party());
            budgetLabel.Text = EncounterRules.BudgetLine(budgets);
            verdict.Text = $"{total.ToString("N0", CultureInfo.InvariantCulture)} XP: {rules.Rate(total, budgets)}";
            picked.Items = chosen.Select(m => PickedLine(m, rules, Party())).ToList();
            buttons[0].Enabled = chosen.Count > 0 && Party().Count > 0;
        }
        void ShowPicked(int keep)
        {
            Totals();   // which lists the encounter: its XP depends on the party
            if (chosen.Count > 0) picked.Select(Math.Clamp(keep, 0, chosen.Count - 1));
        }
        void Search()
        {
            shown = Find(all, search.Text);
            candidates.Items = shown.Select(c => c.Monster.Name + (c.InDocument ? " *" : "") + " " + rules.Strength(c.Monster)).ToList();
        }
        search.TextChanged += _ => Search();
        foreach (var field in new[] { count, level, count2, level2 }) field.TextChanged += _ => Totals();
        candidates.Chosen += i => { if (i < shown.Count) { Add(chosen, shown[i].Monster); ShowPicked(chosen.Count - 1); } };
        picked.Chosen += i => { Remove(chosen, i); ShowPicked(i); };
        Search();
        Totals();

        return await host.ShowTextDialogAsync(box) == "insert" ? new EncounterResult(Party(), chosen.ToList(), insertBlocks.IsChecked) : null;
    }

    // ========================================
    // THE WINDOW
    // ========================================

    private void Load(IReadOnlyList<Candidate> all, IReadOnlyList<PartyGroup> party)
    {
        _all = all;
        CountBox.Text = party[0].Count.ToString(CultureInfo.InvariantCulture);
        LevelBox.Text = party[0].Level.ToString(CultureInfo.InvariantCulture);
        Count2Box.Text = party.Count > 1 ? party[1].Count.ToString(CultureInfo.InvariantCulture) : "";
        Level2Box.Text = party.Count > 1 ? party[1].Level.ToString(CultureInfo.InvariantCulture) : "";

        foreach (var box in new[] { CountBox, LevelBox, Count2Box, Level2Box }) box.TextChanged += (_, _) => Totals();
        SearchBox.TextChanged += (_, _) => Search();
        CandidateList.DoubleTapped += (_, _) => OnAdd(this, new RoutedEventArgs());
        Picked.SelectionChanged += (_, _) => LairButton.IsChecked = Current is { InLair: true };
        Search();
        ShowPicked(0);
        Opened += (_, _) => SearchBox.Focus();
    }

    internal IReadOnlyList<PartyGroup> Party => ReadParty(CountBox.Text ?? "", LevelBox.Text ?? "", Count2Box.Text ?? "", Level2Box.Text ?? "");

    internal IReadOnlyList<EncounterMonster> Monsters => _picked;

    private EncounterMonster? Current => Picked.SelectedIndex >= 0 && Picked.SelectedIndex < _picked.Count ? _picked[Picked.SelectedIndex] : null;

    private void Search()
    {
        _shown = Find(_all, SearchBox.Text ?? "");
        CandidateList.ItemsSource = _shown.Select(c => c.LineFor(_rules)).ToList();
        CandidateList.SelectedIndex = _shown.Count > 0 ? 0 : -1;
        AddButton.IsEnabled = _shown.Count > 0;
    }

    private void ShowPicked(int select)
    {
        Picked.ItemsSource = _picked.Select(m => PickedLine(m, _rules, Party)).ToList();
        Picked.SelectedIndex = _picked.Count == 0 ? -1 : Math.Clamp(select, 0, _picked.Count - 1);
        Totals();
    }

    /// <summary>The budgets, the total, and the bar: filled to the total's share of the High budget.</summary>
    private void Totals()
    {
        var budgets = _rules.Budgets(Party);
        var total = _rules.Experience(_picked, Party);
        DifficultyText.Text = _rules.Rate(total, budgets);
        TotalText.Text = $"{total.ToString("N0", CultureInfo.InvariantCulture)} XP";
        BudgetText.Text = Party.Count == 0
            ? "Give the party: how many characters, and their level."
            : $"For {EncounterBuilder.PartyText(Party)}: {EncounterRules.BudgetLine(budgets)}";
        var highest = budgets.Count > 0 ? budgets[^1].Experience : 0;
        BudgetBar.Value = highest > 0 ? Math.Min(1, total / (double)highest) : 0;
        LairButton.IsVisible = _rules.HasLairs;
        InsertButton.IsEnabled = _picked.Count > 0 && Party.Count > 0;
    }

    private void OnAdd(object? sender, RoutedEventArgs e)
    {
        if (CandidateList.SelectedIndex < 0 || CandidateList.SelectedIndex >= _shown.Count) return;
        Add(_picked, _shown[CandidateList.SelectedIndex].Monster);
        ShowPicked(_picked.FindIndex(m => m.Monster.Equals(_shown[CandidateList.SelectedIndex].Monster)));
    }

    private void OnMore(object? sender, RoutedEventArgs e)
    {
        if (Current is not { } current) return;
        var at = Picked.SelectedIndex;
        _picked[at] = current with { Count = current.Count + 1 };
        ShowPicked(at);
    }

    private void OnFewer(object? sender, RoutedEventArgs e)
    {
        var at = Picked.SelectedIndex;
        Remove(_picked, at);
        ShowPicked(at);
    }

    private void OnLair(object? sender, RoutedEventArgs e)
    {
        if (Current is not { } current) { LairButton.IsChecked = false; return; }
        var at = Picked.SelectedIndex;
        _picked[at] = current with { InLair = LairButton.IsChecked == true && current.Monster.LairExperience != null };
        ShowPicked(at);
    }

    private void OnKeys(object? sender, KeyEventArgs e)
    {
        // Enter in the search adds the first match; up and down move through the matches.
        if (SearchBox.IsFocused && e.Key is Key.Down or Key.Up && _shown.Count > 0)
        {
            CandidateList.SelectedIndex = Math.Clamp(CandidateList.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, _shown.Count - 1);
            CandidateList.ScrollIntoView(CandidateList.SelectedIndex);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && (SearchBox.IsFocused || CandidateList.IsFocused))
        {
            OnAdd(this, e);
            e.Handled = true;
        }
    }

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        if (!InsertButton.IsEnabled) return;
        Close(new EncounterResult(Party, _picked.ToList(), InsertBlocksBox.IsChecked == true));
    }
}

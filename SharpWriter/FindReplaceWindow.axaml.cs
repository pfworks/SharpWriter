using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace SharpWriter;

/// <summary>
/// Modeless Find and Replace. Modeless so the document stays visible and
/// editable while searching, which is what every word processor does and what
/// makes repeated Find Next usable.
/// </summary>
public partial class FindReplaceWindow : DialogWindowBase
{
    private readonly MainWindow _main;
    private readonly Preferences _prefs;
    private readonly FindSession _session;
    private bool _loadingOptions;

    public FindReplaceWindow(MainWindow main, Preferences prefs, bool focusReplace = false)
    {
        _main = main;
        _prefs = prefs;
        _session = new FindSession(main);

        InitializeComponent();

        _loadingOptions = true;
        MatchCaseBox.IsChecked = prefs.FindMatchCase;
        WholeWordBox.IsChecked = prefs.FindWholeWord;
        WrapAroundBox.IsChecked = prefs.FindWrapAround;
        RegexBox.IsChecked = prefs.FindUseRegex;
        WildcardsBox.IsChecked = prefs.FindWildcards && !prefs.FindUseRegex;
        PrefixBox.IsChecked = prefs.FindPrefix;
        SuffixBox.IsChecked = prefs.FindSuffix;
        _loadingOptions = false;
        FollowOptions();

        // Special puts its code in the box last typed in, as Word's does.
        FindBox.GotFocus += (_, _) => _lastBox = FindBox;
        ReplaceBox.GotFocus += (_, _) => _lastBox = ReplaceBox;

        Opened += (_, _) =>
        {
            // Prefilled from a single-line selection, as Word does (escaped, for a pattern).
            if (Session.SeedFromSelection() is { } seed) FindBox.Text = seed;
            if (focusReplace) FocusReplaceBox();
            else FocusFindBox();
            UpdateMatchCount();
        };
    }

    /// <summary>The session, brought up to date with what the dialog shows.</summary>
    private FindSession Session
    {
        get
        {
            _session.Term = FindBox.Text ?? "";
            _session.Replacement = ReplaceBox.Text ?? "";
            _session.MatchCase = MatchCaseBox.IsChecked == true;
            _session.WholeWord = WholeWordBox.IsChecked == true;
            _session.WrapAround = WrapAroundBox.IsChecked == true;
            _session.UseRegex = RegexBox.IsChecked == true;
            _session.Wildcards = WildcardsBox.IsChecked == true && RegexBox.IsChecked != true;
            _session.MatchPrefix = PrefixBox.IsChecked == true;
            _session.MatchSuffix = SuffixBox.IsChecked == true;
            return _session;
        }
    }

    private bool MatchCase => MatchCaseBox.IsChecked == true;
    private bool WholeWord => WholeWordBox.IsChecked == true;
    private bool WrapAround => WrapAroundBox.IsChecked == true;

    public void FocusFindBox() => FocusAndSelect(FindBox);

    /// <summary>Puts the caret in the Replace field, for Edit &gt; Replace.</summary>
    public void FocusReplaceBox() => FocusAndSelect(ReplaceBox);

    /// <summary>
    /// Focuses a field with its contents selected, so typing replaces the
    /// seeded term. The SelectAll is deferred: run inline, it lands before the
    /// text assignment has settled and leaves the caret at 0 with nothing
    /// selected, so the next keystroke prepends instead of replacing.
    /// </summary>
    private static void FocusAndSelect(TextBox box)
    {
        box.Focus();
        Dispatcher.UIThread.Post(() => box.SelectAll(), DispatcherPriority.Input);
    }

    // ========================================
    // OPTIONS
    // ========================================

    private void OnOptionChanged(object? sender, RoutedEventArgs e)
    {
        if (_loadingOptions) return;
        _prefs.FindMatchCase = MatchCase;
        _prefs.FindWholeWord = WholeWord;
        _prefs.FindWrapAround = WrapAround;
        _prefs.FindUseRegex = RegexBox.IsChecked == true;
        // Wildcards and patterns are two ways of saying a pattern: one at a time.
        if (sender == WildcardsBox && WildcardsBox.IsChecked == true) RegexBox.IsChecked = false;
        if (sender == RegexBox && RegexBox.IsChecked == true) WildcardsBox.IsChecked = false;
        _prefs.FindUseRegex = RegexBox.IsChecked == true;
        _prefs.FindWildcards = WildcardsBox.IsChecked == true;
        _prefs.FindPrefix = PrefixBox.IsChecked == true;
        _prefs.FindSuffix = SuffixBox.IsChecked == true;
        FollowOptions();
        UpdateMatchCount();
    }

    /// <summary>
    /// As Word greys them: with wildcards, Match case and Whole word (wildcards
    /// are case-sensitive, and &lt; &gt; say where words are) and prefix and suffix;
    /// with a .NET pattern, prefix and suffix.
    /// </summary>
    private void FollowOptions()
    {
        var wild = WildcardsBox.IsChecked == true;
        var pattern = RegexBox.IsChecked == true;
        MatchCaseBox.IsEnabled = WholeWordBox.IsEnabled = !wild;
        PrefixBox.IsEnabled = SuffixBox.IsEnabled = !wild && !pattern;
    }

    // ========================================
    // SPECIAL
    // ========================================

    /// <summary>The box Special puts its code in: the one last typed in.</summary>
    private TextBox? _lastBox;

    /// <summary>Word's Special list: what each code finds, and the code. Some are for Find only, some Replace only.</summary>
    internal static readonly (string Label, string Code, bool Find, bool Replace)[] Specials =
    {
        ("Paragraph Mark", "^p", true, true), ("Tab Character", "^t", true, true), ("Any Character", "^?", true, false),
        ("Any Digit", "^#", true, false), ("Any Letter", "^$", true, false), ("Caret Character", "^^", true, true),
        ("Find What Text", "^&", false, true), ("Footnote Mark", "^f", true, false), ("Endnote Mark", "^e", true, false),
        ("Graphic", "^g", true, false), ("Manual Line Break", "^l", true, true), ("Em Dash", "^+", true, true),
        ("En Dash", "^=", true, true), ("Nonbreaking Hyphen", "^~", true, true), ("Optional Hyphen", "^-", true, true),
        ("Nonbreaking Space", "^s", true, true), ("White Space", "^w", true, false),
    };

    private void OnSpecial(object? sender, RoutedEventArgs e)
    {
        var replacing = _lastBox == ReplaceBox;
        var menu = new ContextMenu();
        foreach (var (label, code, find, replace) in Specials)
        {
            if (replacing ? !replace : !find) continue;
            var item = new MenuItem { Header = $"{label}  {code}" };
            item.Click += (_, _) => InsertSpecial(code);
            menu.Items.Add(item);
        }
        menu.Open(SpecialButton);
    }

    // ========================================
    // FORMATTING (Phase 62.2)
    // ========================================

    /// <summary>Format...: the formatting of the box last typed in, Find's or Replace's, as Word's Format button sets it.</summary>
    private async void OnFormat(object? sender, RoutedEventArgs e)
    {
        var replacing = _lastBox == ReplaceBox;
        var styles = _main.CurrentEditor.Document.Styles.Names;
        var chosen = await FindFormatWindow.ShowAsync(this, replacing ? _session.ReplaceFormat : _session.FindFormat, styles, replacing);
        if (chosen == null) return;
        SetFormat(replacing, chosen.IsEmpty ? null : chosen);
    }

    /// <summary>No Formatting: the box last typed in looks for (or gives) none.</summary>
    private void OnNoFormatting(object? sender, RoutedEventArgs e) => SetFormat(_lastBox == ReplaceBox, null);

    /// <summary>Sets Find's or Replace's formatting and says it under the boxes.</summary>
    public void SetFormat(bool replacing, Model.FindFormat? format)
    {
        if (replacing) _session.ReplaceFormat = format;
        else _session.FindFormat = format;
        FindFormatText.Text = _session.FindFormat is { } find ? "Find " + find.Describe().Replace("Format:", "format:") : "";
        ReplaceFormatText.Text = _session.ReplaceFormat is { } give ? "Replace " + give.Describe().Replace("Format:", "format:") : "";
        UpdateMatchCount();
    }

    /// <summary>A code put in at the caret of the box last typed in, as Word's Special does.</summary>
    public void InsertSpecial(string code)
    {
        var box = _lastBox ?? FindBox;
        var text = box.Text ?? "";
        var at = Math.Clamp(box.CaretIndex, 0, text.Length);
        box.Text = text[..at] + code + text[at..];
        box.CaretIndex = at + code.Length;
        box.Focus();
    }

    private void OnSearchTermChanged(object? sender, TextChangedEventArgs e) => UpdateMatchCount();

    private void OnFindBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        // Shift+Enter searches backwards, matching common editor convention.
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) FindPrevious();
        else FindNext();
        e.Handled = true;
    }

    private void OnReplaceBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ReplaceOne();
        e.Handled = true;
    }

    // ========================================
    // SEARCH
    // ========================================

    private void OnFindNext(object? sender, RoutedEventArgs e) => FindNext();
    private void OnFindPrevious(object? sender, RoutedEventArgs e) => FindPrevious();
    private void OnReplace(object? sender, RoutedEventArgs e) => ReplaceOne();
    private void OnReplaceAll(object? sender, RoutedEventArgs e) => ReplaceAll();

    /// <summary>Entry point for the F3 / Shift+F3 accelerators.</summary>
    public void TriggerFind(bool backwards)
    {
        if (backwards) FindPrevious();
        else FindNext();
    }

    // The searching itself is FindSession's; the dialog shows what it says.
    private void FindNext() => SetResult(Session.FindNext());
    private void FindPrevious() => SetResult(Session.FindPrevious());
    private void ReplaceOne() => SetResult(Session.ReplaceOne());
    private void ReplaceAll() => SetResult(Session.ReplaceAll());
    private void UpdateMatchCount() => SetResult(Session.Count());

    private void SetResult(string message) => ResultText.Text = message;

    protected override void CancelDialog()
    {
        Close();
        _main.FocusEditor();
    }
}

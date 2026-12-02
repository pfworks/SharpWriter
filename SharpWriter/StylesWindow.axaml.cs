using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What the Styles dialog asks the window to do to the document.</summary>
public interface IStyleHost
{
    StyleSheet DocumentStyles { get; }
    int ParagraphsIn(string style);
    void ApplyStyleByName(string name);
    Task<string?> NewStyleAsync(Window owner);
    Task<bool> ModifyStyleAsync(Window owner, string name);
    void DeleteStyleByName(string name);
    void UpdateStyleToMatch(string name);
}

/// <summary>
/// Format ▸ Style ▸ Styles: the document's styles, each in words, and what
/// can be done with them: apply one to the selection, make a new one (from
/// the caret's paragraph), modify one, delete one of the user's own, or
/// update one to match the caret's paragraph. Each is one undo step, done at
/// once; the dialog stays open until Close.
/// </summary>
public partial class StylesWindow : DialogWindowBase
{
    private IStyleHost _host = null!;

    public StylesWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close();

    public static Task ShowAsync(Window owner, IStyleHost host, string current)
    {
        if (owner is ITextScreenHost { InTextScreen: true } screen)
            return ShowTextAsync(owner, screen, host, current);

        var dialog = new StylesWindow { _host = host };
        dialog.Refresh(current);
        return dialog.ShowDialog(owner);
    }

    private string? Selected => StyleList.SelectedItem as string;

    internal void Refresh(string? select)
    {
        var names = _host.DocumentStyles.Names;
        StyleList.ItemsSource = names;
        StyleList.SelectedItem = names.FirstOrDefault(n => string.Equals(n, select, StringComparison.OrdinalIgnoreCase)) ?? names.FirstOrDefault();
        ShowSelected();
    }

    private void ShowSelected()
    {
        var name = Selected;
        var has = name != null;
        ApplyButton.IsEnabled = ModifyButton.IsEnabled = UpdateButton.IsEnabled = has;
        DeleteButton.IsEnabled = has && !StyleSheet.IsBuiltIn(name!);
        DescriptionText.Text = has ? StyleSheet.Describe(_host.DocumentStyles.Get(name)) : "";
        var used = has ? _host.ParagraphsIn(name!) : 0;
        UsageText.Text = !has ? ""
            : (used == 0 ? "No paragraph uses it" : used == 1 ? "One paragraph uses it" : $"{used} paragraphs use it")
              + (StyleSheet.IsBuiltIn(name!) ? "; one of #Writer's own, which can be changed but not deleted." : ".");
    }

    private void OnPicked(object? sender, SelectionChangedEventArgs e) => ShowSelected();

    private void OnApplyTapped(object? sender, Avalonia.Input.TappedEventArgs e) => OnApply(sender, e);

    private void OnApply(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } name) return;
        _host.ApplyStyleByName(name);
        ShowSelected();
    }

    private async void OnNew(object? sender, RoutedEventArgs e)
    {
        if (await _host.NewStyleAsync(this) is { } made) Refresh(made);
    }

    private async void OnModify(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } name) return;
        if (await _host.ModifyStyleAsync(this, name)) Refresh(_host.DocumentStyles.Contains(name) ? name : null);
        else ShowSelected();
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } name || StyleSheet.IsBuiltIn(name)) return;
        _host.DeleteStyleByName(name);
        Refresh(StyleSheet.NormalStyle);
    }

    private void OnUpdate(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } name) return;
        _host.UpdateStyleToMatch(name);
        Refresh(name);
    }

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    private static async Task ShowTextAsync(Window owner, ITextScreenHost screen, IStyleHost host, string current)
    {
        var box = new TextDialog("Styles", 60, 18);
        var names = host.DocumentStyles.Names;
        var list = box.Add(new TextList(names, Math.Max(0, names.ToList().FindIndex(n => n == current))) { Column = 2, Row = 1, Width = 30, Height = 10 });
        var described = box.Add(TextLabel.Literal("", 2, 12));
        void Show()
        {
            var name = list.Selected >= 0 && list.Selected < list.Items.Count ? list.Items[list.Selected] : null;
            var text = name == null ? "" : StyleSheet.Describe(host.DocumentStyles.Get(name));
            described.Text = text.Length > 56 ? text[..55] + "…" : text;
        }
        list.SelectionChanged += _ => Show();
        Show();

        string? Name() => list.Selected >= 0 && list.Selected < list.Items.Count ? list.Items[list.Selected] : null;
        void Reload(string? select)
        {
            var now = host.DocumentStyles.Names;
            list.Items = now;
            var at = now.ToList().FindIndex(n => string.Equals(n, select, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) list.Select(at);
            Show();
        }

        box.Buttons(("_Apply", "apply", true, false), ("_New", "new", false, false), ("_Modify", "modify", false, false),
                    ("_Delete", "delete", false, false), ("_Update", "update", false, false), ("Close", "close", false, true));
        box.OnButton = id =>
        {
            var name = Name();
            switch (id)
            {
                case "apply" when name != null:
                    host.ApplyStyleByName(name);
                    return true;
                case "new":
                    _ = New();
                    return false;
                case "modify" when name != null:
                    _ = Modify(name);
                    return false;
                case "delete" when name != null && !StyleSheet.IsBuiltIn(name):
                    host.DeleteStyleByName(name);
                    Reload(StyleSheet.NormalStyle);
                    return false;
                case "update" when name != null:
                    host.UpdateStyleToMatch(name);
                    Reload(name);
                    return false;
                case "close":
                    return true;
            }
            return false;
        };
        async Task Modify(string name) { if (await host.ModifyStyleAsync(owner, name)) Reload(name); }
        async Task New() { if (await host.NewStyleAsync(owner) is { } made) Reload(made); }
        await screen.ShowTextDialogAsync(box);
    }
}

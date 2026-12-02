using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What was chosen in the gallery: a template to start from, or one of the user's to delete.</summary>
public sealed record TemplateChoice(DocumentTemplate Template, bool Delete = false);

/// <summary>
/// File ▸ New from Template: #Writer's templates, then the user's own, with
/// the selected one's first page and what it is for. Create (or a
/// double-click) starts a new document from it; one of the user's own can be
/// deleted, which the window asks about first.
/// </summary>
public partial class TemplatesWindow : DialogWindowBase
{
    private readonly List<DocumentTemplate?> _rows = new();   // null: a heading
    private Func<DocumentTemplate, TextDocument>? _make;
    private readonly Dictionary<DocumentTemplate, Avalonia.Media.Imaging.Bitmap?> _pictures = new();

    public TemplatesWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The choice, or null when cancelled. <paramref name="make"/> builds a template's document, for its picture.</summary>
    public static Task<TemplateChoice?> ShowAsync(Window owner, IReadOnlyList<DocumentTemplate> builtIn, IReadOnlyList<DocumentTemplate> mine,
                                                  Func<DocumentTemplate, TextDocument> make, DocumentTemplate? select = null)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, builtIn, mine, select);

        var dialog = new TemplatesWindow();
        dialog.Load(builtIn, mine, make, select);
        dialog.Opened += (_, _) => dialog.TemplateList.Focus();
        return dialog.ShowDialog<TemplateChoice?>(owner);
    }

    public void Load(IReadOnlyList<DocumentTemplate> builtIn, IReadOnlyList<DocumentTemplate> mine, Func<DocumentTemplate, TextDocument> make, DocumentTemplate? select)
    {
        _make = make;
        var items = new List<ListBoxItem>();
        void Heading(string text)
        {
            _rows.Add(null);
            items.Add(new ListBoxItem { Content = text, IsEnabled = false, FontWeight = Avalonia.Media.FontWeight.SemiBold });
        }
        Heading("#Writer's");
        foreach (var t in builtIn) { _rows.Add(t); items.Add(new ListBoxItem { Content = t.Name }); }
        Heading("Yours");
        if (mine.Count == 0) { _rows.Add(null); items.Add(new ListBoxItem { Content = "(Save as Template adds them)", IsEnabled = false }); }
        foreach (var t in mine) { _rows.Add(t); items.Add(new ListBoxItem { Content = t.Name }); }
        TemplateList.ItemsSource = items;

        var at = select == null ? -1 : _rows.FindIndex(r => r != null && r.Name == select.Name && r.Path == select.Path);
        TemplateList.SelectedIndex = at >= 0 ? at : 1;
    }

    public DocumentTemplate? Selected => TemplateList.SelectedIndex >= 0 && TemplateList.SelectedIndex < _rows.Count ? _rows[TemplateList.SelectedIndex] : null;

    private void OnSelected(object? sender, SelectionChangedEventArgs e)
    {
        var template = Selected;
        CreateButton.IsEnabled = template != null;
        DeleteButton.IsEnabled = template?.Path != null;
        if (template == null) return;
        DescriptionText.Text = template.Description;
        if (!_pictures.TryGetValue(template, out var picture))
        {
            try { picture = TemplateStore.Thumbnail(_make!(template)); }
            catch (Exception exception) when (exception is System.IO.IOException or FormatException or System.IO.InvalidDataException or UnauthorizedAccessException)
            {
                picture = null;
                DescriptionText.Text = $"{template.Description} It cannot be read: {exception.Message}";
            }
            _pictures[template] = picture;
        }
        Preview.Source = picture;
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e) => OnCreate(sender, e);

    private void OnCreate(object? sender, RoutedEventArgs e)
    {
        if (Selected is { } template) Close(new TemplateChoice(template));
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (Selected is { Path: not null } template) Close(new TemplateChoice(template, Delete: true));
    }

    private static async Task<TemplateChoice?> ShowTextAsync(ITextScreenHost host, IReadOnlyList<DocumentTemplate> builtIn, IReadOnlyList<DocumentTemplate> mine, DocumentTemplate? select)
    {
        var all = builtIn.Concat(mine).ToList();
        var names = builtIn.Select(t => t.Name).Concat(mine.Select(t => "Yours: " + t.Name)).ToList();
        var box = new TextDialog("New from Template", 64, 20);
        box.Add(new TextLabel("_Templates:") { Column = 2, Row = 1 });
        var list = box.Add(new TextList(names, Math.Max(0, select == null ? 0 : all.FindIndex(t => t.Name == select.Name && t.Path == select.Path)))
                           { Column = 2, Row = 2, Width = 26, Height = 13 });
        var description = new List<TextLabel>();
        for (var i = 0; i < 6; i++) description.Add(box.Add(TextLabel.Literal("", 31, 2 + i)));
        void Describe(int index)
        {
            var lines = index < all.Count ? TextDialog.Wrap(all[index].Description, 30) : new List<string>();
            for (var i = 0; i < description.Count; i++) description[i].Text = i < lines.Count ? lines[i].Replace("_", " ") : "";
        }
        list.SelectionChanged += Describe;
        list.Chosen += _ => box.Close("create");
        Describe(list.Selected);
        box.Focus(list);
        box.Buttons(("_Create", "create", true, false), ("Cancel", "cancel", false, true), ("_Delete", "delete", false, false));
        box.OnButton = id => id != "delete" || list.Selected < all.Count && all[list.Selected].Path != null;

        var result = await host.ShowTextDialogAsync(box);
        if (list.Selected >= all.Count) return null;
        return result switch
        {
            "create" => new TemplateChoice(all[list.Selected]),
            "delete" => new TemplateChoice(all[list.Selected], Delete: true),
            _ => null,
        };
    }
}

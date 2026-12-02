using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// Create Source and Edit Source (Phase 58), as Word's: the kind of source,
/// then the fields that kind has, and the tag citations name it by.
/// </summary>
public partial class SourceWindow : DialogWindowBase
{
    private Source _source = new();
    private IReadOnlyList<string> _taken = Array.Empty<string>();
    private readonly Dictionary<SourceFields.Field, TextBox> _boxes = new();

    public SourceWindow()
    {
        InitializeComponent();
        TypeBox.ItemsSource = Enum.GetValues<SourceType>().Select(SourceFields.TypeName).ToList();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// The source as edited, or a new one when <paramref name="source"/> is
    /// null; null when cancelled. <paramref name="taken"/> are the other
    /// sources' tags, which this one's must not be.
    /// </summary>
    public static Task<Source?> ShowAsync(Window owner, Source? source, IReadOnlyList<string> taken)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, source, taken);
        var dialog = new SourceWindow { _source = source ?? new Source(), _taken = taken };
        dialog.Title = dialog.TitleText.Text = source == null ? "Create Source" : "Edit Source";
        dialog.TagBox.Text = dialog._source.Tag;
        dialog.TypeBox.SelectedIndex = (int)dialog._source.Type;
        dialog.BuildFields();
        dialog.Opened += (_, _) => dialog.TypeBox.Focus();
        return dialog.ShowDialog<Source?>(owner);
    }

    /// <summary>The fields the chosen kind has, what was typed in them kept across a change of kind.</summary>
    private void BuildFields()
    {
        _source = Read();
        var type = (SourceType)Math.Max(0, TypeBox.SelectedIndex);
        _boxes.Clear();
        FieldsGrid.Children.Clear();
        FieldsGrid.RowDefinitions.Clear();
        foreach (var field in SourceFields.All.Where(f => f.For(type)))
        {
            var row = FieldsGrid.RowDefinitions.Count;
            FieldsGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = field.Label.Replace("_", "") + ":", VerticalAlignment = VerticalAlignment.Center };
            var box = new TextBox { Text = field.Get(_source), Margin = new Avalonia.Thickness(0, 3) };
            Grid.SetRow(label, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            FieldsGrid.Children.Add(label);
            FieldsGrid.Children.Add(box);
            _boxes[field] = box;
        }
    }

    /// <summary>The source as the boxes have it now.</summary>
    private Source Read()
    {
        var source = _source with { Type = (SourceType)Math.Max(0, TypeBox.SelectedIndex), Tag = TagBox.Text ?? "" };
        foreach (var (field, box) in _boxes) source = field.Set(source, box.Text ?? "");
        return source;
    }

    private void OnTypeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized && _boxes.Count > 0) BuildFields();
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        var source = SourceFields.Finished(Read(), _taken);
        if (_taken.Contains(source.Tag, StringComparer.OrdinalIgnoreCase))
        {
            TagBox.Text = Citations.NewTag(source, _taken);
            TagBox.Focus();
            return;   // a tag another source has: a new one offered
        }
        Close(source);
    }

    // ---- on a text screen -----------------------------------------------------

    private static async Task<Source?> ShowTextAsync(ITextScreenHost host, Source? source, IReadOnlyList<string> taken)
    {
        var current = source ?? new Source();
        if (source == null)
        {
            if (await ChooseTypeAsync(host, current.Type) is not { } type) return null;
            current = current with { Type = type };
        }
        return await FieldsTextAsync(host, current, source == null, taken);
    }

    private static async Task<SourceType?> ChooseTypeAsync(ITextScreenHost host, SourceType type)
    {
        var box = new TextDialog("Type of Source", 40, 14);
        var list = box.Add(new TextList(Enum.GetValues<SourceType>().Select(SourceFields.TypeName).ToList(), (int)type) { Column = 2, Row = 1, Width = 36, Height = 8 });
        box.Focus(list);
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        return await host.ShowTextDialogAsync(box) == "ok" && list.Selected >= 0 ? (SourceType)list.Selected : null;
    }

    private static async Task<Source?> FieldsTextAsync(ITextScreenHost host, Source current, bool creating, IReadOnlyList<string> taken)
    {
        while (true)
        {
            var fields = SourceFields.All.Where(f => f.For(current.Type)).ToList();
            var box = new TextDialog((creating ? "Create Source: " : "Edit Source: ") + SourceFields.TypeName(current.Type), 72, fields.Count + 7);
            var boxes = new List<(SourceFields.Field Field, TextField Box)>();
            for (var i = 0; i < fields.Count; i++)
            {
                box.Add(new TextLabel(fields[i].Label + ":") { Column = 2, Row = 1 + i });
                boxes.Add((fields[i], box.Add(new TextField(fields[i].Get(current)) { Column = 22, Row = 1 + i, Width = 46 })));
            }
            box.Add(new TextLabel("Ta_g name:") { Column = 2, Row = 2 + fields.Count });
            var tag = box.Add(new TextField(current.Tag) { Column = 22, Row = 2 + fields.Count, Width = 20 });
            box.Focus(boxes[0].Box);
            box.Buttons(("OK", "ok", true, false), ("_Type...", "type", false, false), ("Cancel", "cancel", false, true));
            var pressed = await host.ShowTextDialogAsync(box);
            if (pressed is not ("ok" or "type")) return null;
            foreach (var (field, input) in boxes) current = field.Set(current, input.Text);
            current = current with { Tag = tag.Text };
            if (pressed == "type")
            {
                if (await ChooseTypeAsync(host, current.Type) is { } type) current = current with { Type = type };
                continue;
            }
            var finished = SourceFields.Finished(current, taken);
            if (taken.Contains(finished.Tag, StringComparer.OrdinalIgnoreCase)) { current = finished with { Tag = Citations.NewTag(finished, taken) }; continue; }
            return finished;
        }
    }
}

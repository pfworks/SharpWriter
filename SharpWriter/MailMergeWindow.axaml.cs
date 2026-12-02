using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What the Mail Merge dialog was closed to do, and the recipient it was showing.</summary>
public sealed record MergeAction(MergeAction.Kinds Kind, int Record, string? NameBy = null)
{
    public enum Kinds { ChooseList, Detach, ToDocument, ToPdfs }
}

/// <summary>
/// Tools ▸ Mail Merge: the recipient list, the fields to put in at the caret,
/// a preview of each recipient's page, and the merge. Inserting a field and
/// stepping through the preview happen here; choosing a list, detaching it
/// and merging close the dialog with what to do, which the window does.
/// </summary>
public partial class MailMergeWindow : DialogWindowBase
{
    private const string ByNumber = "(their number)";

    private TextDocument _document = new();
    private MailMergeSettings? _settings;
    private MergeData? _data;
    private Action<string>? _insert;
    private int _record;

    public MailMergeWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>
    /// Opens the dialog for a document, with its list as read (null when none,
    /// or it could not be read: <paramref name="problem"/> says why), at a
    /// recipient. <paramref name="insert"/> puts a field in at the caret.
    /// </summary>
    public static Task<MergeAction?> ShowAsync(Window owner, TextDocument document, MergeData? data, string? problem, int record, Action<string> insert)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, document, data, problem, record, insert);
        var dialog = new MailMergeWindow();
        dialog.Load(document, data, problem, record, insert);
        return dialog.ShowDialog<MergeAction?>(owner);
    }

    public void Load(TextDocument document, MergeData? data, string? problem, int record, Action<string> insert)
    {
        _document = document;
        _settings = document.MailMerge;
        _data = data;
        _insert = insert;
        _record = data == null ? 0 : Math.Clamp(record, 0, Math.Max(0, data.Rows.Count - 1));

        SourceText.Text = _settings == null ? "No list: choose one to make this a mail merge."
            : _settings.DataSource.Length > 0 ? Path.GetFileName(_settings.DataSource) : "Fields from a Word document, with no list.";
        SummaryText.Text = problem ?? Summary(data);
        DetachButton.IsEnabled = _settings != null;

        var fields = _settings?.Fields ?? Array.Empty<string>();
        FieldsList.ItemsSource = fields.ToList();
        if (fields.Count > 0) FieldsList.SelectedIndex = 0;
        InsertButton.IsEnabled = fields.Count > 0;

        NameByBox.ItemsSource = new[] { ByNumber }.Concat(fields).ToList();
        NameByBox.SelectedIndex = 0;

        MergeButton.IsEnabled = PdfButton.IsEnabled = data is { Rows.Count: > 0 };
        ShowMergeNote();
        ShowRecord();
    }

    /// <summary>What a merge will make: worth saying when the document has no fields, or fields the list lacks.</summary>
    private void ShowMergeNote()
    {
        var missing = _data == null || _settings == null ? Array.Empty<string>() : MailMerge.Missing(_document, _settings, _data);
        var used = _settings == null ? 0 : MailMerge.FieldsIn(_document, _settings).Count;
        MissingText.Text = _data == null ? "Choose a list to merge."
            : missing.Count > 0 ? $"The list has no column for {string.Join(", ", missing.Select(MailMerge.FieldText))}: they will be left empty."
            : used == 0 ? "The document has no fields yet: every copy will be the same."
            : $"{_data.Rows.Count} {(_data.Rows.Count == 1 ? "copy" : "copies")}, one for each recipient.";
    }

    /// <summary>"24 recipients. Columns: FirstName, Town."</summary>
    public static string Summary(MergeData? data) => data == null ? ""
        : $"{data.Rows.Count} {(data.Rows.Count == 1 ? "recipient" : "recipients")}. Columns: {string.Join(", ", data.Fields)}.";

    private void ShowRecord()
    {
        var count = _data?.Rows.Count ?? 0;
        PreviousButton.IsEnabled = _record > 0;
        NextButton.IsEnabled = _record < count - 1;
        RecordText.Text = count == 0 ? "No recipients" : $"Recipient {_record + 1} of {count}";
        Preview.Source = count == 0 || _settings == null ? TemplateStore.Thumbnail(_document)
            : TemplateStore.Thumbnail(MailMerge.Fill(_document, _settings, _data!.Record(_record)));
    }

    public int Record => _record;

    private void OnPrevious(object? sender, RoutedEventArgs e) { if (_record > 0) { _record--; ShowRecord(); } }
    private void OnNext(object? sender, RoutedEventArgs e) { if (_data != null && _record < _data.Rows.Count - 1) { _record++; ShowRecord(); } }

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        if (FieldsList.SelectedItem is not string field) return;
        _insert?.Invoke(field);
        ShowMergeNote();
        ShowRecord();   // the page now has the field
    }

    private void OnFieldDoubleTapped(object? sender, TappedEventArgs e) => OnInsert(sender, e);

    private void OnChoose(object? sender, RoutedEventArgs e) => Close(new MergeAction(MergeAction.Kinds.ChooseList, _record));
    private void OnDetach(object? sender, RoutedEventArgs e) => Close(new MergeAction(MergeAction.Kinds.Detach, _record));
    private void OnMergeToDocument(object? sender, RoutedEventArgs e) => Close(new MergeAction(MergeAction.Kinds.ToDocument, _record));
    private void OnMergeToPdfs(object? sender, RoutedEventArgs e) =>
        Close(new MergeAction(MergeAction.Kinds.ToPdfs, _record, NameByBox.SelectedItem as string is { } by && by != ByNumber ? by : null));

    // ========================================
    // THE TEXT SCREEN
    // ========================================

    /// <summary>The same on the text screen: the fields and the recipients as lists, and the selected recipient's copy as text.</summary>
    private static async Task<MergeAction?> ShowTextAsync(ITextScreenHost host, TextDocument document, MergeData? data, string? problem, int record, Action<string> insert)
    {
        var settings = document.MailMerge;
        var box = new TextDialog("Mail Merge", 76, 22);
        var source = settings == null ? "none: Choose a List" : settings.DataSource.Length > 0 ? Path.GetFileName(settings.DataSource) : "fields from Word, no list";
        box.Add(TextLabel.Literal(Shorten("Recipients: " + source, 70), 2, 1, bright: true));
        box.Add(TextLabel.Literal(Shorten(problem ?? Summary(data), 70), 2, 2));

        var fields = settings?.Fields.ToList() ?? new List<string>();
        box.Add(new TextLabel("_Fields:") { Column = 2, Row = 4 });
        var fieldList = box.Add(new TextList(fields) { Column = 2, Row = 5, Width = 22, Height = 10 });
        fieldList.Chosen += i => { if (i < fields.Count) insert(fields[i]); };

        var people = data?.Rows.Select((r, i) => $"{i + 1}. {string.Join(" ", r.Take(2))}").ToList() ?? new List<string>();
        box.Add(new TextLabel("Reci_pients:") { Column = 26, Row = 4 });
        var recipients = box.Add(new TextList(people, Math.Clamp(record, 0, Math.Max(0, people.Count - 1))) { Column = 26, Row = 5, Width = 22, Height = 10 });

        box.Add(TextLabel.Literal("Their copy:", 50, 4));
        var preview = Enumerable.Range(0, 10).Select(i => box.Add(TextLabel.Literal("", 50, 5 + i))).ToList();
        void Show(int i)
        {
            var copy = data != null && settings != null && i < data.Rows.Count ? MailMerge.Fill(document, settings, data.Record(i)) : document;
            var lines = copy.Paragraphs.SelectMany(p => TextDialog.Wrap(p.Text.Replace(TextDocument.LineBreak, ' '), 24).DefaultIfEmpty("")).ToList();
            for (var k = 0; k < preview.Count; k++) preview[k].Text = k < lines.Count ? lines[k] : "";
        }
        recipients.SelectionChanged += Show;
        Show(recipients.Selected);

        box.Add(new TextLabel("Name PDFs _by:") { Column = 2, Row = 16 });
        var nameBy = box.Add(new TextField("") { Column = 17, Row = 16, Width = 22 });
        box.Add(TextLabel.Literal("a field; empty: numbers", 41, 16));

        box.Focus(fields.Count > 0 ? fieldList : recipients);
        box.Buttons(("_Insert", "insert", false, false), ("Choose _List", "list", false, false), ("De_tach", "detach", false, false),
                    ("_Merge", "merge", false, false), ("P_DFs", "pdfs", false, false), ("Close", "close", true, true));
        box.OnButton = id =>
        {
            if (id == "insert") { if (fieldList.Selected < fields.Count) { insert(fields[fieldList.Selected]); Show(recipients.Selected); } return false; }
            if (id is "merge" or "pdfs") return data is { Rows.Count: > 0 };
            if (id == "detach") return settings != null;
            return true;
        };

        var result = await host.ShowTextDialogAsync(box);
        var at = recipients.Selected;
        var by = fields.FirstOrDefault(f => string.Equals(f, nameBy.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        return result switch
        {
            "list" => new MergeAction(MergeAction.Kinds.ChooseList, at),
            "detach" => new MergeAction(MergeAction.Kinds.Detach, at),
            "merge" => new MergeAction(MergeAction.Kinds.ToDocument, at),
            "pdfs" => new MergeAction(MergeAction.Kinds.ToPdfs, at, by),
            _ => null,
        };
    }

    private static string Shorten(string text, int width) => text.Length <= width ? text : text[..(width - 1)] + "…";
}

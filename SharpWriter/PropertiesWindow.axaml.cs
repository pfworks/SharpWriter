using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>
/// File ▸ Properties: the document's title, subject, author, keywords and
/// description, which go into its Word, RTF, PDF and LaTeX files; and when it
/// was made and last saved, and by whom, which saving keeps up to date.
/// </summary>
public partial class PropertiesWindow : DialogWindowBase
{
    private DocumentProperties _properties = DocumentProperties.Empty;

    public PropertiesWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The properties as edited, or null when cancelled.</summary>
    public static Task<DocumentProperties?> ShowAsync(Window owner, DocumentProperties current, string documentName)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, current, documentName);

        var dialog = new PropertiesWindow();
        dialog.Load(current, documentName);
        dialog.Opened += (_, _) => dialog.TitleBox.Focus();
        return dialog.ShowDialog<DocumentProperties?>(owner);
    }

    public void Load(DocumentProperties properties, string documentName)
    {
        _properties = properties;
        TitleText.Text = $"Properties of {documentName}";
        TitleBox.Text = properties.Title;
        SubjectBox.Text = properties.Subject;
        AuthorBox.Text = properties.Author;
        KeywordsBox.Text = properties.Keywords;
        DescriptionBox.Text = properties.Description;
        DatesText.Text = Dates(properties);
    }

    /// <summary>"Created …; last saved … by …", or that it has not been saved.</summary>
    public static string Dates(DocumentProperties p) => string.Join(" ", DateLines(p));

    /// <summary>The same as lines: when it was made, and when last saved and by whom.</summary>
    public static string[] DateLines(DocumentProperties p)
    {
        static string When(DateTime t) => t.ToString("d MMMM yyyy, HH:mm", CultureInfo.CurrentCulture);
        if (p.Created == null && p.Modified == null) return new[] { "Not saved yet: saving records when, and puts in", "your name as the author if there is none." };
        var lines = new System.Collections.Generic.List<string>();
        if (p.Created is { } c) lines.Add($"Created {When(c)}.");
        if (p.Modified is { } m) lines.Add($"Last saved {When(m)}{(p.LastModifiedBy.Length > 0 ? " by " + p.LastModifiedBy : "")}.");
        return lines.ToArray();
    }

    public DocumentProperties Chosen => _properties with
    {
        Title = (TitleBox.Text ?? "").Trim(),
        Subject = (SubjectBox.Text ?? "").Trim(),
        Author = (AuthorBox.Text ?? "").Trim(),
        Keywords = (KeywordsBox.Text ?? "").Trim(),
        Description = (DescriptionBox.Text ?? "").Replace("\r\n", "\n").Trim(),
    };

    private void OnOk(object? sender, RoutedEventArgs e) => Close(Chosen);

    private static async Task<DocumentProperties?> ShowTextAsync(ITextScreenHost host, DocumentProperties current, string documentName)
    {
        var box = new TextDialog("Properties", 66, 17);
        box.Add(TextLabel.Literal(documentName.Length > 60 ? documentName[..60] : documentName, 2, 1, bright: true));
        TextField Field(string label, string value, int row)
        {
            box.Add(new TextLabel(label) { Column = 2, Row = row });
            return box.Add(new TextField(value) { Column = 16, Row = row, Width = 46 });
        }
        var title = Field("_Title:", current.Title, 3);
        var subject = Field("_Subject:", current.Subject, 4);
        var author = Field("_Author:", current.Author, 5);
        var keywords = Field("_Keywords:", current.Keywords, 6);
        var description = Field("_Description:", current.Description.Replace('\n', ' '), 7);
        var lines = DateLines(current);
        for (var i = 0; i < lines.Length; i++) box.Add(TextLabel.Literal(lines[i].Length > 62 ? lines[i][..62] : lines[i], 2, 9 + i));
        box.Focus(title);
        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        return current with
        {
            Title = title.Text.Trim(), Subject = subject.Text.Trim(), Author = author.Text.Trim(),
            Keywords = keywords.Text.Trim(), Description = description.Text.Trim(),
        };
    }
}

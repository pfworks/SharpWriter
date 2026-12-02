using System;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Tools ▸ Envelopes and Labels (Phase 60): an envelope added before the
// document's text or printed alone; a sheet of labels as a new document or printed.
public partial class MainWindow
{
    /// <summary>The labels last made, offered again: their text and their sheet.</summary>
    private LabelOptions? _lastLabels;

    private void OnEnvelopes(object? sender, RoutedEventArgs e) => _ = EnvelopesAndLabelsAsync(labelsTab: false);

    private void OnLabels(object? sender, RoutedEventArgs e) => _ = EnvelopesAndLabelsAsync(labelsTab: true);

    /// <summary>
    /// The dialog, filled as Word fills it: the delivery address from the
    /// selection, else from the document's envelope; the return address as
    /// last given; the labels' text from the selection, else as last made.
    /// </summary>
    internal async Task EnvelopesAndLabelsAsync(bool labelsTab)
    {
        var document = Editor.Document;
        var selected = Editor.SelectedText.Replace(TextDocument.LineBreak, '\n').Replace("\r\n", "\n").Trim();
        var existing = Envelopes.Read(document.Paragraphs);
        var envelope = (existing ?? new EnvelopeOptions()) with
        {
            Return = existing?.Return is { Length: > 0 } kept ? kept : _prefs.ReturnAddress,
            OmitReturn = existing?.OmitReturn ?? _prefs.OmitReturnAddress,
            Size = existing?.Size ?? EnvelopeSize.Named(_prefs.EnvelopeSize) ?? EnvelopeSize.Size10,
        };
        if (selected.Length > 0) envelope = envelope with { Delivery = selected };
        var labels = (_lastLabels ?? new LabelOptions { Product = LabelProduct.Numbered(_prefs.LabelProduct) ?? LabelProduct.Default }) with
        {
            Text = selected.Length > 0 ? selected : _lastLabels?.Text ?? "",
        };

        var choice = await EnvelopesWindow.ShowAsync(this, envelope, labels, labelsTab, existing != null);
        if (choice == null) { Editor.Focus(); return; }

        // Remembered for next time, as Word keeps the return address.
        if (!choice.Envelope.OmitReturn && choice.Envelope.Return.Trim().Length > 0) _prefs.ReturnAddress = choice.Envelope.Return.Trim();
        _prefs.OmitReturnAddress = choice.Envelope.OmitReturn;
        if (choice.Envelope.Size.Name != EnvelopeSize.Custom) _prefs.EnvelopeSize = choice.Envelope.Size.Name;
        if (choice.Labels.Product.Number.Length > 0) _prefs.LabelProduct = choice.Labels.Product.Number;
        _lastLabels = choice.Labels;
        SavePreferences();

        switch (choice.Action)
        {
            case EnvelopeAction.AddEnvelope:
                AddEnvelope(choice.Envelope, existing != null);
                break;
            case EnvelopeAction.PrintEnvelope:
                await PrintAloneAsync(Envelopes.Document(choice.Envelope, document.Styles), "the envelope");
                break;
            case EnvelopeAction.NewLabels:
                NewLabelsDocument(choice.Labels);
                break;
            case EnvelopeAction.PrintLabels:
                await PrintAloneAsync(Labels.Document(choice.Labels, StyleSheet.CreateDefault(document.Styles.Get(StyleSheet.NormalStyle).Character)),
                                      choice.Labels.Single ? "the label" : "the labels");
                break;
        }
        Editor.Focus();
    }

    /// <summary>
    /// Add to Document, or Change Document: the envelope as the document's
    /// first section, with the envelope styles, in one undo step.
    /// </summary>
    private void AddEnvelope(EnvelopeOptions options, bool replacing)
    {
        var document = Editor.Document;
        var sheet = Envelopes.WithStyles(document.Styles);
        var paragraphs = Envelopes.AddTo(document.Paragraphs, options, sheet);
        Editor.RestyleDocument(paragraphs, new DocumentState(sheet, document.Adventure, document.Comments, document.FinalSection));
        Editor.SetSelection(0, 0);
        SetStatus(replacing ? "The envelope changed: it is the document's first page"
                            : $"Envelope added: a {options.Size.Name} page before the document, numbered 0 so the text still starts at 1");
    }

    /// <summary>New Document: the sheet of labels in a new tab, to change or print.</summary>
    private void NewLabelsDocument(LabelOptions options)
    {
        var labels = Labels.Document(options, StyleSheet.CreateDefault(Editor.Document.Styles.Get(StyleSheet.NormalStyle).Character));
        var tab = new DocumentTab();
        AddTab(tab, copyViewFrom: _tab);
        SwitchTo(tab);
        LoadDocument(labels, null);
        var product = options.Product;
        SetStatus(options.Single
            ? $"A sheet of {product.Display} with one label, row {options.Row}, column {options.Column}"
            : $"A sheet of {product.PerSheet} {product.Display}: each label a table cell");
    }

    /// <summary>Print: a document that is not the one open, printed through the Print dialog.</summary>
    private async Task PrintAloneAsync(TextDocument document, string what)
    {
        if (!OperatingSystem.IsWindows())
        {
            SetStatus($"Printing {what} needs Windows: use New Document or Add to Document, then File ▸ Export as PDF");
            return;
        }
        var source = new DocumentEditor { Document = document };
        var job = await PrintDialogWindow.ShowAsync(this, source.PrepareForPrint(96));
        if (job == null) return;
        try
        {
            SetStatus($"Printing {what}...");
            var pages = PrintDocument(document, job);
            SetStatus($"Sent {what} ({pages} page{(pages == 1 ? "" : "s")}) to {job.PrinterName}");
        }
        catch (Exception ex)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer", $"Could not print {what}.", ex.Message);
            SetStatus("Print failed");
        }
    }

    /// <summary>How a document is printed: the printer, or for checks a stand-in.</summary>
    public Func<TextDocument, PrintJob, int> PrintDocument { get; set; } = (document, job) =>
        OperatingSystem.IsWindows() ? DocumentPrinter.Print(document, job) : 0;
}

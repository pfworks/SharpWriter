using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>What the Envelopes and Labels dialog was asked to do.</summary>
public enum EnvelopeAction
{
    AddEnvelope,
    PrintEnvelope,
    NewLabels,
    PrintLabels,
}

/// <summary>The dialog's answer: what to do, with the envelope and the labels as they were left.</summary>
public sealed record EnvelopeChoice(EnvelopeAction Action, EnvelopeOptions Envelope, LabelOptions Labels);

/// <summary>
/// Tools ▸ Envelopes and Labels (Phase 60), as Word's dialog: the Envelopes
/// tab — delivery and return addresses, Omit, the size, where each address
/// goes (Auto, or from the envelope's left and top) — with Print and Add to
/// Document (Change Document when the document has an envelope); the Labels
/// tab — the address, Use return address, the label and its details, a full
/// page or a single label at a row and column — with Print and New Document.
/// </summary>
public partial class EnvelopesWindow : DialogWindowBase
{
    private bool _filling;
    private string _returnAddress = "";
    private bool _hasEnvelope;

    public EnvelopesWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<EnvelopeChoice?> ShowAsync(Window owner, EnvelopeOptions envelope, LabelOptions labels, bool labelsTab, bool hasEnvelope)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host) return ShowTextAsync(host, envelope, labels, labelsTab, hasEnvelope);
        var dialog = new EnvelopesWindow();
        dialog.Fill(envelope, labels, hasEnvelope);
        dialog.Tabs.SelectedIndex = labelsTab ? 1 : 0;
        dialog.FollowTab();
        return dialog.ShowDialog<EnvelopeChoice?>(owner);
    }

    // ========================================
    // FILLING AND READING
    // ========================================

    private void Fill(EnvelopeOptions envelope, LabelOptions labels, bool hasEnvelope)
    {
        _filling = true;
        _hasEnvelope = hasEnvelope;
        _returnAddress = envelope.Return;
        DeliveryBox.Text = envelope.Delivery.Replace("\n", Environment.NewLine);
        ReturnBox.Text = envelope.Return.Replace("\n", Environment.NewLine);
        OmitBox.IsChecked = envelope.OmitReturn;
        ReturnBox.IsEnabled = !envelope.OmitReturn;

        var sizes = EnvelopeSize.Standard.Select(s => s.Display).Append("Custom size").ToList();
        SizeBox.ItemsSource = sizes;
        var at = EnvelopeSize.Standard.ToList().FindIndex(s => s.Name == envelope.Size.Name);
        SizeBox.SelectedIndex = at >= 0 ? at : sizes.Count - 1;
        CustomWidthBox.Text = Measurement.Inches(envelope.Size.Long);
        CustomHeightBox.Text = Measurement.Inches(envelope.Size.Short);
        CustomPanel.IsVisible = at < 0;
        static string Place(double? points) => points is { } p ? Measurement.Inches(p) : "Auto";
        DeliveryLeftBox.Text = Place(envelope.DeliveryFromLeft);
        DeliveryTopBox.Text = Place(envelope.DeliveryFromTop);
        ReturnLeftBox.Text = Place(envelope.ReturnFromLeft);
        ReturnTopBox.Text = Place(envelope.ReturnFromTop);

        LabelTextBox.Text = labels.Text.Replace("\n", Environment.NewLine);
        ProductBox.ItemsSource = LabelProduct.Products.Select(p => p.Display).Append("Custom label").ToList();
        var product = LabelProduct.Products.ToList().FindIndex(p => p == labels.Product);
        ProductBox.SelectedIndex = product >= 0 ? product : LabelProduct.Products.Count;
        PaperBox.ItemsSource = new[] { "Letter (8.5 x 11 in)", "A4 (210 x 297 mm)", "Legal (8.5 x 14 in)", "A5 (148 x 210 mm)" };
        ShowDetails(labels.Product);
        (labels.Single ? SingleOption : FullOption).IsChecked = true;
        RowBox.Value = labels.Row;
        ColumnBox.Value = labels.Column;
        RowBox.IsEnabled = ColumnBox.IsEnabled = labels.Single;
        _filling = false;
        ShowInformation();
    }

    private static readonly PaperSize[] Papers = { PaperSize.Letter, PaperSize.A4, PaperSize.Legal, PaperSize.A5 };

    private void ShowDetails(LabelProduct product)
    {
        var was = _filling;
        _filling = true;
        TopBox.Text = Measurement.Inches(product.TopMargin);
        SideBox.Text = Measurement.Inches(product.SideMargin);
        HeightBox.Text = Measurement.Inches(product.Height);
        WidthBox.Text = Measurement.Inches(product.Width);
        VPitchBox.Text = Measurement.Inches(product.VerticalPitch);
        HPitchBox.Text = Measurement.Inches(product.HorizontalPitch);
        DownBox.Text = product.Down.ToString(CultureInfo.CurrentCulture);
        AcrossBox.Text = product.Across.ToString(CultureInfo.CurrentCulture);
        var paper = Array.FindIndex(Papers, p => p.Name == product.Paper.Name);
        PaperBox.SelectedIndex = paper >= 0 ? paper : 0;
        _filling = was;
    }

    /// <summary>The label as the details give it: the product chosen, or a custom one where they differ from it.</summary>
    internal LabelProduct? ChosenProduct()
    {
        var index = ProductBox.SelectedIndex;
        var basis = index >= 0 && index < LabelProduct.Products.Count ? LabelProduct.Products[index] : LabelProduct.Default with { Vendor = "Custom", Number = "", Kind = "Custom label" };
        double? Length(TextBox box) => Measurement.Parse(box.Text);
        int? Count(TextBox box) => int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var n) ? n : null;
        if (Length(TopBox) is not { } top || Length(SideBox) is not { } side || Length(HeightBox) is not { } height || Length(WidthBox) is not { } width ||
            Length(VPitchBox) is not { } vPitch || Length(HPitchBox) is not { } hPitch || Count(DownBox) is not { } down || Count(AcrossBox) is not { } across)
            return null;
        var detailed = basis with
        {
            TopMargin = top, SideMargin = side, Height = height, Width = width, VerticalPitch = vPitch, HorizontalPitch = hPitch,
            Down = down, Across = across, Paper = Papers[Math.Clamp(PaperBox.SelectedIndex, 0, Papers.Length - 1)],
        };
        // The details as shown are rounded: a product left as it was is the product.
        bool Near(double a, double b) => Math.Abs(a - b) < 0.37;   // under the .01 inch the boxes show
        var same = Near(detailed.TopMargin, basis.TopMargin) && Near(detailed.SideMargin, basis.SideMargin) && Near(detailed.Height, basis.Height) &&
                   Near(detailed.Width, basis.Width) && Near(detailed.VerticalPitch, basis.VerticalPitch) && Near(detailed.HorizontalPitch, basis.HorizontalPitch) &&
                   detailed.Down == basis.Down && detailed.Across == basis.Across && detailed.Paper == basis.Paper;
        if (same) return basis;
        return detailed with { Vendor = "Custom", Number = "", Kind = "Custom label" };
    }

    /// <summary>The envelope as the tab gives it, or why it cannot be.</summary>
    internal (EnvelopeOptions? Options, string? Problem) ChosenEnvelope()
    {
        EnvelopeSize size;
        if (SizeBox.SelectedIndex >= 0 && SizeBox.SelectedIndex < EnvelopeSize.Standard.Count) size = EnvelopeSize.Standard[SizeBox.SelectedIndex];
        else if (Measurement.Parse(CustomWidthBox.Text) is { } w && Measurement.Parse(CustomHeightBox.Text) is { } h && w > 0 && h > 0) size = EnvelopeSize.CustomOf(w, h);
        else return (null, "Give the custom size's width and height, in inches.");

        (double? Value, bool Ok) Place(TextBox box)
        {
            var text = box.Text?.Trim() ?? "";
            if (text.Length == 0 || text.Equals("Auto", StringComparison.OrdinalIgnoreCase)) return (null, true);
            return Measurement.Parse(text) is { } points && points >= 0 && points < size.Long ? (points, true) : (null, false);
        }
        var (dl, a) = Place(DeliveryLeftBox);
        var (dt, b) = Place(DeliveryTopBox);
        var (rl, c) = Place(ReturnLeftBox);
        var (rt, d) = Place(ReturnTopBox);
        if (!(a && b && c && d)) return (null, "A place is Auto or a distance on the envelope, in inches.");
        return (new EnvelopeOptions
        {
            Delivery = Text(DeliveryBox),
            Return = Text(ReturnBox),
            OmitReturn = OmitBox.IsChecked == true,
            Size = size,
            DeliveryFromLeft = dl,
            DeliveryFromTop = dt,
            ReturnFromLeft = rl,
            ReturnFromTop = rt,
        }, null);
    }

    private static string Text(TextBox box) => (box.Text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

    internal LabelOptions ChosenLabels(LabelProduct product) => new()
    {
        Text = Text(LabelTextBox),
        Product = product,
        Single = SingleOption.IsChecked == true,
        Row = (int)(RowBox.Value ?? 1),
        Column = (int)(ColumnBox.Value ?? 1),
    };

    // ========================================
    // FOLLOWING THE CHOICES
    // ========================================

    private bool OnLabels => Tabs.SelectedIndex == 1;

    private void OnTabChanged(object? sender, SelectionChangedEventArgs e) => FollowTab();

    /// <summary>The buttons the tab has: Add to Document (or Change Document) for an envelope, New Document for labels.</summary>
    private void FollowTab()
    {
        if (AddButton == null || Tabs == null) return;
        AddButton.Content = OnLabels ? "_New Document" : _hasEnvelope ? "_Change Document" : "_Add to Document";
        EnvelopeNote.Text = _hasEnvelope ? "The document has an envelope: Change Document puts this one in its place." : "";
    }

    private void OnOmitChanged(object? sender, RoutedEventArgs e)
    {
        if (ReturnBox != null) ReturnBox.IsEnabled = OmitBox.IsChecked != true;
    }

    private void OnSizeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (CustomPanel != null) CustomPanel.IsVisible = SizeBox.SelectedIndex >= EnvelopeSize.Standard.Count;
    }

    private void OnUseReturnChanged(object? sender, RoutedEventArgs e)
    {
        if (_filling || LabelTextBox == null) return;
        if (UseReturnBox.IsChecked == true) LabelTextBox.Text = Text(ReturnBox).Replace("\n", Environment.NewLine);
    }

    private void OnProductChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_filling || ProductBox == null) return;
        if (ProductBox.SelectedIndex >= 0 && ProductBox.SelectedIndex < LabelProduct.Products.Count)
            ShowDetails(LabelProduct.Products[ProductBox.SelectedIndex]);
        ShowInformation();
    }

    private void OnPaperChanged(object? sender, SelectionChangedEventArgs e) => DetailChanged();

    private void OnDetailChanged(object? sender, TextChangedEventArgs e) => DetailChanged();

    private void DetailChanged()
    {
        if (_filling || ProductBox == null) return;
        // Changed details make a custom label, as Word's New Label does.
        if (ChosenProduct() is { Vendor: "Custom" } && ProductBox.SelectedIndex != LabelProduct.Products.Count)
        {
            _filling = true;
            ProductBox.SelectedIndex = LabelProduct.Products.Count;
            _filling = false;
        }
        ShowInformation();
    }

    private void OnSingleChanged(object? sender, RoutedEventArgs e)
    {
        if (RowBox != null) RowBox.IsEnabled = ColumnBox.IsEnabled = SingleOption.IsChecked == true;
    }

    private void ShowInformation()
    {
        if (LabelNote == null) return;
        var product = ChosenProduct();
        LabelNote.Text = product == null ? "Each detail is a distance in inches, or a number." :
            product.Problem() ?? product.Information.Replace('\n', ' ').Replace("Type: ", "").Replace("Height: ", "height ").Replace("Width: ", "width ").Replace("Page size: ", "page ");
    }

    // ========================================
    // THE BUTTONS
    // ========================================

    private void OnAdd(object? sender, RoutedEventArgs e) => Finish(print: false);

    private void OnPrint(object? sender, RoutedEventArgs e) => Finish(print: true);

    private void Finish(bool print)
    {
        var (envelope, problem) = ChosenEnvelope();
        var product = ChosenProduct();
        if (OnLabels)
        {
            var labelProblem = product == null ? "Each detail is a distance in inches, or a number." : product.Problem();
            if (labelProblem == null && SingleOption.IsChecked == true && ((RowBox.Value ?? 1) > product!.Down || (ColumnBox.Value ?? 1) > product.Across))
                labelProblem = $"This sheet has {product.Down} rows and {product.Across} columns.";
            if (labelProblem != null) { LabelNote.Text = labelProblem; return; }
            Close(new EnvelopeChoice(print ? EnvelopeAction.PrintLabels : EnvelopeAction.NewLabels,
                                     envelope ?? new EnvelopeOptions { Return = _returnAddress }, ChosenLabels(product!)));
            return;
        }
        if (envelope == null) { EnvelopeNote.Text = problem; return; }
        Close(new EnvelopeChoice(print ? EnvelopeAction.PrintEnvelope : EnvelopeAction.AddEnvelope, envelope,
                                 ChosenLabels(product ?? LabelProduct.Default)));
    }

    // ========================================
    // ON THE TEXT SCREEN
    // ========================================

    /// <summary>An address's lines, each in a field of its own: there are no boxes of several lines on the text screen.</summary>
    private static List<TextField> AddressFields(TextDialog box, string address, int row, int lines)
    {
        var shown = Envelopes.Lines(address);
        var fields = new List<TextField>();
        for (var i = 0; i < lines; i++)
            fields.Add(box.Add(new TextField(i < shown.Count ? shown[i] : "") { Column = 4, Row = row + i, Width = 44 }));
        return fields;
    }

    private static string Joined(IEnumerable<TextField> fields) => string.Join("\n", fields.Select(f => f.Text));

    private static async Task<EnvelopeChoice?> ShowTextAsync(ITextScreenHost host, EnvelopeOptions envelope, LabelOptions labels, bool labelsTab, bool hasEnvelope)
    {
        if (!labelsTab)
        {
            var box = new TextDialog("Envelopes", 56, 21);
            box.Add(new TextLabel("_Delivery address:") { Column = 2, Row = 1 });
            var delivery = AddressFields(box, envelope.Delivery, 2, 4);
            box.Add(new TextLabel("_Return address:") { Column = 2, Row = 7 });
            var omit = box.Add(new TextCheck("_Omit", envelope.OmitReturn) { Column = 40, Row = 7 });
            var back = AddressFields(box, envelope.Return, 8, 3);
            box.Add(new TextLabel("Envelope _size:") { Column = 2, Row = 12 });
            var at = EnvelopeSize.Standard.ToList().FindIndex(s => s.Name == envelope.Size.Name);
            var sizes = box.Add(new TextList(EnvelopeSize.Standard.Select(s => s.Display).ToList(), Math.Max(0, at)) { Column = 4, Row = 13, Width = 44, Height = 4 });
            box.Buttons((hasEnvelope ? "Change Document" : "Add to Document", "add", true, false), ("Print...", "print", false, false), ("Cancel", "cancel", false, true));
            var pressed = await host.ShowTextDialogAsync(box);
            if (pressed is not ("add" or "print")) return null;
            var chosen = envelope with
            {
                Delivery = Joined(delivery),
                Return = Joined(back),
                OmitReturn = omit.IsChecked,
                Size = EnvelopeSize.Standard[Math.Clamp(sizes.Selected, 0, EnvelopeSize.Standard.Count - 1)],
            };
            return new EnvelopeChoice(pressed == "add" ? EnvelopeAction.AddEnvelope : EnvelopeAction.PrintEnvelope, chosen, labels);
        }

        var sheet = new TextDialog("Labels", 56, 21);
        sheet.Add(new TextLabel("A_ddress:") { Column = 2, Row = 1 });
        var text = AddressFields(sheet, labels.Text, 2, 4);
        sheet.Add(new TextLabel("La_bel:") { Column = 2, Row = 7 });
        var product = LabelProduct.Products.ToList().IndexOf(labels.Product);
        var products = sheet.Add(new TextList(LabelProduct.Products.Select(p => p.Display).ToList(), Math.Max(0, product)) { Column = 4, Row = 8, Width = 44, Height = 5 });
        var single = sheet.Add(new TextRadioGroup(new[] { "_Full page of the same label", "_Single label" }, labels.Single ? 1 : 0) { Column = 2, Row = 14, Across = true });
        sheet.Add(new TextLabel("Ro_w:") { Column = 4, Row = 16 });
        var row = sheet.Add(new TextField(labels.Row.ToString(CultureInfo.InvariantCulture)) { Column = 10, Row = 16, Width = 4 });
        sheet.Add(new TextLabel("Co_lumn:") { Column = 18, Row = 16 });
        var column = sheet.Add(new TextField(labels.Column.ToString(CultureInfo.InvariantCulture)) { Column = 27, Row = 16, Width = 4 });
        sheet.Buttons(("New Document", "new", true, false), ("Print...", "print", false, false), ("Cancel", "cancel", false, true));
        var answer = await host.ShowTextDialogAsync(sheet);
        if (answer is not ("new" or "print")) return null;
        var chosenProduct = LabelProduct.Products[Math.Clamp(products.Selected, 0, LabelProduct.Products.Count - 1)];
        var chosenLabels = labels with
        {
            Text = Joined(text),
            Product = chosenProduct,
            Single = single.Selected == 1,
            Row = Math.Clamp(int.TryParse(row.Text, out var r) ? r : 1, 1, chosenProduct.Down),
            Column = Math.Clamp(int.TryParse(column.Text, out var c) ? c : 1, 1, chosenProduct.Across),
        };
        return new EnvelopeChoice(answer == "new" ? EnvelopeAction.NewLabels : EnvelopeAction.PrintLabels, envelope, chosenLabels);
    }
}

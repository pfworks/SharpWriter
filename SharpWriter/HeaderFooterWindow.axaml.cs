using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using SharpWriter.TextMode;
using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>
/// What the Header and Footer dialog collected: one section's header and
/// footer, whether each is instead the previous section's, and the number
/// its pages start from (null to carry on from the previous section).
/// </summary>
public sealed record HeaderFooterResult(
    PageFurniture Header, PageFurniture Footer, bool HeaderLinked = false, bool FooterLinked = false,
    int? PageNumberStart = null, PageNumberFormat PageNumberFormat = PageNumberFormat.Decimal)
{
    /// <summary>Different first page and its header and footer; different odd and even pages and the even ones' (Phase 47).</summary>
    public bool DifferentFirst { get; init; }
    public PageFurniture FirstHeader { get; init; } = PageFurniture.Empty;
    public PageFurniture FirstFooter { get; init; } = PageFurniture.Empty;
    public bool OddEven { get; init; }
    public PageFurniture EvenHeader { get; init; } = PageFurniture.Empty;
    public PageFurniture EvenFooter { get; init; } = PageFurniture.Empty;
}

public partial class HeaderFooterWindow : DialogWindowBase
{
    /// <summary>The slot a field button will insert into.</summary>
    private TextBox? _target;

    public HeaderFooterWindow()
    {
        InitializeComponent();
        BuildFieldButtons();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<HeaderFooterResult?> ShowAsync(
        Window owner, PageFurniture header, PageFurniture footer) =>
        ShowAsync(owner, new SectionRegion(0, 0, 0, SectionFormat.Default with { Header = header, Footer = footer },
                                           header, footer, SectionStart.NextPage), 1);

    /// <summary>
    /// One section's header and footer. The slots open with what the section
    /// actually shows, so unticking "same as previous" starts from a copy of it.
    /// </summary>
    public static Task<HeaderFooterResult?> ShowAsync(Window owner, SectionRegion section, int sectionCount)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, section, sectionCount);

        var dialog = new HeaderFooterWindow();
        dialog.Load(section, sectionCount);
        return dialog.ShowDialog<HeaderFooterResult?>(owner);
    }

    private static string TitleFor(SectionRegion section, int sectionCount) =>
        sectionCount > 1 ? $"Header and Footer: Section {section.Index + 1} of {sectionCount}" : "Header and Footer";

    /// <summary>
    /// Header and Footer on the text screen: the six slots as fields, the
    /// fields listed to type in, the first-page switch, and from the second
    /// section on, whether each is the previous section's.
    /// </summary>
    private static async Task<HeaderFooterResult?> ShowTextAsync(
        ITextScreenHost host, SectionRegion section, int sectionCount)
    {
        var header = section.Header;
        var footer = section.Footer;
        var box = new TextDialog(TitleFor(section, sectionCount), 74, 21);

        box.Add(TextLabel.Literal("Left", 11, 1, bright: true));
        box.Add(TextLabel.Literal("Centre", 32, 1, bright: true));
        box.Add(TextLabel.Literal("Right", 53, 1, bright: true));

        TextField Slot(string text, int column, int row) =>
            box.Add(new TextField(text) { Column = column, Row = row, Width = 19 });

        box.Add(new TextLabel("_Header") { Column = 2, Row = 2 });
        var headerLeft = Slot(header.Left, 11, 2);
        var headerCenter = Slot(header.Center, 32, 2);
        var headerRight = Slot(header.Right, 53, 2);

        box.Add(new TextLabel("_Footer") { Column = 2, Row = 4 });
        var footerLeft = Slot(footer.Left, 11, 4);
        var footerCenter = Slot(footer.Center, 32, 4);
        var footerRight = Slot(footer.Right, 53, 4);

        // From the second section on, each part can be the previous section's.
        TextCheck? headerLinked = null, footerLinked = null;
        if (section.Index > 0)
        {
            headerLinked = box.Add(new TextCheck("_Same as previous section", section.Format.HeaderLinked) { Column = 11, Row = 3 });
            footerLinked = box.Add(new TextCheck("Same as pre_vious section", section.Format.FooterLinked) { Column = 11, Row = 5 });
        }

        // Different first page and odd and even pages, each with its own header and footer below.
        var differentFirst = box.Add(new TextCheck("Different f_irst page", section.HeaderFirstDiffers || section.FooterFirstDiffers) { Column = 2, Row = 6 });
        var oddEven = box.Add(new TextCheck("Different _odd and even", section.Format.OddEven) { Column = 32, Row = 6 });
        box.Add(TextLabel.Literal("First:", 2, 13));
        var firstHeaderLeft = Slot(section.FirstHeader.Left, 11, 13);
        var firstHeaderCenter = Slot(section.FirstHeader.Center, 32, 13);
        var firstHeaderRight = Slot(section.FirstHeader.Right, 53, 13);
        var firstFooterLeft = Slot(section.FirstFooter.Left, 11, 14);
        var firstFooterCenter = Slot(section.FirstFooter.Center, 32, 14);
        var firstFooterRight = Slot(section.FirstFooter.Right, 53, 14);
        box.Add(TextLabel.Literal("Even:", 2, 16));
        var evenHeaderLeft = Slot(section.EvenHeader.Left, 11, 16);
        var evenHeaderCenter = Slot(section.EvenHeader.Center, 32, 16);
        var evenHeaderRight = Slot(section.EvenHeader.Right, 53, 16);
        var evenFooterLeft = Slot(section.EvenFooter.Left, 11, 17);
        var evenFooterCenter = Slot(section.EvenFooter.Center, 32, 17);
        var evenFooterRight = Slot(section.EvenFooter.Right, 53, 17);

        // Page numbering: carry on, or start again at a number.
        var start = section.Format.PageNumberStart;
        box.Add(TextLabel.Literal("Page numbers:", 2, 8));
        var continueLabel = ContinueLabel(section, brief: true);
        var numbering = box.Add(new TextRadioGroup(new[] { continueLabel, "Start _at:" }, start == null ? 0 : 1)
            { Column = 17, Row = 8, Across = true });
        var startColumn = 17 + continueLabel.Replace("_", "").Length + 6 + "Start at:".Length + 5;
        var startNumber = box.Add(new TextField((start ?? 1).ToString(CultureInfo.CurrentCulture))
            { Column = startColumn, Row = 8, Width = 6 });

        // How they are written, the five forms in a row.
        box.Add(TextLabel.Literal("Written:", 2, 9));
        var format = box.Add(new TextRadioGroup(new[] { "1,2,3", "i,ii,iii", "I,II,III", "a,b,c", "A,B,C" },
            (int)section.Format.PageNumberFormat) { Column = 11, Row = 9, Across = true });

        box.Add(TextLabel.Literal("Fields:  " + string.Join("  ", PageFields.All.Select(f => f.Token)), 2, 10));
        box.Add(TextLabel.Literal("Type a field into any slot; it is filled in on each page.", 2, 11));

        box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));
        box.Focus(headerCenter);

        if (await host.ShowTextDialogAsync(box) != "ok") return null;

        return new HeaderFooterResult(
            header with { Left = headerLeft.Text, Center = headerCenter.Text, Right = headerRight.Text, ShowOnFirstPage = true },
            footer with { Left = footerLeft.Text, Center = footerCenter.Text, Right = footerRight.Text, ShowOnFirstPage = true },
            headerLinked?.IsChecked == true,
            footerLinked?.IsChecked == true,
            numbering.Selected == 1 ? ParseStart(startNumber.Text, start) : null,
            (PageNumberFormat)format.Selected)
        {
            DifferentFirst = differentFirst.IsChecked,
            FirstHeader = header with { Left = firstHeaderLeft.Text, Center = firstHeaderCenter.Text, Right = firstHeaderRight.Text, ShowOnFirstPage = true },
            FirstFooter = footer with { Left = firstFooterLeft.Text, Center = firstFooterCenter.Text, Right = firstFooterRight.Text, ShowOnFirstPage = true },
            OddEven = oddEven.IsChecked,
            EvenHeader = header with { Left = evenHeaderLeft.Text, Center = evenHeaderCenter.Text, Right = evenHeaderRight.Text, ShowOnFirstPage = true },
            EvenFooter = footer with { Left = evenFooterLeft.Text, Center = evenFooterCenter.Text, Right = evenFooterRight.Text, ShowOnFirstPage = true },
        };
    }

    /// <summary>
    /// The first choice under Page numbers. The first section has nothing to
    /// continue from, so its pages simply count from 1.
    /// </summary>
    private static string ContinueLabel(SectionRegion section, bool brief) =>
        section.Index == 0 ? "Begi_n at 1" : brief ? "Co_ntinue" : "Co_ntinue from previous section";

    /// <summary>A typed start number, held to Word's range; the old one if it is not a number.</summary>
    private static int ParseStart(string? text, int? previous) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var n)
            ? Math.Clamp(n, 0, SectionFormat.MaximumPageNumberStart)
            : previous ?? 1;

    private void Load(SectionRegion section, int sectionCount)
    {
        var header = section.Header;
        var footer = section.Footer;

        TitleText.Text = TitleFor(section, sectionCount);
        Title = TitleText.Text;

        var linkable = section.Index > 0;
        HeaderLinkedBox.IsVisible = linkable;
        FooterLinkedBox.IsVisible = linkable;
        HeaderLinkedBox.IsChecked = linkable && section.Format.HeaderLinked;
        FooterLinkedBox.IsChecked = linkable && section.Format.FooterLinked;
        OnLinkChanged(null, new RoutedEventArgs());

        HeaderLeft.Text = header.Left;
        HeaderCenter.Text = header.Center;
        HeaderRight.Text = header.Right;

        FooterLeft.Text = footer.Left;
        FooterCenter.Text = footer.Center;
        FooterRight.Text = footer.Right;

        // Each kind's header and footer, the slots showing the one chosen in Pages (Phase 47).
        _kinds[Every] = (header with { ShowOnFirstPage = true }, footer with { ShowOnFirstPage = true });
        _kinds[Even] = (section.EvenHeader, section.EvenFooter);
        _kinds[First] = (section.FirstHeader, section.FirstFooter);
        _loading = true;
        DifferentFirstBox.IsChecked = section.HeaderFirstDiffers || section.FooterFirstDiffers;
        OddEvenBox.IsChecked = section.Format.OddEven;
        _loading = false;
        OnPagesChanged(null, new RoutedEventArgs());

        ContinueNumberingBox.Content = ContinueLabel(section, brief: false);
        var start = section.Format.PageNumberStart;
        RestartNumberingBox.IsChecked = start != null;
        ContinueNumberingBox.IsChecked = start == null;
        StartNumberBox.Value = start ?? 1;
        NumberFormatBox.SelectedIndex = (int)section.Format.PageNumberFormat;
        OnNumberingChanged(null, new RoutedEventArgs());

        _header = header;
        _footer = footer;

        Opened += (_, _) =>
        {
            FocusSlot(HeaderCenter);
            HeaderCenter.Focus();
        };
    }

    private PageFurniture _header = PageFurniture.Empty;
    private PageFurniture _footer = PageFurniture.Empty;

    /// <summary>
    /// Field buttons insert into the last slot that had focus, so the user
    /// clicks where they want it and then picks the field.
    /// </summary>
    private void BuildFieldButtons()
    {
        foreach (var (token, label) in PageFields.All)
        {
            var button = new Button
            {
                Content = label,
                Margin = new Avalonia.Thickness(0, 0, 4, 4),
                MinWidth = 0,
            };

            var captured = token;
            button.Click += (_, _) => InsertField(captured);
            FieldButtons.Children.Add(button);
        }
    }

    private void OnSlotFocused(object? sender, GotFocusEventArgs e)
    {
        if (sender is TextBox box) FocusSlot(box);
    }

    private void FocusSlot(TextBox box)
    {
        _target = box;
        FieldTargetText.Text = $"Insert a field into: {NameOf(box)}";
    }

    private string NameOf(TextBox box)
    {
        if (ReferenceEquals(box, HeaderLeft)) return "header, left";
        if (ReferenceEquals(box, HeaderCenter)) return "header, centre";
        if (ReferenceEquals(box, HeaderRight)) return "header, right";
        if (ReferenceEquals(box, FooterLeft)) return "footer, left";
        if (ReferenceEquals(box, FooterCenter)) return "footer, centre";
        if (ReferenceEquals(box, FooterRight)) return "footer, right";
        return "a slot";
    }

    private void InsertField(string token)
    {
        var box = _target ?? HeaderCenter;

        var text = box.Text ?? "";
        var caret = System.Math.Clamp(box.CaretIndex, 0, text.Length);

        box.Text = text.Insert(caret, token);
        box.CaretIndex = caret + token.Length;
        box.Focus();
    }

    private void OnClearAll(object? sender, RoutedEventArgs e)
    {
        foreach (var box in new[]
                 {
                     HeaderLeft, HeaderCenter, HeaderRight,
                     FooterLeft, FooterCenter, FooterRight,
                 })
        {
            box.Text = "";
        }
    }

    /// <summary>A part that is the previous section's is not edited here.</summary>
    private void OnLinkChanged(object? sender, RoutedEventArgs e)
    {
        HeaderSlots.IsEnabled = HeaderLinkedBox.IsChecked != true;
        FooterSlots.IsEnabled = FooterLinkedBox.IsChecked != true;
    }

    private void OnNumberingChanged(object? sender, RoutedEventArgs e) =>
        StartNumberBox.IsEnabled = RestartNumberingBox.IsChecked == true;

    private const int Every = 0, Even = 1, First = 2;

    /// <summary>Each kind's header and footer as edited so far: every (or odd) page's, even pages', the first page's.</summary>
    private readonly Dictionary<int, (PageFurniture Header, PageFurniture Footer)> _kinds = new()
    {
        [Every] = (PageFurniture.Empty, PageFurniture.Empty), [Even] = (PageFurniture.Empty, PageFurniture.Empty), [First] = (PageFurniture.Empty, PageFurniture.Empty),
    };

    /// <summary>The kind the slots show, and the kinds the Pages box offers, in its order.</summary>
    private int _kind = Every;
    private List<int> _offered = new() { Every };
    private bool _loading;

    /// <summary>The slots into the kind they show.</summary>
    private void KeepSlots()
    {
        var (header, footer) = _kinds[_kind];
        _kinds[_kind] = (header with { Left = HeaderLeft.Text ?? "", Center = HeaderCenter.Text ?? "", Right = HeaderRight.Text ?? "", ShowOnFirstPage = true },
                         footer with { Left = FooterLeft.Text ?? "", Center = FooterCenter.Text ?? "", Right = FooterRight.Text ?? "", ShowOnFirstPage = true });
    }

    /// <summary>A kind into the slots.</summary>
    private void ShowKind(int kind)
    {
        _kind = kind;
        var (header, footer) = _kinds[kind];
        (HeaderLeft.Text, HeaderCenter.Text, HeaderRight.Text) = (header.Left, header.Center, header.Right);
        (FooterLeft.Text, FooterCenter.Text, FooterRight.Text) = (footer.Left, footer.Center, footer.Right);
    }

    /// <summary>The switches: the Pages box offers the kinds they make, as Word's header tabs do.</summary>
    private void OnPagesChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading) return;
        KeepSlots();
        var oddEven = OddEvenBox.IsChecked == true;
        _offered = new List<int> { Every };
        if (oddEven) _offered.Add(Even);
        if (DifferentFirstBox.IsChecked == true) _offered.Add(First);
        var names = _offered.Select(k => k switch { Even => "Even pages", First => "First page", _ => oddEven ? "Odd pages" : "Every page" }).ToList();
        var keep = _offered.Contains(_kind) ? _kind : Every;
        _loading = true;
        KindBox.ItemsSource = names;
        KindBox.SelectedIndex = _offered.IndexOf(keep);
        KindBox.IsEnabled = _offered.Count > 1;
        _loading = false;
        ShowKind(keep);
    }

    private void OnKindChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || KindBox.SelectedIndex < 0 || KindBox.SelectedIndex >= _offered.Count) return;
        KeepSlots();
        ShowKind(_offered[KindBox.SelectedIndex]);
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        KeepSlots();
        var (header, footer) = _kinds[Every];
        Close(new HeaderFooterResult(
            _header with { Left = header.Left, Center = header.Center, Right = header.Right, ShowOnFirstPage = true },
            _footer with { Left = footer.Left, Center = footer.Center, Right = footer.Right, ShowOnFirstPage = true },
            HeaderLinkedBox.IsVisible && HeaderLinkedBox.IsChecked == true,
            FooterLinkedBox.IsVisible && FooterLinkedBox.IsChecked == true,
            RestartNumberingBox.IsChecked == true
                ? Math.Clamp((int)Math.Round(StartNumberBox.Value ?? 1), 0, SectionFormat.MaximumPageNumberStart)
                : null,
            (PageNumberFormat)Math.Max(0, NumberFormatBox.SelectedIndex))
        {
            DifferentFirst = DifferentFirstBox.IsChecked == true,
            FirstHeader = _kinds[First].Header with { Format = _header.Format },
            FirstFooter = _kinds[First].Footer with { Format = _footer.Format },
            OddEven = OddEvenBox.IsChecked == true,
            EvenHeader = _kinds[Even].Header with { Format = _header.Format },
            EvenFooter = _kinds[Even].Footer with { Format = _footer.Format },
        });
    }
}

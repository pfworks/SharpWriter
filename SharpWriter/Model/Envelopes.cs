using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// An envelope size, as Word's Envelope Options list it (Phase 60): its name,
/// how it is described there, and its long and short sides in points.
/// </summary>
public sealed record EnvelopeSize(string Name, string Description, double Long, double Short)
{
    public string Display => Name == Custom ? "Custom size" : $"{Name} ({Description})";

    public const string Custom = "Custom";

    /// <summary>
    /// Word's sizes, each as Word lays it out (hidden Word, Envelope.Insert,
    /// the page sizes read back in points). Size 10 is Word's own default.
    /// </summary>
    public static readonly IReadOnlyList<EnvelopeSize> Standard = new EnvelopeSize[]
    {
        new("Size 6 3/4", "3 5/8 x 6 1/2 in", 468, 261),
        new("Monarch", "3 7/8 x 7 1/2 in", 540, 279),
        new("Size 9", "3 7/8 x 8 7/8 in", 639, 279),
        new("Size 10", "4 1/8 x 9 1/2 in", 684, 297),
        new("Size 11", "4 1/2 x 10 3/8 in", 747, 324),
        new("Size 12", "4 3/4 x 11 in", 792, 342),
        new("Size 14", "5 x 11 1/2 in", 828, 360),
        new("DL", "110 x 220 mm", 623.7, 311.85),
        new("C4", "229 x 324 mm", 918.5, 649.2),
        new("C5", "162 x 229 mm", 649.2, 459.25),
        new("C6", "114 x 162 mm", 459.25, 323.15),
        new("C65", "114 x 229 mm", 649.2, 323.15),
        new("B4", "250 x 353 mm", 1000.75, 708.75),
        new("B5", "176 x 250 mm", 708.75, 498.95),
        new("B6", "125 x 176 mm", 498.95, 354.35),
    };

    public static readonly EnvelopeSize Size10 = Standard[3];

    /// <summary>A size by its name, or null.</summary>
    public static EnvelopeSize? Named(string? name) =>
        Standard.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>A custom size from its two sides, the longer taken as the long one.</summary>
    public static EnvelopeSize CustomOf(double width, double height)
    {
        var (a, b) = (Math.Max(width, height), Math.Min(width, height));
        a = Math.Clamp(a, 72, 22 * 72);
        b = Math.Clamp(b, 72, a);
        return new EnvelopeSize(Custom, $"{Inches(b)} x {Inches(a)} in", a, b);
    }

    /// <summary>The standard size this page is, or null.</summary>
    public static EnvelopeSize? Matching(double width, double height) =>
        Standard.FirstOrDefault(s => Math.Abs(s.Long - Math.Max(width, height)) < 1 && Math.Abs(s.Short - Math.Min(width, height)) < 1);

    private static string Inches(double points) => (points / 72).ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>
/// What Tools ▸ Envelopes and Labels ▸ Envelopes makes an envelope of: the
/// delivery and return addresses, the size, and where each address stands
/// (null for Word's Auto).
/// </summary>
public sealed record EnvelopeOptions
{
    public string Delivery { get; init; } = "";
    public string Return { get; init; } = "";
    public bool OmitReturn { get; init; }
    public EnvelopeSize Size { get; init; } = EnvelopeSize.Size10;

    /// <summary>The delivery address's left and top on the envelope in points, or null for Auto.</summary>
    public double? DeliveryFromLeft { get; init; }
    public double? DeliveryFromTop { get; init; }

    /// <summary>The return address's left and top, or null for Auto (the margins' corner).</summary>
    public double? ReturnFromLeft { get; init; }
    public double? ReturnFromTop { get; init; }
}

/// <summary>
/// Envelopes as Word makes them (Phase 60). Add to Document puts the envelope
/// before the document's text as a section of its own: the envelope's size,
/// landscape, margins of 0.4 in at the left, 0.25 at the top and 0.5 at the
/// right and foot, its pages numbered from 0 so the letter's first page is
/// still 1. The return address is paragraphs in the Envelope Return style at
/// the top left; the delivery address paragraphs in the Envelope Address
/// style, whose frame stands 5½ inches wide at the foot of the margins,
/// centred on the paper, the text 2 inches in. An empty paragraph ends the
/// section, as in Word's.
/// </summary>
public static class Envelopes
{
    public const string AddressStyle = "Envelope Address";
    public const string ReturnStyle = "Envelope Return";

    /// <summary>Word's envelope margins, in points.</summary>
    public const double MarginLeft = 28.8, MarginTop = 18, MarginRight = 36, MarginBottom = 36;

    /// <summary>The left indent of the delivery address inside its frame: 2 inches.</summary>
    public const double AddressIndent = 144;

    /// <summary>Word's Envelope Address: the body's font at 12 points, in its frame, 2 inches in, nothing after.</summary>
    public static ParagraphStyle Address(CharacterFormat body) => new()
    {
        Name = AddressStyle,
        Character = body with { FontSize = 12 },
        Paragraph = ParagraphFormat.Default with { IndentLeft = AddressIndent, SpaceAfter = 0, Frame = ParagraphFrame.EnvelopeAddress },
    };

    /// <summary>Word's Envelope Return: the body's font at 10 points, nothing after.</summary>
    public static ParagraphStyle Return(CharacterFormat body) => new()
    {
        Name = ReturnStyle,
        Character = body with { FontSize = 10 },
        Paragraph = ParagraphFormat.Default with { SpaceAfter = 0 },
    };

    /// <summary>The sheet with the two envelope styles, each added only if it is not there.</summary>
    public static StyleSheet WithStyles(StyleSheet sheet)
    {
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        if (!sheet.Contains(AddressStyle)) sheet = sheet.With(Address(body));
        if (!sheet.Contains(ReturnStyle)) sheet = sheet.With(Return(body));
        return sheet;
    }

    /// <summary>The envelope's own page: its size, landscape, Word's margins.</summary>
    public static PageSetup Page(EnvelopeSize size) => new()
    {
        Paper = new PaperSize(size.Name == EnvelopeSize.Custom ? "Custom" : size.Name, size.Short, size.Long),
        Orientation = PageOrientation.Landscape,
        MarginLeft = MarginLeft,
        MarginTop = MarginTop,
        MarginRight = MarginRight,
        MarginBottom = MarginBottom,
    };

    /// <summary>An envelope's section: its page, and its pages numbered from 0, as Word's.</summary>
    public static SectionFormat Section(EnvelopeSize size) => new()
    {
        Setup = Page(size),
        PageNumberStart = 0,
        Break = SectionStart.NextPage,
    };

    /// <summary>An address's lines, one paragraph each: blank lines at either end dropped.</summary>
    public static IReadOnlyList<string> Lines(string? address)
    {
        var lines = (address ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace(TextDocument.LineBreak, '\n').Split('\n')
            .Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[0].Trim().Length == 0) lines.RemoveAt(0);
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>
    /// The envelope's paragraphs, in a sheet with the envelope styles: the
    /// return address (one empty paragraph when it is left out, as Word
    /// leaves one), then the delivery address. A position set in the options
    /// gives an address a frame of its own at that place on the paper.
    /// </summary>
    public static List<Paragraph> Paragraphs(EnvelopeOptions options, StyleSheet sheet)
    {
        var address = sheet.Get(AddressStyle);
        var back = sheet.Get(ReturnStyle);
        var paragraphs = new List<Paragraph>();

        var returnFormat = StyleSheet.ApplyTo(ParagraphFormat.Default, back);
        if (options.ReturnFromLeft != null || options.ReturnFromTop != null)
            returnFormat = returnFormat with
            {
                Frame = new ParagraphFrame
                {
                    HorizontalAnchor = FrameAnchor.Page,
                    VerticalAnchor = FrameAnchor.Page,
                    X = options.ReturnFromLeft ?? MarginLeft,
                    Y = options.ReturnFromTop ?? MarginTop,
                },
            };
        var returnLines = options.OmitReturn ? Array.Empty<string>() : Lines(options.Return);
        if (returnLines.Count == 0) paragraphs.Add(new Paragraph(Array.Empty<Run>(), returnFormat with { MarkFormat = back.Character }));
        foreach (var line in returnLines) paragraphs.Add(new Paragraph(line, back.Character, returnFormat));

        var addressFormat = StyleSheet.ApplyTo(ParagraphFormat.Default, address);
        if (options.DeliveryFromLeft != null || options.DeliveryFromTop != null)
        {
            // Placed where asked on the paper: the frame there, the text at its left.
            var frame = addressFormat.Frame ?? ParagraphFrame.EnvelopeAddress;
            var setup = Page(options.Size);
            var (autoLeft, autoTop) = AutoDelivery(options.Size);
            addressFormat = addressFormat with
            {
                IndentLeft = 0,
                Frame = frame with
                {
                    Width = Math.Max(72, Math.Min(frame.Width, setup.PageWidth - (options.DeliveryFromLeft ?? autoLeft))),
                    HorizontalAnchor = FrameAnchor.Page,
                    VerticalAnchor = FrameAnchor.Page,
                    HorizontalAlign = FrameAlign.None,
                    VerticalAlign = FrameAlign.None,
                    X = options.DeliveryFromLeft ?? autoLeft,
                    Y = options.DeliveryFromTop ?? autoTop,
                },
            };
        }
        var deliveryLines = Lines(options.Delivery);
        if (deliveryLines.Count == 0) paragraphs.Add(new Paragraph(Array.Empty<Run>(), addressFormat with { MarkFormat = address.Character }));
        foreach (var line in deliveryLines) paragraphs.Add(new Paragraph(line, address.Character, addressFormat));
        return paragraphs;
    }

    /// <summary>
    /// Where Auto puts the delivery address's text on the paper, in points
    /// from its left and top: the frame centred, at the foot of the margins,
    /// and the text 2 inches into it.
    /// </summary>
    public static (double Left, double Top) AutoDelivery(EnvelopeSize size)
    {
        var page = Page(size);
        var frame = ParagraphFrame.EnvelopeAddress;
        var (x, y) = frame.Place((0, page.PageWidth), (page.MarginTop, page.ContentHeight), frame.Width, frame.Height, 1);
        return (x + AddressIndent, y);
    }

    /// <summary>
    /// The paragraph range of the document's envelope, or null: its first
    /// section, when that holds a paragraph in the Envelope Address style and
    /// there is more after it. Change Document replaces it.
    /// </summary>
    public static (int First, int Last)? Find(IReadOnlyList<Paragraph> paragraphs)
    {
        for (var i = 0; i < paragraphs.Count; i++)
        {
            if (paragraphs[i].Format.SectionEnd != null)
            {
                var found = paragraphs.Take(i + 1).Any(p => string.Equals(p.Format.StyleName, AddressStyle, StringComparison.OrdinalIgnoreCase));
                return found && i + 1 < paragraphs.Count ? (0, i) : null;
            }
        }
        return null;
    }

    /// <summary>
    /// The document's paragraphs with the envelope before them, or in place of
    /// the envelope already there: its paragraphs and an empty one ending its
    /// section. The sheet must have the envelope styles (<see cref="WithStyles"/>).
    /// </summary>
    public static List<Paragraph> AddTo(IReadOnlyList<Paragraph> document, EnvelopeOptions options, StyleSheet sheet)
    {
        var envelope = Paragraphs(options, sheet);
        envelope.Add(new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default with { SectionEnd = Section(options.Size) }));
        var rest = Find(document) is { } found ? document.Skip(found.Last + 1) : document;
        return envelope.Concat(rest).ToList();
    }

    /// <summary>
    /// The envelope as a document of its own, to print: its paragraphs on its
    /// page, in a copy of <paramref name="sheet"/> with the envelope styles.
    /// </summary>
    public static TextDocument Document(EnvelopeOptions options, StyleSheet sheet)
    {
        var styles = WithStyles(sheet);
        var document = new TextDocument(Paragraphs(options, styles));
        document.Styles = styles;
        document.FinalSection = SectionFormat.Default with { Setup = Page(options.Size) };
        return document;
    }

    /// <summary>
    /// The envelope already in the document, as options to show in the dialog
    /// again: its addresses and its size. Null when there is none.
    /// </summary>
    public static EnvelopeOptions? Read(IReadOnlyList<Paragraph> paragraphs)
    {
        if (Find(paragraphs) is not { } found) return null;
        var section = paragraphs[found.Last].Format.SectionEnd!;
        string Text(string style) => string.Join("\n", paragraphs.Take(found.Last + 1)
            .Where(p => string.Equals(p.Format.StyleName, style, StringComparison.OrdinalIgnoreCase)).Select(p => p.Text));
        var back = Text(ReturnStyle);
        return new EnvelopeOptions
        {
            Delivery = Text(AddressStyle),
            Return = back,
            OmitReturn = back.Trim().Length == 0,
            Size = EnvelopeSize.Matching(section.Setup.PageWidth, section.Setup.PageHeight)
                   ?? EnvelopeSize.CustomOf(section.Setup.PageWidth, section.Setup.PageHeight),
        };
    }
}

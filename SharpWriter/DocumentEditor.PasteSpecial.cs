using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>The forms a paste can take (Phase 50): what Edit ▸ Paste Special offers.</summary>
public enum PasteKind
{
    /// <summary>What #Writer copied, as it was: styles, objects and all.</summary>
    Own,
    /// <summary>Another program's rich text (RTF), its formatting kept.</summary>
    FormattedText,
    /// <summary>The words only, in the formatting at the caret.</summary>
    UnformattedText,
    /// <summary>A picture: a PNG, or a bitmap (a screenshot, a picture copied from a browser).</summary>
    Picture,
}

/// <summary>One form the clipboard can be pasted as: Word's name for it, and what it does (the dialog's Result).</summary>
public sealed record PasteChoice(PasteKind Kind, string Name, string Result);

// Edit ▸ Paste Special (Phase 50), as Word's: the clipboard's forms, one chosen.
public partial class DocumentEditor
{
    /// <summary>
    /// The clipboard formats a picture comes in, best first: PNG as browsers
    /// and the Snipping Tool register it, then Windows' own bitmaps (CF_DIBV5
    /// and CF_DIB, which Avalonia 11.1 names by number).
    /// </summary>
    private static readonly string[] PictureFormats = { "PNG", "image/png", "Unknown_Format_17", "Unknown_Format_8" };

    /// <summary>
    /// What the clipboard holds, as Paste Special lists it in Word's order and
    /// with Word's names: #Writer's own copy, Formatted Text (RTF), Unformatted
    /// Text, a picture. <c>Source</c> says where it came from. Empty when there
    /// is nothing #Writer can paste.
    /// </summary>
    public async Task<(string Source, IReadOnlyList<PasteChoice> Choices)> PasteChoicesAsync()
    {
        var choices = new List<PasteChoice>();
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return ("", choices);
        var text = await ClipboardTextAsync(clipboard);
        var formats = await ClipboardFormatsAsync(clipboard);
        var own = OwnsClipboard(text);

        if (own)
            choices.Add(new PasteChoice(PasteKind.Own, "#Writer Formatted Text",
                "Inserts the contents of the Clipboard as it was copied, with its formatting, styles and objects."));
        if (RtfReader != null && formats.Contains(RtfFormat))
            choices.Add(new PasteChoice(PasteKind.FormattedText, "Formatted Text (RTF)",
                "Inserts the contents of the Clipboard as text with font and table formatting."));
        if (!string.IsNullOrEmpty(text))
            choices.Add(new PasteChoice(PasteKind.UnformattedText, "Unformatted Text",
                "Inserts the contents of the Clipboard as text without any formatting."));
        if (PictureFormats.FirstOrDefault(formats.Contains) is { } picture)
            choices.Add(new PasteChoice(PasteKind.Picture, picture is "PNG" or "image/png" ? "Picture (PNG)" : "Device Independent Bitmap",
                "Inserts the contents of the Clipboard as a picture."));
        return (own ? "#Writer" : "Another program", choices);
    }

    /// <summary>
    /// Pastes the clipboard as <paramref name="kind"/>, as one undo step.
    /// False when the clipboard has no such form (or it would not read).
    /// </summary>
    public async Task<bool> PasteAsAsync(PasteKind kind)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return false;
        switch (kind)
        {
            case PasteKind.Own:
                if (_internalClipboard == null || !OwnsClipboard(await ClipboardTextAsync(clipboard))) return false;
                ReplaceSelection(_internalClipboard);
                return true;

            case PasteKind.FormattedText:
                if (RtfReader == null || await ClipboardRtfAsync(clipboard) is not { } rtf || RtfReader(rtf, _document) is not { } rich) return false;
                ReplaceSelection(rich);
                return true;

            case PasteKind.UnformattedText:
                var text = await ClipboardTextAsync(clipboard);
                if (string.IsNullOrEmpty(text)) return false;
                ReplaceSelection(DocumentFragment.FromText(text, _document.CharacterFormatAt(Selection.Start)));
                return true;

            case PasteKind.Picture:
                if (await ClipboardPictureAsync(clipboard) is not { } image) return false;
                InsertImage(image);
                return true;
        }
        return false;
    }

    /// <summary>Whether the clipboard still holds what #Writer last copied (its text unchanged).</summary>
    private static bool OwnsClipboard(string? text) =>
        _internalClipboard != null && !string.IsNullOrEmpty(text) && text == _internalClipboardText;

    private static async Task<IReadOnlyList<string>> ClipboardFormatsAsync(Avalonia.Input.Platform.IClipboard clipboard)
    {
        try { return await clipboard.GetFormatsAsync(); }
        catch (Exception exception) when (exception is not OutOfMemoryException) { return Array.Empty<string>(); }
    }

    /// <summary>The clipboard's picture, as a PNG at its natural size; null when it has none #Writer can read.</summary>
    private static async Task<ImageContent?> ClipboardPictureAsync(Avalonia.Input.Platform.IClipboard clipboard)
    {
        var formats = await ClipboardFormatsAsync(clipboard);
        foreach (var format in PictureFormats.Where(formats.Contains))
        {
            byte[]? data;
            try
            {
                data = await ClipboardDataAsync(clipboard, format) switch
                {
                    byte[] bytes => bytes,
                    MemoryStream stream => stream.ToArray(),
                    _ => null,
                };
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                continue;
            }
            if (data == null || data.Length == 0) continue;
            if (format.StartsWith("Unknown_Format_", StringComparison.Ordinal) && BitmapFileOf(data) is { } bitmap) data = bitmap;
            if (PictureOf(data) is { } picture) return picture;
        }
        return null;
    }

    /// <summary>
    /// A picture from encoded bytes (PNG, BMP, JPEG...), kept as PNG: as
    /// given when it is one already, else re-encoded. Null when it will not decode.
    /// </summary>
    internal static ImageContent? PictureOf(byte[] data)
    {
        try
        {
            using var bitmap = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(data));
            var png = data;
            if (!IsPng(data))
            {
                using var encoded = new MemoryStream();
                bitmap.Save(encoded);
                png = encoded.ToArray();
            }
            var (width, height) = ImageContent.NaturalSize(bitmap.PixelSize.Width, bitmap.PixelSize.Height);
            return new ImageContent
            {
                Data = Convert.ToBase64String(png),
                Format = "png",
                PixelWidth = bitmap.PixelSize.Width,
                PixelHeight = bitmap.PixelSize.Height,
                Width = width,
                Height = height,
            };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static bool IsPng(byte[] data) =>
        data.Length > 8 && data[0] == 0x89 && data[1] == (byte)'P' && data[2] == (byte)'N' && data[3] == (byte)'G';

    /// <summary>
    /// A Windows clipboard bitmap (CF_DIB or CF_DIBV5: a BITMAPINFOHEADER, its
    /// colours, then the pixels) as a .bmp file: the 14-byte file header put in
    /// front, pointing past the header, its masks and its colour table. Null
    /// when it is too short to be one.
    /// </summary>
    internal static byte[]? BitmapFileOf(byte[] dib)
    {
        if (dib.Length < 40) return null;
        var headerSize = BitConverter.ToInt32(dib, 0);
        if (headerSize < 40 || headerSize > dib.Length) return null;
        var bitCount = BitConverter.ToUInt16(dib, 14);
        var compression = BitConverter.ToInt32(dib, 16);
        var coloursUsed = BitConverter.ToInt32(dib, 32);
        var masks = headerSize == 40 && compression == 3 ? 12 : 0;   // BI_BITFIELDS after a plain header
        var colours = coloursUsed > 0 ? coloursUsed : bitCount <= 8 ? 1 << bitCount : 0;
        var offset = 14 + headerSize + masks + colours * 4;
        var file = new byte[14 + dib.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BitConverter.GetBytes(file.Length).CopyTo(file, 2);
        BitConverter.GetBytes(offset).CopyTo(file, 10);
        dib.CopyTo(file, 14);
        return file;
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpWriter.Pdf;

/// <summary>
/// Embeds only the glyphs a PDF uses. Skia's PDF writer, as SkiaSharp builds
/// it, embeds each TrueType font whole — hundreds of kilobytes a typeface —
/// though its text names glyphs by number (Identity-H), and names each font
/// after its object ("/F4" is object 4) on every page. So the glyphs each
/// font draws can be read off the pages' text, and the font cut down to them.
/// </summary>
public static class PdfFonts
{
    // A font chosen ("/F4 12 Tf"), and a string of glyphs shown in it ("<0036004B>").
    private static readonly Regex Token = new(@"/F(\d+)\s+[-\d.]+\s+Tf|<([0-9A-Fa-f\s]*)>|<<|\(", RegexOptions.Compiled);

    /// <summary>Cuts each embedded TrueType font down to its glyphs; returns how many it cut.</summary>
    public static int Subset(PdfFile pdf)
    {
        // Each composite (Type0) font, by object number, and the glyphs shown in it.
        var fonts = pdf.Objects.Where(o => Regex.IsMatch(o.Value.Body, @"/Subtype\s*/Type0\b") &&
                                           Regex.IsMatch(o.Value.Body, @"/Encoding\s*/Identity-H\b"))
                               .ToDictionary(o => o.Key, _ => new HashSet<int>());
        if (fonts.Count == 0) return 0;

        foreach (var entry in pdf.Objects.Values)
        {
            if (entry.Stream == null || Regex.IsMatch(entry.Body, @"/Length1\b|/Subtype\s*/Image\b")) continue;
            if (entry.Decoded() is not { } data) continue;

            // Glyphs count only after a font is chosen in this stream: a
            // ToUnicode map, also hex, never chooses one.
            HashSet<int>? current = null;
            var text = Encoding.Latin1.GetString(data);
            foreach (Match token in Token.Matches(text))
            {
                if (token.Groups[1].Success)
                    current = fonts.GetValueOrDefault(int.Parse(token.Groups[1].Value, CultureInfo.InvariantCulture));
                else if (token.Groups[2].Success && current != null)
                {
                    var hex = Regex.Replace(token.Groups[2].Value, @"\s", "");
                    for (var i = 0; i + 4 <= hex.Length; i += 4)
                        current.Add(int.Parse(hex.AsSpan(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                }
            }
        }

        var cut = 0;
        var tag = 0;
        foreach (var (number, glyphs) in fonts)
        {
            // Type0 font → its CID font → the descriptor → the font file.
            var type0 = pdf.Objects[number];
            if (Regex.Match(type0.Body, @"/DescendantFonts\s*\[\s*(\d+)\s+0\s+R") is not { Success: true } descendant) continue;
            if (!pdf.Objects.TryGetValue(int.Parse(descendant.Groups[1].Value, CultureInfo.InvariantCulture), out var cidFont)) continue;
            if (!Regex.IsMatch(cidFont.Body, @"/Subtype\s*/CIDFontType2\b") || !Regex.IsMatch(cidFont.Body, @"/CIDToGIDMap\s*/Identity\b")) continue;
            if (PdfFile.Reference(cidFont.Body, "FontDescriptor") is not { } descriptorNumber ||
                !pdf.Objects.TryGetValue(descriptorNumber, out var descriptor)) continue;
            if (PdfFile.Reference(descriptor.Body, "FontFile2") is not { } fileNumber ||
                !pdf.Objects.TryGetValue(fileNumber, out var file)) continue;
            if (file.Decoded() is not { } original || TrueTypeSubset.Subset(original, glyphs) is not { } smaller) continue;
            if (smaller.Length >= original.Length) continue;

            file.Encode(smaller);
            file.Body = PdfFile.SetNumber(file.Body, "Length1", smaller.Length);

            // A subset font's name starts with six capitals and a plus sign.
            var prefix = SubsetTag(tag++) + "+";
            type0.Body = Regex.Replace(type0.Body, @"/BaseFont\s*/(?!\w{6}\+)", "/BaseFont /" + prefix);
            cidFont.Body = Regex.Replace(cidFont.Body, @"/BaseFont\s*/(?!\w{6}\+)", "/BaseFont /" + prefix);
            descriptor.Body = Regex.Replace(descriptor.Body, @"/FontName\s*/(?!\w{6}\+)", "/FontName /" + prefix);
            cut++;
        }
        return cut;
    }

    /// <summary>"AAAAAA", "AAAAAB" … — distinct for each font in the file.</summary>
    private static string SubsetTag(int n)
    {
        var letters = new char[6];
        for (var i = 5; i >= 0; i--) { letters[i] = (char)('A' + n % 26); n /= 26; }
        return new string(letters);
    }
}

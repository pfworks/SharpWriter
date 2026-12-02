using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SharpWriter.Pdf;

/// <summary>
/// Cuts a TrueType font down to the glyphs a PDF uses. Glyphs keep their
/// numbers — the rest are left empty — so the PDF's text, widths and
/// ToUnicode map stay as they are; only the outlines go. Kept: the tables a
/// PDF's TrueType font needs (outlines, metrics, hinting) and OS/2. Dropped:
/// the character map, names, glyph names, kerning and layout, which a PDF
/// viewer does not use for a CID font.
/// </summary>
public static class TrueTypeSubset
{
    private static readonly string[] Kept = { "OS/2", "cvt ", "fpgm", "glyf", "head", "hhea", "hmtx", "loca", "maxp", "prep" };

    /// <summary>
    /// The font with only <paramref name="glyphs"/> (and what they are built
    /// from, and glyph 0) left; null when it is not a TrueType font this can
    /// cut (a collection, or outlines in CFF).
    /// </summary>
    public static byte[]? Subset(byte[] font, IEnumerable<int> glyphs)
    {
        if (font.Length < 12) return null;
        var version = BinaryPrimitives.ReadUInt32BigEndian(font);
        if (version != 0x00010000 && version != 0x74727565) return null;   // 1.0 or 'true'; not 'OTTO' or 'ttcf'

        var tables = new Dictionary<string, (int Offset, int Length)>();
        int count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            var record = 12 + i * 16;
            if (record + 16 > font.Length) return null;
            var tag = Encoding.ASCII.GetString(font, record, 4);
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8));
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12));
            if (offset < 0 || length < 0 || offset + length > font.Length) return null;
            tables[tag] = (offset, length);
        }
        if (!tables.TryGetValue("head", out var head) || !tables.TryGetValue("maxp", out var maxp) ||
            !tables.TryGetValue("loca", out var loca) || !tables.TryGetValue("glyf", out var glyf) || head.Length < 54)
            return null;

        var glyphCount = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(maxp.Offset + 4));
        var longOffsets = BinaryPrimitives.ReadInt16BigEndian(font.AsSpan(head.Offset + 50)) != 0;
        if (loca.Length < (glyphCount + 1) * (longOffsets ? 4 : 2)) return null;
        int Loca(int g) => longOffsets
            ? (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(loca.Offset + g * 4))
            : BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(loca.Offset + g * 2)) * 2;
        Span<byte> Glyph(int g)
        {
            var (start, end) = (Loca(g), Loca(g + 1));
            return end > start && glyf.Offset + end <= glyf.Offset + glyf.Length
                ? font.AsSpan(glyf.Offset + start, end - start)
                : Span<byte>.Empty;
        }

        // The glyphs asked for, glyph 0 (the missing glyph), and every glyph a
        // composite one is built from, however deep.
        var keep = new HashSet<int> { 0 };
        var pending = new Stack<int>(glyphs.Where(g => g >= 0 && g < glyphCount));
        while (pending.Count > 0)
        {
            var g = pending.Pop();
            if (!keep.Add(g) && g != 0) continue;
            foreach (var part in Components(Glyph(g)))
                if (part < glyphCount && !keep.Contains(part)) pending.Push(part);
        }

        // The outlines again, the dropped ones empty, and their offsets (long, always).
        using var outlines = new MemoryStream();
        var offsets = new byte[(glyphCount + 1) * 4];
        for (var g = 0; g < glyphCount; g++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(offsets.AsSpan(g * 4), (uint)outlines.Position);
            if (!keep.Contains(g)) continue;
            outlines.Write(Glyph(g));
            while (outlines.Position % 4 != 0) outlines.WriteByte(0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(offsets.AsSpan(glyphCount * 4), (uint)outlines.Position);

        var headTable = font.AsSpan(head.Offset, head.Length).ToArray();
        BinaryPrimitives.WriteInt16BigEndian(headTable.AsSpan(50), 1);   // indexToLocFormat: long
        BinaryPrimitives.WriteUInt32BigEndian(headTable.AsSpan(8), 0);   // checkSumAdjustment, set below

        var output = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var tag in Kept)
        {
            if (!tables.TryGetValue(tag, out var table)) continue;
            output[tag] = tag switch
            {
                "head" => headTable,
                "loca" => offsets,
                "glyf" => outlines.ToArray(),
                _ => font.AsSpan(table.Offset, table.Length).ToArray(),
            };
        }
        return Assemble(output);
    }

    /// <summary>The glyphs a composite glyph is made of; none for a simple one.</summary>
    private static List<int> Components(ReadOnlySpan<byte> glyph)
    {
        var parts = new List<int>();
        if (glyph.Length < 10 || BinaryPrimitives.ReadInt16BigEndian(glyph) >= 0) return parts;

        const int ArgsAreWords = 0x0001, Scale = 0x0008, More = 0x0020, XYScale = 0x0040, TwoByTwo = 0x0080;
        var at = 10;
        while (at + 4 <= glyph.Length)
        {
            var flags = BinaryPrimitives.ReadUInt16BigEndian(glyph[at..]);
            parts.Add(BinaryPrimitives.ReadUInt16BigEndian(glyph[(at + 2)..]));
            at += 4 + ((flags & ArgsAreWords) != 0 ? 4 : 2);
            if ((flags & Scale) != 0) at += 2;
            else if ((flags & XYScale) != 0) at += 4;
            else if ((flags & TwoByTwo) != 0) at += 8;
            if ((flags & More) == 0) break;
        }
        return parts;
    }

    /// <summary>A font file from its tables: the directory, each table four-byte aligned, the checksums.</summary>
    private static byte[] Assemble(SortedDictionary<string, byte[]> tables)
    {
        var count = tables.Count;
        var power = 1;
        var log = 0;
        while (power * 2 <= count) { power *= 2; log++; }

        var directory = 12 + count * 16;
        var size = directory + tables.Values.Sum(t => (t.Length + 3) & ~3);
        var font = new byte[size];
        BinaryPrimitives.WriteUInt32BigEndian(font, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(4), (ushort)count);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(6), (ushort)(power * 16));
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(8), (ushort)log);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(10), (ushort)(count * 16 - power * 16));

        var offset = directory;
        var record = 12;
        var headAt = -1;
        foreach (var (tag, data) in tables)
        {
            Encoding.ASCII.GetBytes(tag, font.AsSpan(record));
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record + 4), Checksum(data));
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record + 8), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record + 12), (uint)data.Length);
            data.CopyTo(font, offset);
            if (tag == "head") headAt = offset;
            offset += (data.Length + 3) & ~3;
            record += 16;
        }

        // The whole font's checksum comes out at 0xB1B0AFBA.
        if (headAt >= 0)
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(headAt + 8), unchecked(0xB1B0AFBA - Checksum(font)));
        return font;
    }

    private static uint Checksum(byte[] data)
    {
        uint sum = 0;
        for (var i = 0; i < data.Length; i += 4)
        {
            uint word = 0;
            for (var k = 0; k < 4; k++) word = (word << 8) | (i + k < data.Length ? data[i + k] : 0u);
            sum = unchecked(sum + word);
        }
        return sum;
    }
}

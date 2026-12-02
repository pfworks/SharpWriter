using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using SharpWriter.Pdf;

namespace SharpWriter.Tests;

/// <summary>The PDF rewriter, and cutting a TrueType font down to the glyphs a PDF draws (25).</summary>
public class PdfTests
{
    // Arial, as Windows has it; the font tests pass trivially where it is missing.
    private static readonly string ArialPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");

    private static Dictionary<string, (int Offset, int Length)> Tables(byte[] font)
    {
        var tables = new Dictionary<string, (int, int)>();
        int count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            var record = 12 + i * 16;
            tables[Encoding.ASCII.GetString(font, record, 4)] =
                ((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8)), (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12)));
        }
        return tables;
    }

    /// <summary>A glyph's outline bytes, by the font's own loca format.</summary>
    private static byte[] Glyph(byte[] font, int glyph)
    {
        var tables = Tables(font);
        var longOffsets = BinaryPrimitives.ReadInt16BigEndian(font.AsSpan(tables["head"].Offset + 50)) != 0;
        int Loca(int g) => longOffsets
            ? (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(tables["loca"].Offset + g * 4))
            : BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(tables["loca"].Offset + g * 2)) * 2;
        return font.AsSpan(tables["glyf"].Offset + Loca(glyph), Loca(glyph + 1) - Loca(glyph)).ToArray();
    }

    private static int GlyphCount(byte[] font) => BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(Tables(font)["maxp"].Offset + 4));

    [Fact]
    public void ASubsetKeepsTheGlyphsAskedForAtTheirNumbersAndEmptiesTheRest()
    {
        if (!File.Exists(ArialPath)) return;
        var font = File.ReadAllBytes(ArialPath);
        var subset = TrueTypeSubset.Subset(font, new[] { 36, 37, 68 })!;   // A, B, a

        Assert.True(subset.Length < font.Length / 5, $"{subset.Length} of {font.Length}");
        Assert.Equal(GlyphCount(font), GlyphCount(subset));
        foreach (var g in new[] { 0, 36, 37, 68 }) Assert.Equal(Glyph(font, g), Glyph(subset, g).Take(Glyph(font, g).Length));
        Assert.Empty(Glyph(subset, 69));
        Assert.Empty(Glyph(subset, 100));

        // What a PDF's TrueType font needs, and none of the rest.
        var tables = Tables(subset).Keys.ToList();
        foreach (var needed in new[] { "glyf", "head", "hhea", "hmtx", "loca", "maxp" }) Assert.Contains(needed, tables);
        Assert.DoesNotContain("cmap", tables);
        Assert.DoesNotContain("GSUB", tables);
    }

    [Fact]
    public void ASubsetsChecksumsAddUp()
    {
        if (!File.Exists(ArialPath)) return;
        var subset = TrueTypeSubset.Subset(File.ReadAllBytes(ArialPath), new[] { 36 })!;

        uint Sum(ReadOnlySpan<byte> data)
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

        Assert.Equal(0xB1B0AFBA, Sum(subset));
        foreach (var (tag, (offset, length)) in Tables(subset))
        {
            var record = Enumerable.Range(0, Tables(subset).Count).Select(i => 12 + i * 16).First(r => Encoding.ASCII.GetString(subset, r, 4) == tag);
            var stored = BinaryPrimitives.ReadUInt32BigEndian(subset.AsSpan(record + 4));
            var data = subset.AsSpan(offset, length).ToArray();
            if (tag == "head") BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), 0);
            Assert.Equal(Sum(data), stored);
        }
    }

    [Fact]
    public void ACompositeGlyphKeepsItsParts()
    {
        if (!File.Exists(ArialPath)) return;
        var font = File.ReadAllBytes(ArialPath);

        // The first composite glyph (an accented letter, in Arial), and its first part.
        var composite = Enumerable.Range(1, GlyphCount(font) - 1)
            .First(g => Glyph(font, g) is { Length: >= 14 } data && BinaryPrimitives.ReadInt16BigEndian(data) < 0);
        int part = BinaryPrimitives.ReadUInt16BigEndian(Glyph(font, composite).AsSpan(12));

        var subset = TrueTypeSubset.Subset(font, new[] { composite })!;
        Assert.NotEmpty(Glyph(subset, composite));
        Assert.Equal(Glyph(font, part), Glyph(subset, part).Take(Glyph(font, part).Length));
    }

    [Fact]
    public void OnlyTrueTypeOutlinesAreCut()
    {
        Assert.Null(TrueTypeSubset.Subset(Encoding.ASCII.GetBytes("OTTO\0\0\0\0\0\0\0\0"), new[] { 1 }));
        Assert.Null(TrueTypeSubset.Subset(Encoding.ASCII.GetBytes("ttcf\0\0\0\0\0\0\0\0"), new[] { 1 }));
        Assert.Null(TrueTypeSubset.Subset(new byte[4], new[] { 1 }));
    }

    // ---- the PDF ----

    private static byte[] Deflate(byte[] data)
    {
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
        return packed.ToArray();
    }

    /// <summary>A PDF laid out as Skia writes one, around the given objects (numbered from 1).</summary>
    private static byte[] Pdf(params (string Body, byte[]? Stream)[] objects)
    {
        using var output = new MemoryStream();
        void Put(string s) => output.Write(Encoding.Latin1.GetBytes(s));
        Put("%PDF-1.4\n%Óëéá\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(output.Position);
            Put($"{i + 1} 0 obj\n");
            if (objects[i].Stream is { } stream)
            {
                Put($"<</Filter /FlateDecode\n/Length {stream.Length}{objects[i].Body}>> stream\n");
                output.Write(stream);
                Put("\nendstream\nendobj\n");
            }
            else Put(objects[i].Body + "\nendobj\n");
        }
        var xref = output.Position;
        Put($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Put($"{offset:D10} 00000 n \n");
        Put($"trailer\n<</Size {objects.Length + 1}\n/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF");
        return output.ToArray();
    }

    [Fact]
    public void APdfReadsAndWritesBackTheSame()
    {
        var content = Encoding.ASCII.GetBytes("BT /F1 12 Tf <0024> Tj ET");
        var bytes = Pdf(("<</Type /Catalog\n/Pages 2 0 R>>", null),
                        ("<</Type /Pages\n/Count 0\n/Kids []>>", null),
                        ("", Deflate(content)));
        var pdf = PdfFile.Read(bytes)!;

        Assert.Equal(3, pdf.Objects.Count);
        Assert.Equal(1, pdf.TrailerReference("Root"));
        Assert.Equal(2, PdfFile.Reference(pdf.Objects[1].Body, "Pages"));
        Assert.Equal(content, pdf.Objects[3].Decoded());

        var again = PdfFile.Read(pdf.Write())!;
        Assert.Equal(pdf.Objects.Keys, again.Objects.Keys);
        Assert.Equal(content, again.Objects[3].Decoded());
        Assert.Equal(pdf.Objects[1].Body, again.Objects[1].Body);

        // The cross-reference table points at each object.
        var written = again.Write();
        var text = Encoding.Latin1.GetString(written);
        var xref = int.Parse(text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        var entries = text[xref..].Split('\n').Skip(3).Take(3).Select(l => int.Parse(l[..10])).ToList();
        for (var n = 0; n < 3; n++) Assert.StartsWith($"{n + 1} 0 obj", text[entries[n]..]);
    }

    [Fact]
    public void NotAPdfIsNotRead()
    {
        Assert.Null(PdfFile.Read(Encoding.ASCII.GetBytes("hello")));
        Assert.Null(PdfFile.Read(Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<</Length 5000>> stream\nabc")));
    }

    [Fact]
    public void TextStringsArePlainOrUtf16()
    {
        Assert.Equal("(Results \\(draft\\))", PdfFile.TextString("Results (draft)"));
        Assert.Equal("(a\\\\b)", PdfFile.TextString("a\\b"));
        Assert.Equal("<FEFF00C9007400E9>", PdfFile.TextString("Été"));
    }

    [Fact]
    public void NumbersAreSetOrAdded()
    {
        Assert.Equal("<</Length 9\n/Length1 3>>", PdfFile.SetNumber("<</Length 9\n/Length1 7>>", "Length1", 3));
        Assert.Equal("<</Length1 3\n/Length 9>>", PdfFile.SetNumber("<</Length 9>>", "Length1", 3));
        // A reference is not a number to set.
        Assert.Equal("<</Length 4\n/Length 2 0 R>>", PdfFile.SetNumber("<</Length 2 0 R>>", "Length", 4));
    }

    [Fact]
    public void EachFontIsCutToTheGlyphsItsTextShows()
    {
        if (!File.Exists(ArialPath)) return;
        var font = File.ReadAllBytes(ArialPath);
        var bytes = Pdf(("<</Type /Catalog>>", null),
                        ("<</Type /Font\n/Subtype /Type0\n/BaseFont /ArialMT\n/Encoding /Identity-H\n/DescendantFonts [3 0 R]>>", null),
                        ("<</Type /Font\n/Subtype /CIDFontType2\n/BaseFont /ArialMT\n/CIDToGIDMap /Identity\n/FontDescriptor 4 0 R>>", null),
                        ("<</Type /FontDescriptor\n/FontName /ArialMT\n/FontFile2 5 0 R>>", null),
                        ($"\n/Length1 {font.Length}", Deflate(font)),
                        ("", Deflate(Encoding.ASCII.GetBytes("BT\n/F2 12 Tf\n<00240025> Tj\n[<0044> -20 <0045>] TJ\nET"))),
                        ("", Deflate(Encoding.ASCII.GetBytes("<0010> <0020> <0030>"))));   // hex, but no font chosen: not text
        var pdf = PdfFile.Read(bytes)!;

        Assert.Equal(1, PdfFonts.Subset(pdf));
        var cut = pdf.Objects[5].Decoded()!;
        Assert.True(cut.Length < font.Length / 5);
        Assert.Contains($"/Length1 {cut.Length}", pdf.Objects[5].Body);
        foreach (var g in new[] { 0x24, 0x25, 0x44, 0x45 }) Assert.NotEmpty(Glyph(cut, g));
        foreach (var g in new[] { 0x10, 0x20, 0x30, 0x26 }) Assert.Empty(Glyph(cut, g));

        // Named as a subset, everywhere the font is named.
        Assert.Matches(@"/BaseFont /[A-Z]{6}\+ArialMT", pdf.Objects[2].Body);
        Assert.Matches(@"/BaseFont /[A-Z]{6}\+ArialMT", pdf.Objects[3].Body);
        Assert.Matches(@"/FontName /[A-Z]{6}\+ArialMT", pdf.Objects[4].Body);

        // And once is enough.
        Assert.Equal(0, PdfFonts.Subset(PdfFile.Read(pdf.Write())!));
    }
}

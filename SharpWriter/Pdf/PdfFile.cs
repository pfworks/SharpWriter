using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpWriter.Pdf;

/// <summary>
/// A PDF as its numbered objects, to be changed and written out again. It
/// reads what Skia writes — a header, objects one after another with each
/// stream's length given directly, a cross-reference table, a trailer — and
/// is not a reader for PDFs in general. Each object is its text up to its
/// stream, if it has one, and the stream's bytes as stored.
/// </summary>
public sealed class PdfFile
{
    /// <summary>One object: its dictionary (or other value) as text, and its stream's bytes, if any.</summary>
    public sealed class Entry
    {
        public string Body = "";
        public byte[]? Stream;

        /// <summary>The stream's bytes unpacked, if it is stored deflated (or not packed at all).</summary>
        public byte[]? Decoded()
        {
            if (Stream == null) return null;
            if (!Regex.IsMatch(Body, @"/Filter\s*/FlateDecode\b")) return Regex.IsMatch(Body, @"/Filter\b") ? null : Stream;
            try
            {
                using var unpacked = new MemoryStream();
                using (var z = new ZLibStream(new MemoryStream(Stream), CompressionMode.Decompress)) z.CopyTo(unpacked);
                return unpacked.ToArray();
            }
            catch (InvalidDataException) { return null; }
        }

        /// <summary>Stores the stream deflated, its dictionary saying so and giving the new length.</summary>
        public void Encode(byte[] data)
        {
            using var packed = new MemoryStream();
            using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
            Stream = packed.ToArray();
            if (!Regex.IsMatch(Body, @"/Filter\s*/FlateDecode\b")) Body = Body.Insert(Body.IndexOf("<<", StringComparison.Ordinal) + 2, "/Filter /FlateDecode\n");
            Body = SetNumber(Body, "Length", Stream.Length);
        }
    }

    private static readonly Encoding Bytes = Encoding.Latin1;

    /// <summary>The objects, by number.</summary>
    public SortedDictionary<int, Entry> Objects { get; } = new();

    /// <summary>The trailer's entries after its size (the root and the information dictionary).</summary>
    public string Trailer { get; set; } = "";

    private string _header = "%PDF-1.4\n";

    /// <summary>Reads Skia's PDF; null when it is not one this can read.</summary>
    public static PdfFile? Read(byte[] pdf)
    {
        var text = Bytes.GetString(pdf);
        if (!text.StartsWith("%PDF-", StringComparison.Ordinal)) return null;
        var file = new PdfFile { _header = text[..(text.IndexOf('\n') + 1)] };

        var objectStart = new Regex(@"(?<=^|\n)(\d+) 0 obj\s*", RegexOptions.Compiled);
        var at = 0;
        while (true)
        {
            var match = objectStart.Match(text, at);
            if (!match.Success) break;
            var number = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var bodyStart = match.Index + match.Length;
            var end = text.IndexOf("endobj", bodyStart, StringComparison.Ordinal);
            var streamAt = text.IndexOf("stream", bodyStart, StringComparison.Ordinal);
            var entry = new Entry();
            if (streamAt >= 0 && (end < 0 || streamAt < end))
            {
                // A stream: its length is in its dictionary, directly.
                entry.Body = text[bodyStart..streamAt].TrimEnd();
                var length = Regex.Match(entry.Body, @"/Length\s+(\d+)(?!\s+\d+\s+R)");
                if (!length.Success) return null;
                var dataStart = streamAt + "stream".Length;
                if (text[dataStart] == '\r') dataStart++;
                if (text[dataStart] == '\n') dataStart++;
                var count = int.Parse(length.Groups[1].Value, CultureInfo.InvariantCulture);
                if (dataStart + count > pdf.Length) return null;
                entry.Stream = pdf.AsSpan(dataStart, count).ToArray();
                end = text.IndexOf("endobj", dataStart + count, StringComparison.Ordinal);
            }
            else
            {
                if (end < 0) return null;
                entry.Body = text[bodyStart..end].TrimEnd();
            }
            if (end < 0) return null;
            file.Objects[number] = entry;
            at = end + "endobj".Length;
        }

        var trailer = Regex.Match(text, @"trailer\s*<<(.*?)>>\s*startxref", RegexOptions.Singleline);
        if (!trailer.Success || file.Objects.Count == 0) return null;
        file.Trailer = Regex.Replace(trailer.Groups[1].Value, @"/Size\s+\d+\s*", "").Trim();
        return file;
    }

    /// <summary>The number the next new object takes.</summary>
    public int NextNumber => Objects.Count == 0 ? 1 : Objects.Keys.Max() + 1;

    /// <summary>Adds an object with the given body, returning its number.</summary>
    public int Add(string body)
    {
        var number = NextNumber;
        Objects[number] = new Entry { Body = body };
        return number;
    }

    /// <summary>The number an entry of the trailer refers to ("Root", "Info"), or null.</summary>
    public int? TrailerReference(string key)
    {
        var match = Regex.Match(Trailer, $@"/{key}\s+(\d+)\s+0\s+R");
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>The PDF, objects renumbered nowhere: each written at its number, with a fresh cross-reference table.</summary>
    public byte[] Write()
    {
        using var output = new MemoryStream();
        void Put(string s) => output.Write(Bytes.GetBytes(s));

        Put(_header);
        Put("%Óëéá\n");
        var size = NextNumber;
        var offsets = new long[size];
        foreach (var (number, entry) in Objects)
        {
            offsets[number] = output.Position;
            Put($"{number} 0 obj\n{entry.Body}");
            if (entry.Stream != null)
            {
                Put(" stream\n");
                output.Write(entry.Stream);
                Put("\nendstream");
            }
            Put("\nendobj\n");
        }

        var xref = output.Position;
        var table = new StringBuilder();
        table.Append(CultureInfo.InvariantCulture, $"xref\n0 {size}\n0000000000 65535 f \n");
        for (var n = 1; n < size; n++)
            table.Append(Objects.ContainsKey(n) ? $"{offsets[n]:D10} 00000 n \n" : "0000000000 65535 f \n");
        table.Append(CultureInfo.InvariantCulture, $"trailer\n<</Size {size}\n{Trailer}>>\nstartxref\n{xref}\n%%EOF");
        Put(table.ToString());
        return output.ToArray();
    }

    /// <summary>A dictionary's number entry set to a value, added when it has none.</summary>
    public static string SetNumber(string body, string key, long value)
    {
        var entry = new Regex($@"/{key}\s+\d+(?!\s+\d+\s+R)");
        return entry.IsMatch(body)
            ? entry.Replace(body, $"/{key} {value.ToString(CultureInfo.InvariantCulture)}", 1)
            : body.Insert(body.IndexOf("<<", StringComparison.Ordinal) + 2, $"/{key} {value.ToString(CultureInfo.InvariantCulture)}\n");
    }

    /// <summary>The object a dictionary entry refers to ("/FontFile2 45 0 R" gives 45), or null.</summary>
    public static int? Reference(string body, string key)
    {
        var match = Regex.Match(body, $@"/{key}\s+(\d+)\s+0\s+R");
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// Text as a PDF string: plain ASCII in parentheses, anything else in
    /// UTF-16 with its byte-order mark, as hex.
    /// </summary>
    public static string TextString(string text)
    {
        var plain = true;
        foreach (var c in text) if (c < 32 || c > 126) { plain = false; break; }
        if (plain) return "(" + text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)") + ")";

        var hex = new StringBuilder("<FEFF");
        foreach (var c in text) hex.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
        return hex.Append('>').ToString();
    }
}

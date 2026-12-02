using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SharpWriter.Model;

/// <summary>
/// The compound file (OLE structured storage, MS-CFB, version 3) as far as
/// Word's RTF {\*\datastore} needs it (Phase 58): its streams read by path,
/// and a file written holding a few, small ones in the mini stream as the
/// format requires and larger ones in sectors of their own.
/// </summary>
public static class CompoundFile
{
    private static readonly byte[] Signature = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };
    private const uint FreeSector = 0xFFFFFFFF, EndOfChain = 0xFFFFFFFE, FatSector = 0xFFFFFFFD, NoStream = 0xFFFFFFFF;
    private const int MiniCutoff = 4096, MiniSize = 64, SectorSize = 512;

    /// <summary>Every stream, by its path of storage names ("MsoDataStore/X/Item"); null when it is not a compound file.</summary>
    public static Dictionary<string, byte[]>? Read(byte[] data)
    {
        try { return ReadOrThrow(data); }
        catch (Exception exception) when (exception is ArgumentException or IndexOutOfRangeException or InvalidOperationException or OverflowException) { return null; }
    }

    private static Dictionary<string, byte[]>? ReadOrThrow(byte[] data)
    {
        if (data.Length < SectorSize || !data.AsSpan(0, 8).SequenceEqual(Signature)) return null;
        var shift = BitConverter.ToUInt16(data, 30);
        var miniShift = BitConverter.ToUInt16(data, 32);
        var sector = 1 << shift;
        var mini = 1 << miniShift;
        var fatCount = BitConverter.ToInt32(data, 44);
        var dirStart = BitConverter.ToUInt32(data, 48);
        var cutoff = BitConverter.ToUInt32(data, 56);
        var miniFatStart = BitConverter.ToUInt32(data, 60);
        var difatStart = BitConverter.ToUInt32(data, 68);

        int Offset(uint s) => checked((int)((s + 1) * (uint)sector));

        // The FAT: its sectors from the header's DIFAT, then the DIFAT chain.
        var fatSectors = new List<uint>();
        for (var i = 0; i < 109 && fatSectors.Count < fatCount; i++) fatSectors.Add(BitConverter.ToUInt32(data, 76 + 4 * i));
        for (var d = difatStart; d < FatSector && fatSectors.Count < fatCount;)
        {
            var at = Offset(d);
            for (var i = 0; i < sector / 4 - 1 && fatSectors.Count < fatCount; i++) fatSectors.Add(BitConverter.ToUInt32(data, at + 4 * i));
            d = BitConverter.ToUInt32(data, at + sector - 4);
        }
        var fat = new List<uint>();
        foreach (var s in fatSectors)
            for (var i = 0; i < sector / 4; i++) fat.Add(BitConverter.ToUInt32(data, Offset(s) + 4 * i));

        List<uint> Chain(uint start, IReadOnlyList<uint> table)
        {
            var chain = new List<uint>();
            for (var s = start; s < FatSector && chain.Count <= table.Count; s = table[(int)s]) chain.Add(s);
            return chain;
        }
        byte[] Sectors(uint start) => Chain(start, fat).SelectMany(s => data.Skip(Offset(s)).Take(sector)).ToArray();

        var directory = Sectors(dirStart);
        var entries = Enumerable.Range(0, directory.Length / 128).Select(i => new Entry(directory, i * 128)).ToList();
        var root = entries[0];
        var miniStream = root.Start < FatSector ? Sectors(root.Start) : Array.Empty<byte>();
        var miniFat = new List<uint>();
        if (miniFatStart < FatSector)
        {
            var bytes = Sectors(miniFatStart);
            for (var i = 0; i + 4 <= bytes.Length; i += 4) miniFat.Add(BitConverter.ToUInt32(bytes, i));
        }

        byte[] Contents(Entry e)
        {
            if (e.Size == 0) return Array.Empty<byte>();
            var bytes = e.Size < cutoff
                ? Chain(e.Start, miniFat).SelectMany(s => miniStream.Skip((int)s * mini).Take(mini)).ToArray()
                : Sectors(e.Start);
            return bytes.Take((int)Math.Min(e.Size, bytes.Length)).ToArray();
        }

        var streams = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<uint>();
        void Walk(uint id, string path)
        {
            if (id >= entries.Count || !seen.Add(id)) return;
            var e = entries[(int)id];
            Walk(e.Left, path);
            Walk(e.Right, path);
            var full = path.Length == 0 ? e.Name : path + "/" + e.Name;
            if (e.Type == 2) streams[full] = Contents(e);
            else if (e.Type == 1) Walk(e.Child, full);
        }
        Walk(root.Child, "");
        return streams;
    }

    private sealed class Entry
    {
        public readonly string Name;
        public readonly byte Type;
        public readonly uint Left, Right, Child, Start;
        public readonly long Size;

        public Entry(byte[] d, int at)
        {
            var length = BitConverter.ToUInt16(d, at + 64);
            Name = length >= 2 ? Encoding.Unicode.GetString(d, at, Math.Min(64, (int)length) - 2) : "";
            Type = d[at + 66];
            Left = BitConverter.ToUInt32(d, at + 68);
            Right = BitConverter.ToUInt32(d, at + 72);
            Child = BitConverter.ToUInt32(d, at + 76);
            Start = BitConverter.ToUInt32(d, at + 116);
            Size = BitConverter.ToUInt32(d, at + 120);
        }
    }

    // ---- writing ----------------------------------------------------------------

    private sealed class Node
    {
        public string Name = "";
        public byte Type;            // 1 storage, 2 stream, 5 root
        public byte[] Data = Array.Empty<byte>();
        public readonly List<Node> Children = new();
        public int Id;
        public uint Left = NoStream, Right = NoStream, Child = NoStream, Start = EndOfChain;
        public long Size;
        public Guid Class;
    }

    /// <summary>
    /// A compound file of the given streams, each named by its path of storage
    /// names; <paramref name="rootClass"/> is the root's class id.
    /// </summary>
    public static byte[] Write(IEnumerable<(string Path, byte[] Data)> streams, Guid rootClass = default)
    {
        var root = new Node { Name = "Root Entry", Type = 5, Class = rootClass };
        foreach (var (path, bytes) in streams)
        {
            var node = root;
            var names = path.Split('/');
            for (var i = 0; i < names.Length; i++)
            {
                var last = i == names.Length - 1;
                var next = node.Children.FirstOrDefault(c => c.Name == names[i]);
                if (next == null) node.Children.Add(next = new Node { Name = names[i], Type = last ? (byte)2 : (byte)1 });
                if (last) next.Data = bytes;
                node = next;
            }
        }

        // The directory: each storage's children a balanced tree, ordered as the format orders names.
        var all = new List<Node> { root };
        void Number(Node storage)
        {
            var sorted = storage.Children.OrderBy(c => c.Name.Length).ThenBy(c => c.Name.ToUpperInvariant(), StringComparer.Ordinal).ToList();
            foreach (var c in sorted) { c.Id = all.Count; all.Add(c); }
            storage.Child = Tree(sorted, 0, sorted.Count);
            foreach (var c in sorted) if (c.Type == 1) Number(c);
        }
        uint Tree(List<Node> sorted, int from, int to)
        {
            if (from >= to) return NoStream;
            var middle = (from + to) / 2;
            sorted[middle].Left = Tree(sorted, from, middle);
            sorted[middle].Right = Tree(sorted, middle + 1, to);
            return (uint)sorted[middle].Id;
        }
        Number(root);

        // Small streams in the mini stream, the rest in sectors of their own.
        var miniStream = new List<byte>();
        var miniFat = new List<uint>();
        foreach (var node in all.Where(n => n.Type == 2 && n.Data.Length > 0 && n.Data.Length < MiniCutoff))
        {
            var count = (node.Data.Length + MiniSize - 1) / MiniSize;
            node.Start = (uint)miniFat.Count;
            node.Size = node.Data.Length;
            for (var i = 0; i < count; i++) miniFat.Add(i == count - 1 ? EndOfChain : (uint)(miniFat.Count + 1));
            miniStream.AddRange(node.Data);
            miniStream.AddRange(new byte[count * MiniSize - node.Data.Length]);
        }
        var big = all.Where(n => n.Type == 2 && n.Data.Length >= MiniCutoff).ToList();

        static int SectorsFor(long bytes) => (int)((bytes + SectorSize - 1) / SectorSize);
        var dirSectors = SectorsFor(all.Count * 128L);
        var miniFatSectors = SectorsFor(miniFat.Count * 4L);
        var miniStreamSectors = SectorsFor(miniStream.Count);
        var bigSectors = big.Sum(n => SectorsFor(n.Data.Length));
        var fatSectors = 1;
        while (fatSectors * (SectorSize / 4) < fatSectors + dirSectors + miniFatSectors + miniStreamSectors + bigSectors) fatSectors++;
        if (fatSectors > 109) throw new InvalidOperationException("Too large for a data store.");

        var fat = new List<uint>();
        uint Run(int count)
        {
            if (count == 0) return EndOfChain;
            var start = (uint)fat.Count;
            for (var i = 0; i < count; i++) fat.Add(i == count - 1 ? EndOfChain : (uint)(fat.Count + 1));
            return start;
        }
        for (var i = 0; i < fatSectors; i++) fat.Add(FatSector);
        var dirStart = Run(dirSectors);
        var miniFatStart = Run(miniFatSectors);
        root.Start = Run(miniStreamSectors);
        root.Size = miniStream.Count;
        foreach (var node in big) { node.Start = Run(SectorsFor(node.Data.Length)); node.Size = node.Data.Length; }
        while (fat.Count < fatSectors * (SectorSize / 4)) fat.Add(FreeSector);

        var output = new List<byte>();
        var header = new byte[SectorSize];
        Signature.CopyTo(header, 0);
        BitConverter.GetBytes((ushort)0x3E).CopyTo(header, 24);
        BitConverter.GetBytes((ushort)3).CopyTo(header, 26);
        BitConverter.GetBytes((ushort)0xFFFE).CopyTo(header, 28);
        BitConverter.GetBytes((ushort)9).CopyTo(header, 30);
        BitConverter.GetBytes((ushort)6).CopyTo(header, 32);
        BitConverter.GetBytes(fatSectors).CopyTo(header, 44);
        BitConverter.GetBytes(dirStart).CopyTo(header, 48);
        BitConverter.GetBytes((uint)MiniCutoff).CopyTo(header, 56);
        BitConverter.GetBytes(miniFatStart).CopyTo(header, 60);
        BitConverter.GetBytes(miniFatSectors).CopyTo(header, 64);
        BitConverter.GetBytes(EndOfChain).CopyTo(header, 68);
        for (var i = 0; i < 109; i++) BitConverter.GetBytes(i < fatSectors ? (uint)i : FreeSector).CopyTo(header, 76 + 4 * i);
        output.AddRange(header);

        void Pad() { while (output.Count % SectorSize != 0) output.Add(0); }
        foreach (var entry in fat) output.AddRange(BitConverter.GetBytes(entry));
        foreach (var node in all)
        {
            var e = new byte[128];
            var name = Encoding.Unicode.GetBytes(node.Name.Length > 31 ? node.Name[..31] : node.Name);
            name.CopyTo(e, 0);
            BitConverter.GetBytes((ushort)(name.Length + 2)).CopyTo(e, 64);
            e[66] = node.Type;
            e[67] = 1;   // black: a balanced tree all black is one the readers take
            BitConverter.GetBytes(node.Left).CopyTo(e, 68);
            BitConverter.GetBytes(node.Right).CopyTo(e, 72);
            BitConverter.GetBytes(node.Child).CopyTo(e, 76);
            node.Class.ToByteArray().CopyTo(e, 80);
            BitConverter.GetBytes(node.Type == 1 ? 0u : node.Start).CopyTo(e, 116);
            BitConverter.GetBytes((uint)(node.Type == 1 ? 0 : node.Size)).CopyTo(e, 120);
            output.AddRange(e);
        }
        while (output.Count % SectorSize != 0)
        {
            // An unused entry: no name, no siblings or children.
            var e = new byte[128];
            BitConverter.GetBytes(NoStream).CopyTo(e, 68);
            BitConverter.GetBytes(NoStream).CopyTo(e, 72);
            BitConverter.GetBytes(NoStream).CopyTo(e, 76);
            output.AddRange(e);
        }
        foreach (var entry in miniFat) output.AddRange(BitConverter.GetBytes(entry));
        while (output.Count % SectorSize != 0) output.AddRange(BitConverter.GetBytes(FreeSector));
        output.AddRange(miniStream);
        Pad();
        foreach (var node in big) { output.AddRange(node.Data); Pad(); }
        return output.ToArray();
    }
}
